using System.Buffers.Binary;
using System.IO.Hashing;
using System.Security.Cryptography;
using Turbozip.Application.UseCases;
using Turbozip.Domain;
using Turbozip.Infrastructure.Crypto;
using Turbozip.Infrastructure.Deflate;
using Turbozip.Infrastructure.FileSystem;
using Turbozip.Infrastructure.Zip;

namespace Turbozip.Infrastructure.Tests;

public sealed class AesTests : IDisposable
{
    private const int BlockSize = CompressionSettings.MinBlockSize;
    private const string Password = "test-password";

    private readonly string _root = Directory.CreateTempSubdirectory("turbozip-aes-").FullName;
    private readonly LocalFileSystem _files = new();
    private readonly DeflateBlockCodec _codec = new();

    private string Zip => Path.Combine(_root, "a.zip");
    private string Out => Path.Combine(_root, "out");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static byte[] Data(int length)
    {
        var data = new byte[length];
        new Random(length).NextBytes(data.AsSpan(0, length / 2));
        return data;
    }

    private Task Compress(string? password, params (string Name, byte[] Content)[] inputs)
    {
        var paths = inputs.Select(input =>
        {
            var path = Path.Combine(_root, input.Name);
            File.WriteAllBytes(path, input.Content);
            return path;
        }).ToList();
        return new CompressArchive(_files, _codec, new ZipArchiveWriterFactory(_files)).ExecuteAsync(
            new CompressRequest(paths, Zip, new CompressionSettings(Threads: 4, BlockSize: BlockSize), password),
            null, null, default);
    }

    private Task Extract(string? password) =>
        new ExtractArchive(_files, _codec, new ZipArchiveReaderFactory())
            .ExecuteAsync(new ExtractRequest(Zip, Out, password, Threads: 4), null, null, default)
            .WaitAsync(TimeSpan.FromSeconds(60));

    private Task Test(string? password) =>
        new TestArchive(_files, _codec, new ZipArchiveReaderFactory())
            .ExecuteAsync(Zip, password, 4, null, default)
            .WaitAsync(TimeSpan.FromSeconds(60));

    private static async Task Fails(ErrorCode code, Func<Task> action)
    {
        var error = await Assert.ThrowsAsync<TurbozipException>(action);
        Assert.Equal(code, error.Code);
        Assert.DoesNotContain(Password, error.ToString());
    }

    private void AssertNothingExtracted() => Assert.False(
        Directory.Exists(Out) && Directory.EnumerateFiles(Out, "*", SearchOption.AllDirectories).Any());

    private void Patch(Action<byte[]> change)
    {
        var bytes = File.ReadAllBytes(Zip);
        change(bytes);
        File.WriteAllBytes(Zip, bytes);
    }

    private static int Central(byte[] zip) => zip.AsSpan().IndexOf("PK\u0001\u0002"u8);

    [Fact]
    public void Ctr_SplitTransform_EqualsSingleTransform()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var ctr = new AesCtr(key);
        var data = Data(20_000);
        var single = data.ToArray();
        ctr.Transform(single, 0);

        var split = data.ToArray();
        int[] cuts = [0, 1, 15, 33, 4095, 4097, 12_345, split.Length];
        Parallel.For(0, cuts.Length - 1, i => ctr.Transform(split.AsSpan(cuts[i]..cuts[i + 1]), cuts[i]));

        Assert.Equal(single, split);
        ctr.Transform(split, 0);
        Assert.Equal(data, split);

