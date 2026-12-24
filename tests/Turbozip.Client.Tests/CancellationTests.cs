namespace Turbozip.Client.Tests;

public sealed class CancellationTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly CancellationTokenSource _cancel = new();
    private readonly TurbozipClient _client = new(new() { ExecutablePath = ClientTests.Executable });

    public void Dispose()
    {
        _cancel.Dispose();
        _temp.Dispose();
    }

    private sealed class On(Func<TurbozipProgress, bool> when, Action then) : IProgress<TurbozipProgress>
    {
        public void Report(TurbozipProgress value)
        {
            if (when(value))
                then();
        }
    }

    private On CancelAtStart => new(_ => true, _cancel.Cancel);

    private On CancelOnceWriting => new(p => p.ProcessedBytes > 0, _cancel.Cancel);

    // Long enough at level 9 with one thread to be cancelled half way.
    private string Zeros()
    {
        using var file = File.Create(_temp.At("zeros.bin"));
        file.SetLength(256L << 20);
        return file.Name;
    }

    private static CompressOptions Slow(long? volumeSize = null) => new() { Level = 9, Threads = 1, VolumeSize = volumeSize };

    private string[] Files() => Directory.GetFiles(_temp.Path, "*", SearchOption.AllDirectories);

    [Theory]
    [InlineData(null)]
    [InlineData(65536L)]
    public async Task Cancel_Compress_Throws_AndLeavesNoFiles(long? volumeSize)
    {
        var zeros = Zeros();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _client.CompressAsync(
            [zeros], _temp.At("x.zip"), Slow(volumeSize), CancelAtStart, _cancel.Token));

        Assert.Equal([zeros], Files());
    }

    [Fact]
    public async Task Cancel_Extract_Throws_AndLeavesNoFiles()
    {
        var zeros = Zeros();
        await _client.CompressAsync([zeros], _temp.At("x.zip"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _client.ExtractAsync(
            _temp.At("x.zip"), _temp.At("out"), null, CancelAtStart, _cancel.Token));

        Assert.Equal([_temp.At("x.zip"), zeros], Files().Order());
    }

    [Fact]
    public async Task ZeroCancelTimeout_KillsAndCleans()
    {
        var zeros = Zeros();
        var client = new TurbozipClient(new() { ExecutablePath = ClientTests.Executable, CancelTimeout = TimeSpan.Zero });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.CompressAsync(
            [zeros], _temp.At("x.zip"), Slow(65536), CancelOnceWriting, _cancel.Token));

        Assert.Equal([zeros], Files());
    }

    [Fact]
    public async Task ThrowingProgress_KillsAndCleans()
    {
        var zeros = Zeros();

        await Assert.ThrowsAsync<InvalidDataException>(() => _client.CompressAsync(
            [zeros], _temp.At("x.zip"), Slow(), new On(p => p.ProcessedBytes > 0, () => throw new InvalidDataException())));

        Assert.Equal([zeros], Files());
    }

    [Fact]
    public async Task AlreadyCancelled_StartsNothing()
    {
        _cancel.Cancel();
        var client = new TurbozipClient(new() { ExecutablePath = _temp.At("nowhere") });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ListAsync("x.zip", _cancel.Token));
    }

    [Fact]
    public void Delete_RemovesOnlyItsOwn()
    {
        var started = DateTime.UtcNow;
        var suffix = $".{Guid.NewGuid():N}.tmp";
        Directory.CreateDirectory(_temp.At("sub"));
        string Put(params string[] name)
        {
            File.WriteAllText(_temp.At(name), "");
            return _temp.At(name);
        }

        Put("x.zip" + suffix);
        Put("sub", "x.zip.001" + suffix);
        var busy = Put("x.zip.002" + suffix);
        var old = Put("x.zip.003" + suffix);
        File.SetLastWriteTimeUtc(old, started.AddHours(-1));
        var notOurs = Put("x.zip.notes.tmp");
        var otherName = Put("y.zip" + suffix);

        using (new FileStream(busy, FileMode.Open, FileAccess.Write, FileShare.None))
            Temporaries.Delete(_temp.Path, "x.zip", recursive: true, started);

        Assert.Equal(new[] { busy, old, notOurs, otherName }.Order(), Files().Order());
    }
}
