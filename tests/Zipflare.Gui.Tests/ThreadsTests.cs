using Zipflare.Application;
using Zipflare.Application.Ports;
using Zipflare.Application.UseCases;
using Zipflare.Domain;
using Zipflare.Gui.ViewModels;
using Zipflare.Infrastructure.Deflate;
using Zipflare.Infrastructure.FileSystem;
using Zipflare.Infrastructure.Zip;

namespace Zipflare.Gui.Tests;

public sealed class ThreadsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly SlowCodec _codec = new();
    private readonly Engine _engine;
    private OperationViewModel? _shown;

    public ThreadsTests()
    {
        var files = new LocalFileSystem();
        var readers = new ZipArchiveReaderFactory();
        _engine = Engine.Create() with
        {
            Compress = new CompressArchive(files, _codec, new ZipArchiveWriterFactory(files)),
            Extract = new ExtractArchive(files, _codec, readers),
        };
    }

    public void Dispose() => _dir.Dispose();

    /// <summary>Slow enough for calls to overlap whenever more than one thread is at work.</summary>
    private sealed class SlowCodec : IBlockCodec
    {
        private readonly DeflateBlockCodec _inner = new();
        private int _running;

        public int Peak { get; private set; }

        public PooledBuffer Compress(ReadOnlyMemory<byte> input, bool isLast, int level) =>
            Track(() => _inner.Compress(input, isLast, level));

        public PooledBuffer Decompress(ReadOnlyMemory<byte> input, int uncompressedLength) =>
            Track(() => _inner.Decompress(input, uncompressedLength));

        public void Reset() => Peak = 0;

        private PooledBuffer Track(Func<PooledBuffer> work)
        {
            var now = Interlocked.Increment(ref _running);
            lock (_inner)
                Peak = Math.Max(Peak, now);
            Thread.Sleep(30);
            try
            {
                return work();
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }
    }

    [Fact]
    public void Choices_AreAllCores_ThenOneToTheMachine()
    {
        var cores = Environment.ProcessorCount;

        Assert.Equal($"All ({cores})", ThreadChoices.Items[0]);
        Assert.Equal(cores + 1, ThreadChoices.Items.Count);
        Assert.Equal((null, (int?)1), (ThreadChoices.Value(0), ThreadChoices.Value(1)));
    }

    [Fact]
    public async Task OneThread_LimitsCompressionAndExtraction()
    {
        var compress = new CompressViewModel(_engine, new FakeDialogs(), operation => _shown = operation);
        compress.AddPaths([_dir.File("a.bin", TempDir.Random(8 << 20))]);
        compress.ThreadsIndex = 1;

        await compress.CompressCommand.ExecuteAsync(null);
        await _shown!.RunAsync();

        Assert.Equal((OperationState.Succeeded, 1), (_shown.State, _codec.Peak));

        _codec.Reset();
        var archive = await ArchiveViewModel.OpenAsync(
            _dir.At("a.zip"), _engine, new FakeDialogs(), operation => _shown = operation);
        archive.Destination = _dir.At("out");
        archive.ThreadsIndex = 1;

        await archive.ExtractAllCommand.ExecuteAsync(null);
        await _shown!.RunAsync();

        Assert.Equal((OperationState.Succeeded, 1), (_shown.State, _codec.Peak));
    }
}
