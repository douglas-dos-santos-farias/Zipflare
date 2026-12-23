using System.IO.Compression;
using Turbozip.Application.Ports;
using Turbozip.Application.UseCases;
using Turbozip.Domain;
using Turbozip.Infrastructure.Deflate;
using Turbozip.Infrastructure.FileSystem;
using Turbozip.Infrastructure.Zip;

namespace Turbozip.Application.Tests;

public sealed class CompressArchiveTests : IDisposable
{
    private const int BlockSize = CompressionSettings.MinBlockSize;

    private readonly string _root = Directory.CreateTempSubdirectory("turbozip-compress-").FullName;
    private readonly HookedFileSystem _files = new();
    private readonly List<ProgressInfo> _progress = [];

    private string Output => Path.Combine(_root, "out.zip");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string name, byte[] content)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static byte[] Data(int length)
    {
        var data = new byte[length];
        new Random(length).NextBytes(data.AsSpan(0, length / 2));
        return data;
    }

    private Task Run(CompressRequest request, CancellationToken ct = default) =>
        new CompressArchive(_files, new DeflateBlockCodec(), new ZipArchiveWriterFactory(_files))
            .ExecuteAsync(request, new Collector(_progress), null, ct)
            .WaitAsync(TimeSpan.FromSeconds(60), CancellationToken.None);

    private Task Run(params string[] inputs) =>
        Run(new CompressRequest(inputs, Output, new CompressionSettings(Threads: 4, BlockSize: BlockSize)));

    private static byte[] Read(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private void AssertNoOutput() => Assert.Empty(Directory.GetFiles(_root, "out.zip*"));

    private async Task<TurbozipException> Fails(ErrorCode code, params string[] inputs)
    {
        var error = await Assert.ThrowsAsync<TurbozipException>(() => Run(inputs));
        Assert.Equal(code, error.Code);
        AssertNoOutput();
        return error;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(2 * BlockSize)]
    [InlineData(2 * BlockSize + 1)]
    public async Task RoundTrip(int length)
    {
        var content = Data(length);

        await Run(Write("file.bin", content));

        using var zip = ZipFile.OpenRead(Output);
        var entry = Assert.Single(zip.Entries);
        Assert.Equal("file.bin", entry.FullName);
        Assert.Equal(content, Read(entry));
        Assert.Equal(new ProgressInfo(length, length, "file.bin"), _progress[^1]);
    }

    [Fact]
    public async Task Tree_WithManySmallFiles_EachReadOnce()
    {
        for (var i = 0; i < 500; i++)
            Write($"tree/{i % 7}/{i}.txt", Data(i));
        Directory.CreateDirectory(Path.Combine(_root, "tree", "empty"));
        var read = new Dictionary<string, long>();
        var opened = new List<string>();
        _files.Open = path =>
        {
            opened.Add(path);
            return new CountingStream(File.OpenRead(path), n => read[path] = read.GetValueOrDefault(path) + n);
        };

        await Run(Path.Combine(_root, "tree"));

        using var zip = ZipFile.OpenRead(Output);
        Assert.Equal(500 + 9, zip.Entries.Count); // files, then tree/, 0..6 and empty
        Assert.NotNull(zip.GetEntry("tree/empty/"));
        for (var i = 0; i < 500; i++)
            Assert.Equal(Data(i), Read(zip.GetEntry($"tree/{i % 7}/{i}.txt")!));
        Assert.Equal(500, opened.Count);
        Assert.Equal(500, opened.Distinct().Count());
        Assert.All(opened, path => Assert.Equal(new FileInfo(path).Length, read.GetValueOrDefault(path)));
        var total = Enumerable.Range(0, 500).Sum(i => (long)i);
        Assert.Equal((total, total), (_progress[^1].ProcessedBytes, _progress[^1].TotalBytes));
    }

    [Theory]
    [InlineData("a.txt", "a.txt")]
    [InlineData("A.txt", "a.TXT")]
    public async Task DuplicateNames_ThrowsBeforeCreatingOutput(string first, string second)
    {
        var created = false;
        _files.Creating = () => created = true;

        await Fails(ErrorCode.Usage, Write("x/" + first, [1]), Write("y/" + second, [2]));

        Assert.False(created);
    }

    [Theory]
    [InlineData(100, 99)]
    [InlineData(100, 101)]
    [InlineData(100, 0)]
    [InlineData(0, 1)]
    [InlineData(2 * BlockSize, BlockSize)]
    public async Task FileShrinks_Or_Grows_Aborts(int declared, int actual)
    {
        var input = Write("file.bin", Data(declared));
        _files.Open = path =>
        {
            File.WriteAllBytes(path, Data(actual));
            return File.OpenRead(path);
        };

        await Fails(ErrorCode.Failure, input);
    }

    [Fact]
    public async Task Cancel_LeavesNoFiles()
    {
        for (var i = 0; i < 20; i++)
            Write($"tree/{i}.bin", Data(3 * BlockSize));
        using var cancel = new CancellationTokenSource();
        var opened = 0;
        _files.Open = path =>
        {
            if (++opened == 5)
                cancel.Cancel();
            return File.OpenRead(path);
        };
        var request = new CompressRequest([Path.Combine(_root, "tree")], Output, new CompressionSettings(Threads: 2, BlockSize: BlockSize));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(request, cancel.Token));

        AssertNoOutput();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnreadableInput_LeavesNoFiles(bool vanished)
    {
        var first = Write("a.bin", Data(100));
        var second = Write("b.bin", Data(100));
        Exception raw = vanished ? new FileNotFoundException("gone") : new UnauthorizedAccessException("denied");
        _files.Open = path => path == second ? throw raw : File.OpenRead(path);

        var error = await Fails(ErrorCode.Failure, first, second);

        Assert.Same(raw, error.InnerException);
    }

    [Fact]
    public async Task MissingOutputFolder_IsAFailure()
    {
        var request = new CompressRequest([Write("a.bin", [1])], Path.Combine(_root, "missing", "out.zip"), new CompressionSettings());

        var error = await Assert.ThrowsAsync<TurbozipException>(() => Run(request));

        Assert.Equal(ErrorCode.Failure, error.Code);
    }

    [Fact]
    public async Task NoEntries_IsAUsageError()
    {
        _files.Entries = [];

        await Fails(ErrorCode.Usage, _root);
    }

    [Theory]
    [InlineData("secret", null)]
    [InlineData(null, 1L << 20)]
    public async Task UnsupportedOptions_WriteNothing(string? password, long? volumeSize)
    {
        var request = new CompressRequest([Write("a.bin", [1])], Output, new CompressionSettings(VolumeSize: volumeSize), password);

        var error = await Assert.ThrowsAsync<TurbozipException>(() => Run(request));

        Assert.Equal(ErrorCode.UnsupportedFeature, error.Code);
        AssertNoOutput();
    }

    [Fact]
    public async Task Skip_KeepsTheExistingOutput()
    {
        var input = Write("a.bin", [1]);
        Write("out.zip", [42]);

        await Run(new CompressRequest([input], Output, new CompressionSettings(), Overwrite: OverwritePolicy.Skip));

        Assert.Equal([42], File.ReadAllBytes(Output));
    }

    private sealed class Collector(List<ProgressInfo> reports) : IProgress<ProgressInfo>
    {
        public void Report(ProgressInfo value) => reports.Add(value);
    }

    /// <summary>The real file system, with places to inject trouble.</summary>
    private sealed class HookedFileSystem : IFileSystem
    {
        private readonly LocalFileSystem _inner = new();

        public Func<string, Stream>? Open { get; set; }
        public Action? Creating { get; set; }
        public IReadOnlyList<SourceFile>? Entries { get; set; }

        public IReadOnlyList<SourceFile> Scan(IReadOnlyList<string> inputs, string excludedPath, Action<string> warn) =>
            Entries ?? _inner.Scan(inputs, excludedPath, warn);

        public Stream OpenRead(string path) => Open?.Invoke(path) ?? _inner.OpenRead(path);

        public IOutputFile? CreateOutput(string path, OverwritePolicy policy)
        {
            Creating?.Invoke();
            return _inner.CreateOutput(path, policy);
        }

        public void CreateDirectory(string path) => _inner.CreateDirectory(path);
    }

    private sealed class CountingStream(Stream inner, Action<int> count) : Stream
    {
        public override int Read(byte[] buffer, int offset, int length)
        {
            var read = inner.Read(buffer, offset, length);
            count(read);
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var read = await inner.ReadAsync(buffer, ct);
            count(read);
            return read;
        }

        protected override void Dispose(bool disposing) => inner.Dispose();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int length) => throw new NotSupportedException();
    }
}
