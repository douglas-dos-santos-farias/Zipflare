using System.Buffers.Binary;
using System.IO.Hashing;
using Zipflare.Application.UseCases;
using Zipflare.Domain;
using Zipflare.Infrastructure.Deflate;
using Zipflare.Infrastructure.FileSystem;
using Zipflare.Infrastructure.Zip;

namespace Zipflare.IntegrationTests;

/// <summary>ZipCrypto and Deflate64, as Windows Explorer and 7-Zip make them.</summary>
public sealed class LegacyInteropTests : IDisposable
{
    private const string Password = "test-password";

    private readonly TempDir _temp = new();
    private readonly byte[] _big = new byte[3 << 20];

    public LegacyInteropTests()
    {
        new Random(10).NextBytes(_big.AsSpan(0, _big.Length / 3));
        // Long, distant repeats: what Deflate64 has codes for and Deflate does not.
        _big.AsSpan(0, 60_000).CopyTo(_big.AsSpan(_big.Length - 60_000));
    }

    public void Dispose() => _temp.Dispose();

    private string At(params string[] names) => Path.Combine([_temp.Path, .. names]);

    private string SevenZipArchive(params string[] options)
    {
        var tree = Directory.CreateDirectory(At("tree")).FullName;
        File.WriteAllBytes(Path.Combine(tree, "big.bin"), _big);
        File.WriteAllText(Path.Combine(tree, "small.txt"), "olá");
        File.WriteAllBytes(Path.Combine(tree, "empty.txt"), []);
        var (exitCode, output) = SevenZip.Run(["a", "-tzip", .. options, At("x.zip"), tree]);
        Assert.True(exitCode == 0, output);
        return File.Exists(At("x.zip.001")) ? At("x.zip.001") : At("x.zip");
    }

    private Task Extract(string archive, string? password = null) =>
        new ExtractArchive(new LocalFileSystem(), new DeflateBlockCodec(), new ZipArchiveReaderFactory())
            .ExecuteAsync(new ExtractRequest(archive, At("out", ""), password, Threads: 4), null, null, default);

    private static Task Test(string archive, string? password = null) =>
        new TestArchive(new LocalFileSystem(), new DeflateBlockCodec(), new ZipArchiveReaderFactory())
            .ExecuteAsync(archive, password, 4, null, default);

    private static async Task<ZipflareException> Fails(ErrorCode code, Func<Task> action)
    {
        var error = await Assert.ThrowsAsync<ZipflareException>(action);
        Assert.Equal(code, error.Code);
        return error;
    }

    private void AssertTree()
    {
        Assert.Equal(_big, File.ReadAllBytes(At("out", "tree", "big.bin")));
        Assert.Equal("olá", File.ReadAllText(At("out", "tree", "small.txt")));
        Assert.Empty(File.ReadAllBytes(At("out", "tree", "empty.txt")));
    }

    private void AssertNoFiles() =>
        Assert.True(!Directory.Exists(At("out")) || Directory.GetFiles(At("out"), "*", SearchOption.AllDirectories).Length == 0);

    private static EntryEncryption EncryptionOf(string archive) => new ListArchive(new ZipArchiveReaderFactory())
        .Execute(archive).First(e => e.Name.EndsWith("big.bin", StringComparison.Ordinal)).Encryption;

    [Theory]
    [InlineData("-mem=ZipCrypto")]
    [InlineData("-mem=ZipCrypto", "-mm=Copy")]
    [InlineData("-mem=ZipCrypto", "-v64k")]
    public async Task ZipCrypto_Extracts(params string[] options)
    {
        var archive = SevenZipArchive([.. options, "-p" + Password]);
        Assert.Equal(EntryEncryption.ZipCrypto, EncryptionOf(archive));

        await Extract(archive, Password);

        AssertTree();
        await Test(archive, Password);
    }

    [Theory]
    [InlineData("wrong")]
    [InlineData(null)]
    [InlineData("\ud800")]
    public async Task ZipCrypto_BadPassword_LeavesNothing(string? password)
    {
        var archive = SevenZipArchive("-mem=ZipCrypto", "-p" + Password);

        var error = await Fails(
            password == "\ud800" ? ErrorCode.Usage : ErrorCode.WrongPassword, () => Extract(archive, password));

        if (password is not null)
            Assert.DoesNotContain(password, error.ToString());
        Assert.False(Directory.Exists(At("out")));
    }

