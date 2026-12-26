using System.Runtime.CompilerServices;

namespace Turbozip.Application.Tests;

public class OrderedPipelineTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private int _produced;

    private async IAsyncEnumerable<int> Source(int count, [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < count; i++)
        {
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _produced);
            yield return i;
        }
    }

    private sealed class Result(int value) : IDisposable
    {
        public int Value => value;
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public async Task Sink_ReceivesResultsInSourceOrder()
    {
        var received = new List<int>();

        await OrderedPipeline.RunAsync(
            Source(200),
            i => { Thread.Sleep(Random.Shared.Next(5)); return i; },
            (i, _) => { received.Add(i); return ValueTask.CompletedTask; },
            degree: 8, CancellationToken.None).WaitAsync(Timeout);

        Assert.Equal(Enumerable.Range(0, 200), received);
    }

    [Fact]
    public async Task Work_NeverExceedsDegree()
    {
        int running = 0, peak = 0;

        await OrderedPipeline.RunAsync(
            Source(40),
            i =>
            {
                var now = Interlocked.Increment(ref running);
                InterlockedMax(ref peak, now);
                Thread.Sleep(5);
                Interlocked.Decrement(ref running);
                return i;
            },
            (_, _) => ValueTask.CompletedTask,
            degree: 2, CancellationToken.None).WaitAsync(Timeout);

        Assert.InRange(peak, 1, 2);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)))
            Interlocked.CompareExchange(ref target, value, current);
    }

    [Fact]
    public async Task InFlight_IsBounded()
    {
        var release = new TaskCompletionSource();

        var run = OrderedPipeline.RunAsync(
            Source(1000),
            i => i,
            async (_, _) => await release.Task,
            degree: 4, CancellationToken.None);
        await Task.Delay(200);
        var produced = Volatile.Read(ref _produced);
        release.SetResult();
        await run.WaitAsync(Timeout);

        Assert.InRange(produced, 1, 2 * 4 + 2);
        Assert.Equal(1000, _produced);
    }

    [Fact]
    public async Task WorkerException_PropagatesAndStopsSource()
    {
        var results = new System.Collections.Concurrent.ConcurrentBag<Result>();
        var delivered = new List<Result>();

        var run = OrderedPipeline.RunAsync(
            Source(10_000),
            i =>
            {
                if (i == 10)
                    throw new InvalidOperationException("boom");
                var result = new Result(i);
                results.Add(result);
                return result;
            },
            (r, _) => { delivered.Add(r); return ValueTask.CompletedTask; },
            degree: 4, CancellationToken.None);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => run.WaitAsync(Timeout));
        Assert.Equal("boom", error.Message);
        Assert.InRange(_produced, 11, 10 + 2 * 4 + 2);
        Assert.Equal(Enumerable.Range(0, 10), delivered.Select(r => r.Value));
        // Delivered results belong to the sink; every other one is disposed by the pipeline.
        Assert.All(results, r => Assert.Equal(r.Value > 10, r.Disposed));
    }

    [Fact]
    public async Task SinkException_DisposesUndeliveredResults()
    {
        var results = new System.Collections.Concurrent.ConcurrentBag<Result>();

        var run = OrderedPipeline.RunAsync(
            Source(100),
            i => { var result = new Result(i); results.Add(result); return result; },
            (_, _) => throw new IOException("disk full"),
            degree: 4, CancellationToken.None);

        await Assert.ThrowsAsync<IOException>(() => run.WaitAsync(Timeout));
        Assert.All(results, r => Assert.Equal(r.Value > 0, r.Disposed));
    }

    [Fact]
    public async Task SourceException_Propagates()
    {
        static async IAsyncEnumerable<int> Failing()
        {
            yield return 1;
            await Task.Yield();
            throw new IOException("read failed");
        }

        var run = OrderedPipeline.RunAsync(
            Failing(), i => i, (_, _) => ValueTask.CompletedTask, degree: 2, CancellationToken.None);

        await Assert.ThrowsAsync<IOException>(() => run.WaitAsync(Timeout));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_Throws_OperationCanceled(bool sinkHonorsToken)
    {
        using var cancel = new CancellationTokenSource();
        var results = new System.Collections.Concurrent.ConcurrentBag<Result>();
        var delivered = new List<Result>();

        var run = OrderedPipeline.RunAsync(
            Source(int.MaxValue),
            i => { var result = new Result(i); results.Add(result); return result; },
            async (r, ct) =>
            {
                delivered.Add(r);
                if (r.Value == 5)
                    cancel.Cancel();
                if (sinkHonorsToken)
                    await Task.Delay(1, ct);
            },
            degree: 4, cancel.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(Timeout));
        Assert.Equal(6, delivered.Count);
        Assert.All(results, r => Assert.Equal(r.Value > 5, r.Disposed));
    }
}
