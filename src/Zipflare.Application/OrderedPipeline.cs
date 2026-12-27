using System.Threading.Channels;

namespace Zipflare.Application;

/// <summary>Runs <c>work</c> in parallel and hands the results to <c>sink</c> in source order.</summary>
public static class OrderedPipeline
{
    /// <remarks>
    /// At most <c>2 * degree + 1</c> items are in flight. Every item read from the source is passed to
    /// <c>work</c>, even after a failure, so <c>work</c> can own what it receives. A result belongs to
    /// <c>sink</c> once passed to it; results that never get there are disposed here if disposable.
    /// The source must honor the enumerator's cancellation token.
    /// </remarks>
    public static async Task RunAsync<TIn, TOut>(
        IAsyncEnumerable<TIn> source,
        Func<TIn, TOut> work,
        Func<TOut, CancellationToken, ValueTask> sink,
        int degree,
        CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(degree);

        var queue = Channel.CreateBounded<Task<TOut>>(degree * 2);
        var workers = new SemaphoreSlim(degree);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var producer = ProduceAsync();
        try
        {
            await foreach (var pending in queue.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false))
            {
                var result = await pending.ConfigureAwait(false);
                if (ct.IsCancellationRequested)
                {
                    (result as IDisposable)?.Dispose();
                    ct.ThrowIfCancellationRequested();
                }

                await sink(result, ct).ConfigureAwait(false);
            }

            await producer.ConfigureAwait(false); // surfaces source failures
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await producer.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            while (queue.Reader.TryRead(out var pending))
            {
                await ((Task)pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                if (pending.IsCompletedSuccessfully)
                    (pending.Result as IDisposable)?.Dispose();
            }
        }

        async Task ProduceAsync()
        {
            try
            {
                await using var items = source.GetAsyncEnumerator(stop.Token);
                // Wait for room before reading, so an item is never read without a place to put it.
                while (await queue.Writer.WaitToWriteAsync(stop.Token).ConfigureAwait(false)
                    && await items.MoveNextAsync().ConfigureAwait(false))
                {
                    queue.Writer.TryWrite(RunWorkAsync(items.Current)); // single writer: there is room
                }
            }
            finally
            {
                queue.Writer.Complete();
            }
        }

        // No token on purpose: work must receive every item to release what it holds.
        Task<TOut> RunWorkAsync(TIn item) => Task.Run(async () =>
        {
            await workers.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                return work(item);
            }
            finally
            {
                workers.Release();
            }
        }, CancellationToken.None);
    }
}
