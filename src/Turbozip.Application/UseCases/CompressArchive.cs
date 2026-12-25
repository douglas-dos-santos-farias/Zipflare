using System.IO.Hashing;
using System.Runtime.CompilerServices;
using Turbozip.Application.Ports;
using Turbozip.Domain;

namespace Turbozip.Application.UseCases;

public record ProgressInfo(long ProcessedBytes, long TotalBytes, string CurrentEntry);

public record CompressRequest(
    IReadOnlyList<string> Inputs,
    string Output,
    CompressionSettings Settings,
    string? Password = null,
    OverwritePolicy Overwrite = OverwritePolicy.Fail);

public sealed class CompressArchive(IFileSystem files, IBlockCodec codec, IArchiveWriterFactory writers)
{
    public async Task ExecuteAsync(
        CompressRequest request, IProgress<ProgressInfo>? progress, Action<string>? warn, CancellationToken ct)
    {
        warn ??= _ => { };
        try
        {
            var sources = files.Scan(request.Inputs, request.Output, warn, request.Settings.VolumeSize is not null, ct);
            Validate(sources);
            ct.ThrowIfCancellationRequested();

            await using var writer = writers.Create(request.Output, request.Settings, request.Password, request.Overwrite);
            if (writer is null)
            {
                warn($"Skipping existing destination: '{request.Output}'.");
                return;
            }

            var total = sources.Sum(s => s.Entry.Size);
            long processed = 0;
            progress?.Report(new ProgressInfo(0, total, ""));

            // One pipeline for every block of every file, so small files compress in parallel with each other.
            await OrderedPipeline.RunAsync(
                ReadAsync(sources, request.Settings.BlockSize, ct),
                block => Compress(block, request.Settings.Level),
                async (block, token) =>
                {
                    using (block)
                    {
                        if (block.IsFirst)
                            await writer.BeginEntryAsync(block.Entry, token).ConfigureAwait(false);
                        if (block.Data is { } data)
                            await writer.WriteBlockAsync(data.Memory, block.Length, block.Crc32, token).ConfigureAwait(false);
                        if (block.IsLast)
                            await writer.EndEntryAsync(token).ConfigureAwait(false);

                        processed += block.Length;
                        progress?.Report(new ProgressInfo(processed, total, block.Entry.Name));
                    }
                },
                request.Settings.DegreeOfParallelism,
                ct).ConfigureAwait(false);

            await writer.CompleteAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new TurbozipException(ErrorCode.Failure, e.Message, e);
        }
    }

    private static void Validate(IReadOnlyList<SourceFile> sources)
    {
        if (sources.Count == 0)
            throw new TurbozipException(ErrorCode.Usage, "There is nothing to compress.");

        // Ignoring case: such entries overwrite each other when extracted on Windows or macOS.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
        {
            if (!names.Add(source.Entry.Name.TrimEnd('/')))
                throw new TurbozipException(ErrorCode.Usage, $"Two inputs have the same entry name: '{source.Entry.Name}'.");
        }
    }

    /// <summary>Every file in blocks of exactly <paramref name="blockSize"/> except its last one.</summary>
    private async IAsyncEnumerable<RawBlock> ReadAsync(
        IReadOnlyList<SourceFile> sources, int blockSize, [EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var source in sources)
        {
            ct.ThrowIfCancellationRequested();
            if (source.Entry.IsDirectory)
            {
                yield return new RawBlock(source.Entry, null, true, true);
                continue;
            }

            // Empty files are opened too: they may be unreadable or no longer empty.
            var stream = files.OpenRead(source.FullPath);
            await using (stream.ConfigureAwait(false))
            {
                var remaining = source.Entry.Size;
                var first = true;
                do
                {
                    var length = (int)Math.Min(blockSize, remaining);
                    remaining -= length;
                    var data = length > 0 ? PooledBuffer.Rent(length) : null;
                    try
                    {
                        if (data is not null
                            && await stream.ReadAtLeastAsync(data.Memory, length, false, ct).ConfigureAwait(false) != length)
                        {
                            throw Changed(source);
                        }

                        // The end must be where the scan said it was.
                        if (remaining == 0 && await stream.ReadAsync(new byte[1], ct).ConfigureAwait(false) != 0)
                            throw Changed(source);
                    }
                    catch
                    {
                        data?.Dispose();
                        throw;
                    }

                    yield return new RawBlock(source.Entry, data, first, remaining == 0);
                    first = false;
                }
                while (remaining > 0);
            }
        }
    }

    private CompressedBlock Compress(RawBlock block, int level)
    {
        using var input = block.Data;
        return input is null
            ? new CompressedBlock(block.Entry, null, 0, 0, block.IsFirst, block.IsLast)
            : new CompressedBlock(
                block.Entry,
                codec.Compress(input.Memory, block.IsLast, level),
                input.Length,
                Crc32.HashToUInt32(input.Memory.Span),
                block.IsFirst,
                block.IsLast);
    }

    private static TurbozipException Changed(SourceFile source) =>
        new(ErrorCode.Failure, $"'{source.FullPath}' changed size while being read.");

    private sealed record RawBlock(EntrySource Entry, PooledBuffer? Data, bool IsFirst, bool IsLast);

    private sealed record CompressedBlock(
        EntrySource Entry, PooledBuffer? Data, int Length, uint Crc32, bool IsFirst, bool IsLast) : IDisposable
    {
        public void Dispose() => Data?.Dispose();
    }
}