        // The counter is little-endian and starts at 1.
        using var aes = Aes.Create();
        aes.Key = key;
        var counter = new byte[16];
        counter[0] = 1;
        var keystream = new byte[16];
        new AesCtr(key).Transform(keystream, 0);
        Assert.Equal(aes.EncryptEcb(counter, PaddingMode.None), keystream);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(8 * BlockSize + 7)] // indexed: parallel blocks
    [InlineData(2 * BlockSize)] // fewer blocks than threads: serial
    public async Task RoundTrips_WithoutPlaintextOrCrc(int length)
    {
        var data = Data(length);
        await Compress(Password, ("file", data));

        var zip = File.ReadAllBytes(Zip);
        var header = Central(zip);
        Assert.Equal(51, zip[header + 6]);
        Assert.Equal(1, zip[header + 8] & 1);
        Assert.Equal(99, zip[header + 10]);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(header + 16)));
        var entry = Assert.Single(new ListArchive(new ZipArchiveReaderFactory()).Execute(Zip));
        Assert.Equal(EntryEncryption.Aes, entry.Encryption);
        Assert.Equal(length == 0 ? EntryMethod.Store : EntryMethod.Deflate, entry.Method);
        if (length > BlockSize)
        {
            await using var reader = new ZipArchiveReaderFactory().Open(Zip, Password);
            Assert.NotNull(await reader.ReadIndexAsync(reader.Entries[0], default));
        }

        await Test(Password);
        await Extract(Password);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(Out, "file")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    public async Task WrongOrMissingPassword_IsWrongPassword_AndCreatesNothing(string? password)
    {
        await Compress(Password, ("file", Data(8 * BlockSize)), ("small", Data(10)));

        await Fails(ErrorCode.WrongPassword, () => Extract(password));
        await Fails(ErrorCode.WrongPassword, () => Test(password));
        Assert.False(Directory.Exists(Out));
    }

    [Theory]
    [InlineData(8 * BlockSize, true)]
    [InlineData(8 * BlockSize, false)]
    [InlineData(1000, true)]
    [InlineData(1000, false)]
    [InlineData(0, true)]
    public async Task ChangedByte_IsCorrupt_AndLeavesNoFile(int length, bool inMac)
    {
        await Compress(Password, ("file", Data(length)));
        var entry = Assert.Single(new ListArchive(new ZipArchiveReaderFactory()).Execute(Zip));
        // Local header (30), name (4), AES extra (11), then salt (16), verifier (2), ciphertext and MAC.
        // A changed MAC leaves the data valid: only authentication can refuse it.
        Patch(b => b[inMac ? 45 + entry.CompressedSize - 1 : 45 + 18 + (entry.CompressedSize - 28) / 2] ^= 1);

        await Fails(ErrorCode.CorruptArchive, () => Extract(Password));
        await Fails(ErrorCode.CorruptArchive, () => Test(Password));
        AssertNothingExtracted();
        // The 2-byte verifier lets some wrong passwords through to here.
        if (inMac)
            Assert.Contains("password", (await Assert.ThrowsAsync<TurbozipException>(() => Test(Password))).Message);
    }

    [Theory]
    [InlineData(8 * BlockSize)]
    [InlineData(1000)]
    public async Task Ae1_ChecksTheCrc(int length)
    {
        var data = Data(length);
        await Compress(Password, ("file", data));
        Patch(b =>
        {
            var header = Central(b);
            var extra = header + b.AsSpan(header).IndexOf((ReadOnlySpan<byte>)[0x01, 0x99, 7, 0]);
            b[extra + 4] = 1; // vendor version
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(header + 16), Crc32.HashToUInt32(data));
        });
        await Extract(Password);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(Out, "file")));
        File.Delete(Path.Combine(Out, "file"));

        Patch(b => b[Central(b) + 16] ^= 1);
        await Fails(ErrorCode.CorruptArchive, () => Extract(Password));
        AssertNothingExtracted();
    }

    [Fact]
    public async Task TooSmallForSaltAndMac_IsCorrupt()
    {
        await Compress(Password, ("file", []));
        Patch(b => b[Central(b) + 20] = 27);

        await Fails(ErrorCode.CorruptArchive, () => Test(Password));
    }

    [Theory]
    [InlineData(8, 0x41)] // strong encryption flag
    [InlineData(46 + 4 + 8, 4)] // unknown strength
    public async Task OtherEncryption_IsUnsupported(int offset, byte value)
    {
        await Compress(Password, ("file", Data(10)));
        Patch(b => b[Central(b) + offset] = value);

        await Fails(ErrorCode.UnsupportedFeature, () => Extract(Password));
        AssertNothingExtracted();
    }

    [Fact]
    public async Task PasswordForAPlainArchive_IsIgnored()
    {
        await Compress(null, ("file", Data(8 * BlockSize)));

        await Extract(Password);

        Assert.Equal(Data(8 * BlockSize), File.ReadAllBytes(Path.Combine(Out, "file")));
    }

    [Theory]
    [InlineData("senha\u00e7")]
    [InlineData("tab\there")]
    [InlineData("del\u007f")]
    public async Task NonPrintableAsciiPassword_IsRefusedOnWrite_AndAcceptedOnRead(string password)
    {
        var error = await Assert.ThrowsAsync<TurbozipException>(() => Compress(password, ("file", [1])));
        Assert.Equal(ErrorCode.Usage, error.Code);
        Assert.DoesNotContain(password, error.ToString());
        Assert.False(File.Exists(Zip));

        await Compress(Password, ("file", [1]));
        await Fails(ErrorCode.WrongPassword, () => Test(password));
    }

    [Fact]
    public async Task PrintableAsciiBounds_AreAccepted()
    {
        await Compress(" ~", ("file", [1]));

        await Test(" ~");
    }

    [Fact]
    public async Task LoneSurrogatePassword_IsAUsageError_ThatRevealsNothing()
    {
        await Compress(Password, ("file", [1]));

        var error = await Assert.ThrowsAsync<TurbozipException>(() => Test("ab\ud800"));

        Assert.Equal(ErrorCode.Usage, error.Code);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("D800", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EmptyPassword_IsAUsageError()
    {
        await Fails(ErrorCode.Usage, () => Compress("", ("file", [1])));
        Assert.False(File.Exists(Zip));

        await Compress(null, ("file", [1]));
        await Fails(ErrorCode.Usage, () => Test(""));
    }
    [Fact]
    public void Writing_AllowsUpTo99Characters()
    {
        WinZipAes.EnsureWritable(new string('a', 99));

        var error = Assert.Throws<TurbozipException>(() => WinZipAes.EnsureWritable(new string('a', 100)));
        Assert.Equal(ErrorCode.Usage, error.Code);
    }
}