    /// <summary>About one wrong password in 256 passes the check byte: only the content gives it away.</summary>
    [Theory]
    [InlineData("-mm=Deflate")]
    [InlineData("-mm=Copy")]
    public async Task ZipCrypto_WrongPasswordPastTheCheckByte_IsRefused_WithNoFile(string method)
    {
        var content = new byte[100_000];
        new Random(1).NextBytes(content.AsSpan(0, content.Length / 2));
        var source = _temp.File("file.bin", content);
        var (exitCode, output) = SevenZip.Run("a", "-tzip", "-mem=ZipCrypto", method, "-p" + Password, At("x.zip"), source);
        Assert.True(exitCode == 0, output);

        var reader = new ZipArchiveReaderFactory();
        var lucky = 0;
        for (var i = 0; lucky < 8; i++)
        {
            Assert.True(i < 100_000);
            var password = $"wrong{i}";
            await using var candidate = reader.Open(At("x.zip"), password);
            try
            {
                candidate.OpenEntry(candidate.Entries[0]).Dispose();
            }
            catch (ZipflareException e) when (e.Code == ErrorCode.WrongPassword)
            {
                continue;
            }

            lucky++;
            var error = await Fails(ErrorCode.CorruptArchive, () => Extract(At("x.zip"), password));
            Assert.Contains("password", error.Message);
            Assert.DoesNotContain(password, error.ToString());
            AssertNoFiles();
        }
    }

    /// <summary>With a data descriptor the CRC is not known up front, so the check byte is the DOS time's.</summary>
    [Fact]
    public async Task ZipCrypto_WithDataDescriptor_ChecksTheTime()
    {
        File.WriteAllBytes(At("x.zip"), StoredZipCrypto("olá"u8, Password));
        var (exitCode, output) = SevenZip.Run("t", "-p" + Password, At("x.zip"));
        Assert.True(exitCode == 0, output);

        await Extract(At("x.zip"), Password);

        Assert.Equal("olá", File.ReadAllText(At("out", "a")));
    }

    [Fact]
    public async Task ZipCrypto_TooSmallForItsHeader_IsCorrupt()
    {
        var zip = StoredZipCrypto([], Password);
        var directory = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(zip.Length - 6));
        zip[directory + 20] = 11;
        File.WriteAllBytes(At("x.zip"), zip);

