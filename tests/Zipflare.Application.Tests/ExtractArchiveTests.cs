using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Zipflare.Application.Ports;
using Zipflare.Application.UseCases;
using Zipflare.Domain;
using Zipflare.Infrastructure.Deflate;
using Zipflare.Infrastructure.FileSystem;
using Zipflare.Infrastructure.Zip;

namespace Zipflare.Application.Tests;

public sealed class ExtractArchiveTests : IDisposable
{
    private const int BlockSize = CompressionSettings.MinBlockSize;

    private readonly string _root = Directory.CreateTempSubdirectory("zipflare-extract-").FullName;
    private readonly LocalFileSystem _files = new();
    private readonly List<ProgressInfo> _progress = [];
    private readonly List<string> _warnings = [];

    private string Zip => Path.Combine(_root, "in.zip");
    private string Out => Path.Combine(_root, "out");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static byte[] Data(int length)
    {
        var data = new byte[length];
        new Random(length).NextBytes(data.AsSpan(0, length / 2));
        return data;
    }

    private async Task Compress(params (string Name, byte[] Content)[] inputs)
    {
        var source = Path.Combine(_root, "src");
        var paths = new List<string>();
        foreach (var (name, content) in inputs)
        {
            var path = Path.Combine(source, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
            paths.Add(path);
        }

        await new CompressArchive(_files, new DeflateBlockCodec(), new ZipArchiveWriterFactory(_files)).ExecuteAsync(
            new CompressRequest(paths, Zip, new CompressionSettings(Threads: 4, BlockSize: BlockSize)),
            null, null, CancellationToken.None);
    }

    private void BclZip(params (string Name, byte[] Content, int UnixMode)[] entries)
    {
        using var zip = ZipFile.Open(Zip, ZipArchiveMode.Create);
        foreach (var (name, content, mode) in entries)
        {
            var entry = zip.CreateEntry(name);
            if (mode != 0)
                entry.ExternalAttributes = mode << 16;
            using var stream = entry.Open();
            stream.Write(content);
        }
    }

    private Task Extract(ExtractRequest? request = null, CancellationToken ct = default, Action<ProgressInfo>? onProgress = null) =>
        new ExtractArchive(_files, new DeflateBlockCodec(), new ZipArchiveReaderFactory())
            .ExecuteAsync(request ?? new ExtractRequest(Zip, Out, Threads: 4), new Collector(_progress, onProgress), _warnings.Add, ct)
            .WaitAsync(TimeSpan.FromSeconds(60), CancellationToken.None);

    private Task Test() =>
        new TestArchive(_files, new DeflateBlockCodec(), new ZipArchiveReaderFactory())
            .ExecuteAsync(Zip, null, 4, new Collector(_progress, null), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(60));

    private string[] Extracted() =>
        Directory.Exists(Out) ? Directory.GetFiles(Out, "*", SearchOption.AllDirectories) : [];

    private async Task Fails(ErrorCode code, ExtractRequest? request = null)
    {
        var error = await Assert.ThrowsAsync<ZipflareException>(() => Extract(request));
        Assert.Equal(code, error.Code);
    }

    /// <summary>Offset of the first central header.</summary>
    private static int Directory_(byte[] zip) => (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(zip.Length - 6));

    private void Patch(Action<byte[]> change)
    {
        var bytes = File.ReadAllBytes(Zip);
        change(bytes);
        File.WriteAllBytes(Zip, bytes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(2 * BlockSize)]
    [InlineData(5 * BlockSize + 1)]
    public async Task RoundTrip_WithOurWriter(int length)
    {
        var content = Data(length);
        await Compress(("file.bin", content), ("dir/inner.bin", Data(length / 2)));

        await Extract();
        await Test();

        Assert.Equal(content, File.ReadAllBytes(Path.Combine(Out, "file.bin")));
        Assert.Equal(Data(length / 2), File.ReadAllBytes(Path.Combine(Out, "inner.bin")));
        Assert.Equal(2, Extracted().Length);
        Assert.Equal(length + length / 2, _progress[^1].TotalBytes);
        Assert.Equal(_progress[^1].TotalBytes, _progress[^1].ProcessedBytes);
    }

    [Fact]
    public async Task RoundTrip_FoldersAndEmptyFolder()
    {
        var source = Directory.CreateDirectory(Path.Combine(_root, "tree"));
        source.CreateSubdirectory("empty");
        File.WriteAllBytes(Path.Combine(source.CreateSubdirectory("sub").FullName, "a"), Data(10));
        await new CompressArchive(_files, new DeflateBlockCodec(), new ZipArchiveWriterFactory(_files)).ExecuteAsync(
            new CompressRequest([source.FullName], Zip, new CompressionSettings()), null, null, CancellationToken.None);

        await Extract();

        Assert.True(Directory.Exists(Path.Combine(Out, "tree", "empty")));
        Assert.Equal(Data(10), File.ReadAllBytes(Path.Combine(Out, "tree", "sub", "a")));
    }

    [Theory]
    [InlineData(OverwritePolicy.Fail, false)]
    [InlineData(OverwritePolicy.Skip, true)]
    [InlineData(OverwritePolicy.Fail, true)]
    [InlineData(OverwritePolicy.Overwrite, true)]
    public async Task FolderDatesAndModes_AreRestored(OverwritePolicy policy, bool exists)
    {
        var date = new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Local);
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        var source = Directory.CreateDirectory(Path.Combine(_root, "tree"));
        var sub = source.CreateSubdirectory("sub");
        File.WriteAllBytes(Path.Combine(sub.FullName, "a"), Data(10));
        foreach (var folder in new[] { sub, source })
        {
            if (!OperatingSystem.IsWindows())
                folder.UnixFileMode = mode;
            Directory.SetLastWriteTime(folder.FullName, date);
        }

        await new CompressArchive(_files, new DeflateBlockCodec(), new ZipArchiveWriterFactory(_files)).ExecuteAsync(
            new CompressRequest([source.FullName], Zip, new CompressionSettings()), null, null, CancellationToken.None);
        if (exists)
            Directory.CreateDirectory(Path.Combine(Out, "tree", "sub"));

        await Extract(new ExtractRequest(Zip, Out, Overwrite: policy));

        // A folder that was already there is the user's: only Overwrite changes it.
        var restored = !exists || policy == OverwritePolicy.Overwrite;
        foreach (var path in new[] { Path.Combine(Out, "tree"), Path.Combine(Out, "tree", "sub") })
        {
            Assert.Equal(restored, Directory.GetLastWriteTime(path) == date);
            if (!OperatingSystem.IsWindows() && restored)
                Assert.Equal(mode, File.GetUnixFileMode(path));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1025)]
    [InlineData(2_000_000_000)]
    public async Task ThreadsOutOfRange_IsUsage(int threads)
    {
        BclZip(("a", Data(5), 0));

        await Fails(ErrorCode.Usage, new ExtractRequest(Zip, Out, Threads: threads));
    }

    [Fact]
    public async Task Only_AcceptsADashNameBehindDotSlash()
    {
        BclZip(("-a", Data(1), 0), ("b", Data(2), 0));

        await Extract(new ExtractRequest(Zip, Out, Only: ["./-a"]));

        Assert.Equal([Path.Combine(Out, "-a")], Extracted());
    }

    [Fact]
    public async Task ZipFromBcl_Extracts_PreservingDate()
    {
        var content = Data(300_000);
        BclZip(("a/b.bin", content, 0));
        DateTimeOffset written;
        using (var zip = ZipFile.OpenRead(Zip))
            written = zip.Entries[0].LastWriteTime;

        await Extract();

        var path = Path.Combine(Out, "a", "b.bin");
        Assert.Equal(content, File.ReadAllBytes(path));
        Assert.Equal(written.DateTime, File.GetLastWriteTime(path));
    }

    [Fact]
    public async Task UnixPermissions_AreRestored()
    {
        BclZip(("run.sh", Data(10), 0x81ED)); // -rwxr-xr-x
        Patch(b => b[Directory_(b) + 5] = 3); // made by Unix

        await Extract();

        if (!OperatingSystem.IsWindows())
            Assert.Equal((UnixFileMode)0x1ED, File.GetUnixFileMode(Path.Combine(Out, "run.sh")));
        await using var reader = new ZipArchiveReaderFactory().Open(Zip, null);
        Assert.Equal(0x81ED, reader.Entries[0].UnixMode);
    }

    [Fact]
    public async Task SymbolicLink_IsSkippedWithWarning()
    {
        BclZip(("link", "/etc/passwd"u8.ToArray(), 0xA1FF), ("ok", Data(5), 0));
        Patch(b => b[Directory_(b) + 5] = 3);

        await Extract();

        Assert.Equal([Path.Combine(Out, "ok")], Extracted());
        Assert.Contains("link", Assert.Single(_warnings));
    }

    [Fact]
    public async Task CorruptIndex_FallsBackToSerial()
    {
        var content = Data(5 * BlockSize);
        await Compress(("file.bin", content));
        Patch(b => b[b.AsSpan().IndexOf("TZIX"u8) + 14] ^= 1);
        await using (var reader = new ZipArchiveReaderFactory().Open(Zip, null))
            Assert.Null(await reader.ReadIndexAsync(reader.Entries[0], CancellationToken.None));

        await Extract();

        Assert.Equal(content, File.ReadAllBytes(Path.Combine(Out, "file.bin")));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(3 * BlockSize)]
    [InlineData(6 * BlockSize)]
    public async Task FlippedDataByte_IsCorrupt_AndLeavesNoFile(int length)
    {
        await Compress(("file.bin", Data(length)));
        Patch(b => b[30 + "file.bin".Length + length / 4] ^= 0x10);

        await Fails(ErrorCode.CorruptArchive);

        Assert.Empty(Extracted());
        Assert.Equal(ErrorCode.CorruptArchive, (await Assert.ThrowsAsync<ZipflareException>(Test)).Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task WrongDeclaredSize_IsCorrupt(int delta)
    {
        BclZip(("file", Data(10_000), 0));
        Patch(b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(Directory_(b) + 24), 10_000 + delta));

        await Fails(ErrorCode.CorruptArchive);

        Assert.Empty(Extracted());
    }

    [Fact]
    public async Task TrailingBytesInCompressedData_AreCorrupt()
    {
        var content = Data(1000);
        using (var zip = ZipFile.Open(Zip, ZipArchiveMode.Create))
        {
            using var stream = zip.CreateEntry("file").Open();
            stream.Write(content);
        }

        // Grow the compressed data by three bytes, keeping every offset consistent.
        var bytes = File.ReadAllBytes(Zip);
        var directory = Directory_(bytes);
        byte[] grown = [.. bytes[..directory], 1, 2, 3, .. bytes[directory..]];
        var size = BinaryPrimitives.ReadInt32LittleEndian(grown.AsSpan(directory + 3 + 20));
        BinaryPrimitives.WriteInt32LittleEndian(grown.AsSpan(directory + 3 + 20), size + 3);
        BinaryPrimitives.WriteInt32LittleEndian(grown.AsSpan(grown.Length - 6), directory + 3);
        File.WriteAllBytes(Zip, grown);

        await Fails(ErrorCode.CorruptArchive);

        Assert.Empty(Extracted());
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("a/../../evil")]
    public async Task ZipSlip_IsUnsafe_AndWritesNothing(string name)
    {
        BclZip(("ok", Data(5), 0), (name, Data(5), 0));

        await Fails(ErrorCode.UnsafePath);

        Assert.Empty(Extracted());
        Assert.False(File.Exists(Path.Combine(_root, "evil")));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("a:b")]
    [InlineData("x.")]
    public async Task WindowsNames_AreUnsafeOnWindows(string name)
    {
        BclZip((name, Data(5), 0));

        if (OperatingSystem.IsWindows())
            await Fails(ErrorCode.UnsafePath);
        else
            await Extract();
    }

    [Theory]
    [InlineData("a", "a")]
    [InlineData("a", "A")]
    public async Task DuplicateEntries_UnderFail_AreRefused(string first, string second)
    {
        if (first != second && OperatingSystem.IsLinux())
            return;
        BclZip((first, Data(5), 0), (second, Data(6), 0));

        await Fails(ErrorCode.DestinationExists);

        Assert.Empty(Extracted());
    }

    [Theory]
    [InlineData(OverwritePolicy.Overwrite, 6)]
    [InlineData(OverwritePolicy.Skip, 5)]
    public async Task DuplicateEntries_HaveADeterministicWinner(OverwritePolicy policy, int length)
    {
        BclZip(("a", Data(5), 0), ("a", Data(6), 0));

        await Extract(new ExtractRequest(Zip, Out, Overwrite: policy));

        Assert.Equal(Data(length), File.ReadAllBytes(Path.Combine(Out, "a")));
    }

    [Theory]
    [InlineData(OverwritePolicy.Fail)]
    [InlineData(OverwritePolicy.Skip)]
    [InlineData(OverwritePolicy.Overwrite)]
    public async Task ExistingDestination_FollowsPolicy(OverwritePolicy policy)
    {
        BclZip(("a", Data(5), 0));
        Directory.CreateDirectory(Out);
        File.WriteAllText(Path.Combine(Out, "a"), "mine");
        var request = new ExtractRequest(Zip, Out, Overwrite: policy);

        if (policy == OverwritePolicy.Fail)
            await Fails(ErrorCode.DestinationExists, request);
        else
            await Extract(request);

        Assert.Equal(policy == OverwritePolicy.Overwrite ? Data(5) : "mine"u8.ToArray(), File.ReadAllBytes(Path.Combine(Out, "a")));
        Assert.Equal(policy == OverwritePolicy.Skip ? 1 : 0, _warnings.Count);
    }

    [Fact]
    public async Task ArchiveItself_IsNeverOverwritten()
    {
        BclZip(("in.zip", Data(5), 0));
        var before = File.ReadAllBytes(Zip);

        await Fails(ErrorCode.DestinationExists, new ExtractRequest(Zip, _root, Overwrite: OverwritePolicy.Overwrite));

        Assert.Equal(before, File.ReadAllBytes(Zip));
    }

    [Fact]
    public async Task Only_ExtractsTheSelection()
    {
        BclZip(("a", Data(1), 0), ("dir/b", Data(2), 0), ("dir/c", Data(3), 0), ("dirx", Data(4), 0));

        await Extract(new ExtractRequest(Zip, Out, Only: ["dir", "a"]));

        Assert.Equal(["a", "b", "c"], Extracted().Select(Path.GetFileName).Order());
        Assert.Equal(6, _progress[^1].TotalBytes);
    }

    [Fact]
    public async Task Only_WithUnknownName_IsUsageError()
    {
        BclZip(("a", Data(1), 0));

        await Fails(ErrorCode.Usage, new ExtractRequest(Zip, Out, Only: ["nope"]));
    }

    [Theory]
    [InlineData(20 * BlockSize, true)]
    [InlineData(4_000_000, false)]
    public async Task Cancel_LeavesNoFiles(int length, bool indexed)
    {
        if (indexed)
            await Compress(("file", Data(length)));
        else
            BclZip(("file", Data(length), 0));
        using var cancel = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Extract(ct: cancel.Token, onProgress: _ => cancel.Cancel()));

        Assert.Empty(Extracted());
    }

    [Fact]
    public async Task StrongEncryption_IsUnsupported_EvenWithAPassword()
    {
        BclZip(("a", Data(50), 0));
        Patch(b => b[Directory_(b) + 8] |= 0x41);
        await Fails(ErrorCode.UnsupportedFeature, new ExtractRequest(Zip, Out, Password: "x"));
        Assert.Empty(Extracted());
        Assert.Equal(EntryEncryption.Unsupported, new ListArchive(new ZipArchiveReaderFactory()).Execute(Zip)[0].Encryption);
    }

    [Fact]
    public async Task OtherCompression_IsUnsupported()
    {
        BclZip(("a", Data(5), 0));
        Patch(b => b[Directory_(b) + 10] = 12); // BZip2

        await Fails(ErrorCode.UnsupportedFeature);
    }

    [Fact]
    public void List_ReturnsEntries()
    {
        BclZip(("dir/", [], 0), ("ação.txt", Data(100), 0));

        var entries = new ListArchive(new ZipArchiveReaderFactory()).Execute(Zip);

        Assert.Equal(["dir/", "ação.txt"], entries.Select(e => e.Name));
        Assert.True(entries[0].IsDirectory);
        Assert.Equal(100, entries[1].Size);
    }

    [Fact]
    public void List_MissingFile_IsFailure() => Assert.Equal(
        ErrorCode.Failure,
        Assert.Throws<ZipflareException>(() => new ListArchive(new ZipArchiveReaderFactory()).Execute(Zip)).Code);

    /// <summary>Whatever the bytes say, the outcome is success or a ZipflareException.</summary>
    [Fact]
    public async Task DamagedArchives_NeverEscapeAsOtherExceptions()
    {
        await Compress(("file", Data(4 * BlockSize + 7)), ("d/small", Data(50)));
        var original = File.ReadAllBytes(Zip);
        var directory = Directory_(original);
        var index = original.AsSpan().IndexOf("TZIX"u8);
        var random = new Random(7);

        for (var i = 0; i < 1500; i++)
        {
            var bytes = original.ToArray();
            // Headers, index, directory and end records; every fifth run also truncates.
            var from = (i % 3) switch { 0 => 0, 1 => index, _ => directory };
            var span = i % 3 == 0 ? 80 : bytes.Length - from;
            for (var n = random.Next(1, 4); n > 0; n--)
            {
                var at = from + random.Next(span);
                if (random.Next(2) == 0)
                    bytes[at] = (byte)random.Next(256);
                else
                    bytes.AsSpan(at, Math.Min(4, bytes.Length - at)).Fill(0xFF);
            }

            File.WriteAllBytes(Zip, i % 5 == 0 ? bytes[..random.Next(bytes.Length)] : bytes);
            try
            {
                await Test();
            }
            catch (ZipflareException)
            {
            }
        }
    }

    /// <summary>Appends copies of the only central header: all of them claim the same data.</summary>
    private void RepeatCentralHeader(int copies)
    {
        var bytes = File.ReadAllBytes(Zip);
        var directory = Directory_(bytes);
        var header = bytes[directory..^22];
        byte[] result = [.. bytes[..directory], .. Enumerable.Repeat(header, copies).SelectMany(h => h), .. bytes[^22..]];
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(result.Length - 14), (ushort)copies);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(result.Length - 12), (ushort)copies);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(result.Length - 10), header.Length * copies);
        File.WriteAllBytes(Zip, result);
    }

    private ErrorCode ListError() => Assert.Throws<ZipflareException>(
        () => new ListArchive(new ZipArchiveReaderFactory()).Execute(Zip)).Code;

    [Theory]
    [InlineData(2)]
    [InlineData(50_000)]
    public async Task RepeatedCentralHeaders_AreCorrupt(int copies)
    {
        await Compress(("file", Data(3 * BlockSize)));
        RepeatCentralHeader(copies);

        Assert.Equal(ErrorCode.CorruptArchive, ListError());
        await Fails(ErrorCode.CorruptArchive, new ExtractRequest(Zip, Out, Overwrite: OverwritePolicy.Overwrite));
        Assert.Empty(Extracted());
    }

    [Fact]
    public void DataRunningIntoTheNextEntry_IsCorrupt()
    {
        using (var zip = ZipFile.Open(Zip, ZipArchiveMode.Create))
        {
            foreach (var name in new[] { "a", "b" })
            {
                using var stream = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                stream.Write(Data(100));
            }
        }

        // Stored or deflated, a few more bytes of "a" reach into the header of "b".
        Patch(b =>
        {
            foreach (var field in new[] { 20, 24 })
            {
                var at = b.AsSpan(Directory_(b) + field);
                BinaryPrimitives.WriteInt32LittleEndian(at, BinaryPrimitives.ReadInt32LittleEndian(at) + 40);
            }
        });

        Assert.Equal(ErrorCode.CorruptArchive, ListError());
    }

    [Fact]
    public async Task OnlyEntriesWithEnoughBlocks_UseTheBlockPipeline()
    {
        await Compress(("two", Data(2 * BlockSize)), ("four", Data(4 * BlockSize)), ("nine", Data(8 * BlockSize + 1)), ("one", Data(10)));
        var readers = new RecordingReaders();

        await new ExtractArchive(_files, new DeflateBlockCodec(), readers)
            .ExecuteAsync(new ExtractRequest(Zip, Out, Threads: 4), null, null, CancellationToken.None);

        Assert.Equal(["four", "nine"], readers.ByBlocks.Order());
        Assert.Equal(["one", "two"], readers.Whole.Order());
        foreach (var (name, length) in new[] { ("two", 2 * BlockSize), ("four", 4 * BlockSize), ("nine", 8 * BlockSize + 1), ("one", 10) })
            Assert.Equal(Data(length), File.ReadAllBytes(Path.Combine(Out, name)));
    }

    [Fact]
    public async Task List_70000Entries_ThroughZip64()
    {
        await using (var writer = new ZipArchiveWriterFactory(_files)
            .Create(Zip, new CompressionSettings(), null, OverwritePolicy.Fail)!)
        {
            for (var i = 0; i < 70_000; i++)
            {
                await writer.BeginEntryAsync(new EntrySource($"{i}", 0, DateTimeOffset.Now, null, false), CancellationToken.None);
                await writer.EndEntryAsync(CancellationToken.None);
            }

            await writer.CompleteAsync(CancellationToken.None);
        }

        var entries = new ListArchive(new ZipArchiveReaderFactory()).Execute(Zip);

        Assert.Equal(70_000, entries.Count);
        Assert.Equal("69999", entries[^1].Name);
    }

    [Fact]
    public async Task SizesAndOffset_FromTheZip64ExtraField()
    {
        BclZip(("first", Data(10), 0), ("second", Data(1000), 0));
        var bytes = File.ReadAllBytes(Zip);
        var end = bytes.Length - 22;
        var second = bytes.AsSpan(0, end).LastIndexOf("PK\u0001\u0002"u8);
        var header = bytes[second..end];
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(30))); // no extra field yet

        var extra = new byte[4 + 3 * 8];
        BinaryPrimitives.WriteUInt16LittleEndian(extra, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(extra.AsSpan(2), 3 * 8);
        var values = new[] { 24, 20, 42 }; // size, compressed size, offset: the order of the extra field
        for (var i = 0; i < values.Length; i++)
        {
            var field = header.AsSpan(values[i], 4);
            BinaryPrimitives.WriteInt64LittleEndian(extra.AsSpan(4 + i * 8), BinaryPrimitives.ReadUInt32LittleEndian(field));
            field.Fill(0xFF);
        }

        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(30), (ushort)extra.Length);
        byte[] result = [.. bytes[..second], .. header, .. extra, .. bytes[end..]];
        var size = result.AsSpan(result.Length - 10);
        BinaryPrimitives.WriteInt32LittleEndian(size, BinaryPrimitives.ReadInt32LittleEndian(size) + extra.Length);
        File.WriteAllBytes(Zip, result);

        await Extract();

        Assert.Equal(Data(1000), File.ReadAllBytes(Path.Combine(Out, "second")));
        Assert.Equal(1000, new ListArchive(new ZipArchiveReaderFactory()).Execute(Zip)[1].Size);
    }

    private sealed class RecordingReaders : IArchiveReaderFactory, IArchiveReader
    {
        private IArchiveReader _inner = null!;

        public System.Collections.Concurrent.ConcurrentBag<string> ByBlocks { get; } = [];
        public System.Collections.Concurrent.ConcurrentBag<string> Whole { get; } = [];
        public IReadOnlyList<ArchiveEntry> Entries => _inner.Entries;

        public IArchiveReader Open(string path, string? password)
        {
            _inner = new ZipArchiveReaderFactory().Open(path, password);
            return this;
        }

        public ValueTask<BlockIndex?> ReadIndexAsync(ArchiveEntry e, CancellationToken ct) => _inner.ReadIndexAsync(e, ct);

        public IAsyncEnumerable<EncodedBlock> ReadBlocksAsync(ArchiveEntry e, BlockIndex index, CancellationToken ct)
        {
            ByBlocks.Add(e.Name);
            return _inner.ReadBlocksAsync(e, index, ct);
        }

        public Stream OpenEntry(ArchiveEntry e)
        {
            Whole.Add(e.Name);
            return _inner.OpenEntry(e);
        }

        public ValueTask DisposeAsync() => _inner.DisposeAsync();
    }

    private sealed class Collector(List<ProgressInfo> list, Action<ProgressInfo>? then) : IProgress<ProgressInfo>
    {
        public void Report(ProgressInfo value)
        {
            list.Add(value);
            then?.Invoke(value);
        }
    }
}
