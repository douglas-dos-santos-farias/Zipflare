namespace Turbozip.Client.Tests;

// Not alongside the other tests that start processes: they delay the report that triggers the cancel.
[Collection("turbozip processes")]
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

    // The report that cancels may be read hundreds of milliseconds late on a busy two-core runner: the operation
    // must still be far from done by then. Only the test that compresses it all asks for less.
    private string Zeros(long length = 4L << 30)
    {
        using var file = File.Create(_temp.At("zeros.bin"));
        file.SetLength(length);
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
        var zeros = Zeros(1L << 30);
        await _client.CompressAsync([zeros], _temp.At("x.zip"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _client.ExtractAsync(
            _temp.At("x.zip"), _temp.At("out"), new() { Threads = 1 }, CancelAtStart, _cancel.Token));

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

    // A kill can cut a line in half: that is still a cancellation. A stand-in writes the broken line.
    [Fact]
    public async Task BrokenLineAfterCancel_IsOperationCanceled()
    {
        const string start = """{"type":"start","v":1,"totalBytes":1}""";
        var windows = OperatingSystem.IsWindows();
        var fake = _temp.At(windows ? "fake.cmd" : "fake.sh");
        File.WriteAllText(fake, windows
            ? $"@echo off\r\necho {start}\r\necho {{\"type\":\"pro\r\n"
            : $"#!/bin/sh\necho '{start}'\necho '{{\"type\":\"pro'\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var client = new TurbozipClient(new() { ExecutablePath = fake });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.TestAsync("x.zip", null, CancelAtStart, _cancel.Token));
    }

    [Fact]
    public async Task AlreadyCancelled_StartsNothing()
    {
        _cancel.Cancel();
        var client = new TurbozipClient(new() { ExecutablePath = _temp.At("nowhere") });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ListAsync("x.zip", _cancel.Token));
    }

    [Fact]
    public void Delete_RemovesOnlyTheTemporariesOfItsRun()
    {
        const string run = "0123456789abcdef";
        var ours = run + "00000000000000aa";
        Directory.CreateDirectory(_temp.At("sub"));
        string Put(params string[] name)
        {
            File.WriteAllText(_temp.At(name), "");
            return _temp.At(name);
        }

        Put($"x.zip.{ours}.tmp");
        Put("sub", $"x.zip.001.{ours}.tmp");
        // Another operation's closed volume, and another program's atomic write.
        var other = Put($"x.zip.002.{Guid.NewGuid():N}.tmp");
        var foreign = Put($"notes.{Guid.NewGuid():N}.tmp");
        var notTemporary = Put($"x.zip.{ours}");

        Temporaries.Delete(_temp.Path, run, recursive: true);

        Assert.Equal(new[] { other, foreign, notTemporary }.Order(), Files().Order());
    }
}