        await Fails(ErrorCode.CorruptArchive, () => Extract(At("x.zip"), Password));
    }

    [Theory]
    [InlineData]
    [InlineData("-v64k")]
    public async Task Deflate64_Extracts(params string[] options)
    {
        var archive = SevenZipArchive([.. options, "-mm=Deflate64"]);
        Assert.Contains(
            new ListArchive(new ZipArchiveReaderFactory()).Execute(archive), e => e.Method == EntryMethod.Deflate64);

        await Extract(archive, "a password nothing needs");

        AssertTree();
        await Test(archive);
    }

    [Theory]
    [InlineData("-mem=ZipCrypto")]
    [InlineData("-mem=AES256")]
    public async Task Deflate64_WithPassword_IsUnsupported(string encryption)
    {
        var archive = SevenZipArchive("-mm=Deflate64", encryption, "-p" + Password);

        await Fails(ErrorCode.UnsupportedFeature, () => Extract(archive, Password));
        await Fails(ErrorCode.UnsupportedFeature, () => Test(archive, Password));
        Assert.False(Directory.Exists(At("out")));
    }

    /// <summary>A CRC that matches what was declared must not get a longer entry accepted, cut short.</summary>
    [Theory]
    [InlineData(100)]
    [InlineData(0)]
    public async Task Deflate64_LongerThanDeclared_IsCorrupt(int declared)
    {
        var content = _big.AsSpan(_big.Length / 3 - 2000, 4892).ToArray(); // part random, part zeros
        var (exitCode, output) = SevenZip.Run("a", "-tzip", "-mm=Deflate64", At("x.zip"), _temp.File("f", content));
        Assert.True(exitCode == 0, output);
        var zip = File.ReadAllBytes(At("x.zip"));
        var directory = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(zip.Length - 6));
        Assert.Equal(9, zip[directory + 10]);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(directory + 16), Crc32.HashToUInt32(content.AsSpan(0, declared)));
        BinaryPrimitives.WriteInt32LittleEndian(zip.AsSpan(directory + 24), declared);
        File.WriteAllBytes(At("x.zip"), zip);

        await Fails(ErrorCode.CorruptArchive, () => Extract(At("x.zip")));
        await Fails(ErrorCode.CorruptArchive, () => Test(At("x.zip")));
        AssertNoFiles();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task ZipCrypto_WrongSize_MentionsThePassword(int change)
    {
        var (exitCode, output) = SevenZip.Run(
            "a", "-tzip", "-mem=ZipCrypto", "-mm=Deflate", "-p" + Password, At("x.zip"), _temp.File("f", new byte[1000]));
        Assert.True(exitCode == 0, output);
        var zip = File.ReadAllBytes(At("x.zip"));
        var directory = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(zip.Length - 6));
        BinaryPrimitives.WriteInt32LittleEndian(zip.AsSpan(directory + 24), 1000 + change);
        File.WriteAllBytes(At("x.zip"), zip);

        var error = await Fails(ErrorCode.CorruptArchive, () => Extract(At("x.zip"), Password));

        Assert.Contains("password may be wrong", error.Message);
    }

    /// <summary>Whatever the bytes say, the outcome is success or a ZipflareException.</summary>
    [Fact]
    public async Task Deflate64_DamagedData_NeverEscapesAsOtherExceptions()
    {
        var content = _big.AsSpan(_big.Length / 3 - 4000, 8000).ToArray();
        var (exitCode, output) = SevenZip.Run("a", "-tzip", "-mm=Deflate64", At("x.zip"), _temp.File("f", content));
        Assert.True(exitCode == 0, output);
        var original = File.ReadAllBytes(At("x.zip"));
        var directory = (int)BinaryPrimitives.ReadUInt32LittleEndian(original.AsSpan(original.Length - 6));
        var random = new Random(11);
        var refused = 0;

        for (var i = 0; i < 2000; i++)
        {
            var bytes = original.ToArray();
            // The compressed data, after the local header and its name; every seventh run, the declared size too.
            for (var n = random.Next(1, 8); n > 0; n--)
                bytes[31 + random.Next(i % 2 == 0 ? 100 : directory - 31)] = (byte)random.Next(256);
            if (i % 7 == 0)
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(directory + 24), random.Next(100_000));
            File.WriteAllBytes(At("x.zip"), bytes);
            try
            {
                await Test(At("x.zip"));
            }
            catch (ZipflareException)
            {
                refused++;
            }
        }

        Assert.True(refused > 1000);
    }

    /// <summary>One stored entry "a" encrypted per APPNOTE 6.1, flag bit 3 set, sizes also in the headers.</summary>
    private static byte[] StoredZipCrypto(ReadOnlySpan<byte> content, string password)
    {
        const ushort time = 0x6C21, date = 0x5A97, flags = 1 | 8;
        uint key0 = 0x12345678, key1 = 0x23456789, key2 = 0x34567890;

        static uint Step(uint crc, byte value)
        {
            crc ^= value;
            for (var i = 0; i < 8; i++)
                crc = (crc >> 1) ^ (0xEDB88320 & (0 - (crc & 1)));
            return crc;
        }

        void Update(byte plain)
        {
            key0 = Step(key0, plain);
            key1 = (key1 + (key0 & 0xFF)) * 134775813 + 1;
            key2 = Step(key2, (byte)(key1 >> 24));
        }

        foreach (var c in password)
            Update((byte)c);

        byte[] data = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, time >> 8, .. content];
        for (var i = 0; i < data.Length; i++)
        {
            var plain = data[i];
            var t = (ushort)(key2 | 2);
            data[i] = (byte)(plain ^ ((t * (t ^ 1)) >> 8));
            Update(plain);
        }

        var stream = new MemoryStream();
        var w = new BinaryWriter(stream);
        var crc = Crc32.HashToUInt32(content);
        var size = content.Length;

        w.Write(0x04034B50u);
        foreach (var value in new ushort[] { 20, flags, 0, time, date })
            w.Write(value);
        w.Write(crc);
        w.Write(data.Length);
        w.Write(size);
        w.Write((ushort)1);
        w.Write((ushort)0);
        w.Write((byte)'a');
        w.Write(data);
        w.Write(0x08074B50u);
        w.Write(crc);
        w.Write(data.Length);
        w.Write(size);

        var directory = (int)stream.Position;
        w.Write(0x02014B50u);
        foreach (var value in new ushort[] { 20, 20, flags, 0, time, date })
            w.Write(value);
        w.Write(crc);
        w.Write(data.Length);
        w.Write(size);
        foreach (var value in new ushort[] { 1, 0, 0, 0, 0 })
            w.Write(value);
        w.Write(0u);
        w.Write(0);
        w.Write((byte)'a');

        var length = (int)stream.Position - directory;
        w.Write(0x06054B50u);
        foreach (var value in new ushort[] { 0, 0, 1, 1 })
            w.Write(value);
        w.Write(length);
        w.Write(directory);
        w.Write((ushort)0);
        return stream.ToArray();
    }
}
