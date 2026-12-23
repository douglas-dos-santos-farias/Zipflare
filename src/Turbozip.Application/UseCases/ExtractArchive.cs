using System.IO.Hashing;
using Turbozip.Application.Ports;
using Turbozip.Domain;

namespace Turbozip.Application.UseCases;

public record ExtractRequest(
    string Archive,
    string Destination,
    string? Password = null,
    OverwritePolicy Overwrite = OverwritePolicy.Fail,
    int? Threads = null,
    IReadOnlyCollection<string>? Only = null);

public sealed class ExtractArchive(IFileSystem files, IBlockCodec codec, IArchiveReaderFactory readers)
{
    private const int CopyBufferSize = 1 << 20;
    private const int TypeMask = 0xF000; // S_IFMT
    private const int SymbolicLink = 0xA000; // S_IFLNK

    public Task ExecuteAsync(
        ExtractRequest request, IProgress<ProgressInfo>? progress, Action<string>? warn, CancellationToken ct)
    {
        warn ??= _ => { };
        return RunAsync(request.Archive, request.Password, request.Threads, progress, async (reader, extraction) =>
        {
            var plan = Plan(request, Select(reader.Entries, request.Only), warn);

            // Opening checks the password: better refused before any folder is created.
            if (plan.Files.Find(f => f.Entry.Encryption != EntryEncryption.None) is { Entry: { } encrypted })
                reader.OpenEntry(encrypted).Dispose();

            // Parents first, so that each folder is seen as new or as the user's before its children create it.
            var folders = plan.Folders.OrderBy(f => f.Path.Length)
                .Where(f => files.CreateDirectory(f.Path) || request.Overwrite == OverwritePolicy.Overwrite)
                .ToList();

            await extraction(
                plan.Files.ConvertAll(f => f.Entry),
                i =>
                {
                    var (entry, path) = plan.Files[i];
                    files.CreateDirectory(Path.GetDirectoryName(path)!);
                    var output = files.CreateOutput(path, request.Overwrite);
                    if (output is null)
                        warn($"Skipping existing file: '{path}'.");
                    return output;
                }).ConfigureAwait(false);

            // Only now: writing into a folder changes its date, and its mode may forbid writing. Deepest first.
            foreach (var (entry, path) in Enumerable.Reverse(folders))
            {
                ct.ThrowIfCancellationRequested();
                files.RestoreDirectory(path, entry.Modified, entry.UnixMode);
            }
        }, ct);
    }

    internal Task TestAsync(
        string archive, string? password, int? threads, IProgress<ProgressInfo>? progress, CancellationToken ct) =>
        RunAsync(archive, password, threads, progress, async (reader, extraction) =>
        {
            var entries = reader.Entries.Where(e => !e.IsDirectory).ToList();
            entries.ForEach(EnsureSupported);
            await extraction(entries, _ => new NullOutput()).ConfigureAwait(false);
        }, ct);

    /// <summary>Writes each entry to what <c>open</c> returns for its position; null skips it.</summary>
    private delegate Task Extraction(List<ArchiveEntry> entries, Func<int, IOutputFile?> open);

    private async Task RunAsync(
        string archive,
        string? password,
        int? threads,
        IProgress<ProgressInfo>? progress,
        Func<IArchiveReader, Extraction, Task> run,
        CancellationToken ct)
    {
        // The same limits as compression.
        var degree = new CompressionSettings(Threads: threads).DegreeOfParallelism;

        try
        {
            var reader = readers.Open(archive, password);
            await using (reader.ConfigureAwait(false))
            {
                await run(reader, (entries, open) => WriteAsync(reader, entries, open, degree, progress, ct))
                    .ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new TurbozipException(ErrorCode.Failure, e.Message, e);
        }
    }

    private async Task WriteAsync(
        IArchiveReader reader,
        List<ArchiveEntry> entries,
        Func<int, IOutputFile?> open,
        int degree,
        IProgress<ProgressInfo>? progress,
        CancellationToken ct)
    {
        // Sizes come from the archive: saturate instead of overflowing.
        var total = entries.Aggregate(0L, (sum, e) => sum > long.MaxValue - e.Size ? long.MaxValue : sum + e.Size);
        long processed = 0;
        var gate = new Lock();
        progress?.Report(new ProgressInfo(0, total, ""));
        void Report(ArchiveEntry entry, long bytes)
        {
            lock (gate)
            {
                processed += bytes;
                progress?.Report(new ProgressInfo(processed, total, entry.Name));
            }
        }

        // An entry with fewer blocks than threads would leave some idle: such entries run side by side instead.
        // Only the choice is kept: the indexes of a large archive do not all belong in memory.
        var split = new List<int>();
        var whole = new List<int>();
        for (var i = 0; i < entries.Count; i++)
        {
            var index = await reader.ReadIndexAsync(entries[i], ct).ConfigureAwait(false);
            (index?.CompressedSizes.Length >= degree ? split : whole).Add(i);
        }

        await Parallel.ForEachAsync(
            whole,
            new ParallelOptions { MaxDegreeOfParallelism = degree, CancellationToken = ct },
            async (i, token) =>
            {
                var entry = entries[i];
                var output = open(i);
                if (output is null)
                {
                    Report(entry, entry.Size);
                    return;
                }

                await using (output.ConfigureAwait(false))
                {
                    var crc = new Crc32();
                    using var buffer = PooledBuffer.Rent(CopyBufferSize);
                    using var content = reader.OpenEntry(entry);
                    int read;
                    do
                    {
                        token.ThrowIfCancellationRequested();
                        read = content.ReadAtLeast(buffer.Memory.Span, buffer.Length, throwOnEndOfStream: false);
                        crc.Append(buffer.Memory.Span[..read]);
                        await output.Stream.WriteAsync(buffer.Memory[..read], token).ConfigureAwait(false);
                        Report(entry, read);
                    }
                    while (read == buffer.Length);

                    Finish(entry, output, crc.GetCurrentHashAsUInt32());
                }
            }).ConfigureAwait(false);

        foreach (var position in split)
        {
            ct.ThrowIfCancellationRequested();
            var entry = entries[position];
            var index = await reader.ReadIndexAsync(entry, ct).ConfigureAwait(false)
                ?? throw new TurbozipException(ErrorCode.Failure, "The archive changed while being read.");
            var output = open(position);
            if (output is null)
            {
                Report(entry, entry.Size);
                continue;
            }

            await using (output.ConfigureAwait(false))
            {
                output.Stream.SetLength(entry.Size);
                uint crc = 0;
                await OrderedPipeline.RunAsync(
                    reader.ReadBlocksAsync(entry, index, ct),
                    Inflate,
                    async (block, token) =>
                    {
                        using (block)
                        {
                            await output.Stream.WriteAsync(block.Data.Memory, token).ConfigureAwait(false);
                            crc = Crc32Combine.Combine(crc, block.Crc32, block.Data.Length);
                            Report(entry, block.Data.Length);
                        }
                    },
                    degree,
                    ct).ConfigureAwait(false);

                Finish(entry, output, crc);
            }
        }
    }

    private DecodedBlock Inflate(EncodedBlock block)
    {
        using var input = block.Data;
        block.Decrypt?.Invoke(input.Memory);
        var data = codec.Decompress(input.Memory, block.UncompressedLength);
        return new DecodedBlock(data, Crc32.HashToUInt32(data.Memory.Span));
    }

    private static void Finish(ArchiveEntry entry, IOutputFile output, uint crc)
    {
        // Without one, reading the entry to its end has already authenticated it.
        if (entry.HasCrc && crc != entry.Crc32)
            throw new TurbozipException(
                ErrorCode.CorruptArchive,
                $"CRC mismatch in '{entry.Name}'."
                    + (entry.Encryption == EntryEncryption.ZipCrypto ? " The password may be wrong." : ""));

        output.Commit(entry.Modified, entry.UnixMode);
    }

    private static List<ArchiveEntry> Select(IReadOnlyList<ArchiveEntry> entries, IReadOnlyCollection<string>? only)
    {
        if (only is null)
            return [.. entries];

        // A name selects the entry itself or, as a folder, everything under it.
        var wanted = only.Select(Normalize).ToHashSet(StringComparer.Ordinal);
        var found = new HashSet<string>(StringComparer.Ordinal);
        var selected = entries.Where(entry =>
        {
            var name = Normalize(entry.Name);
            var matches = false;
            for (var end = name.Length; end > 0; end = name.LastIndexOf('/', end - 1))
            {
                if (wanted.Contains(name[..end]))
                {
                    found.Add(name[..end]);
                    matches = true;
                }
            }

            return matches;
        }).ToList();

        return wanted.Except(found).FirstOrDefault() is { } missing
            ? throw new TurbozipException(ErrorCode.Usage, $"Not in the archive: '{missing}'.")
            : selected;

        // "./-name" is how a name that looks like an option is given on the command line.
        static string Normalize(string name)
        {
            var normalized = name.Replace('\\', '/').TrimEnd('/');
            return normalized.StartsWith("./", StringComparison.Ordinal) ? normalized[2..] : normalized;
        }
    }

    /// <summary>Every check that needs no data, so a refused archive leaves nothing behind.</summary>
    private static ExtractionPlan Plan(ExtractRequest request, List<ArchiveEntry> entries, Action<string> warn)
    {
        var archive = Path.GetFullPath(request.Archive);
        var comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var plan = new ExtractionPlan([], []);
        var positions = new Dictionary<string, int>(comparer);

        foreach (var entry in entries)
        {
            if (entry.UnixMode is { } mode && (mode & TypeMask) == SymbolicLink)
            {
                warn($"Skipping link: '{entry.Name}'.");
                continue;
            }

            var path = EntryPath.Resolve(request.Destination, entry.Name);
            if (entry.IsDirectory)
            {
                plan.Folders.Add((entry, Path.TrimEndingDirectorySeparator(path)));
                continue;
            }

            EnsureSupported(entry);

            // Only Skip leaves the archive alone on its own.
            if (request.Overwrite == OverwritePolicy.Overwrite && IsPartOf(path, archive, comparer))
                throw new TurbozipException(ErrorCode.DestinationExists, $"'{entry.Name}' would overwrite the archive itself.");

            // Duplicates are settled here: left to the parallel writes, the winner would be random.
            if (positions.TryAdd(path, plan.Files.Count))
            {
                plan.Files.Add((entry, path));
                continue;
            }

            switch (request.Overwrite)
            {
                case OverwritePolicy.Fail:
                    throw new TurbozipException(ErrorCode.DestinationExists, $"Two entries extract to '{path}'.");
                case OverwritePolicy.Overwrite:
                    plan.Files[positions[path]] = (entry, path);
                    break;
                default:
                    warn($"Skipping duplicate entry: '{entry.Name}'.");
                    break;
            }
        }

        return plan;
    }

    /// <summary>The archive or, when it is split (x.001), any of its volumes: only some are open at a time.</summary>
    private static bool IsPartOf(string path, string archive, StringComparer comparer)
    {
        if (comparer.Equals(path, archive))
            return true;
        if (!archive.EndsWith(".001", StringComparison.Ordinal))
            return false;

        var prefix = archive.Length - 3; // up to the dot
        return path.Length >= archive.Length
            && comparer.Equals(path[..prefix], archive[..prefix])
            && path.AsSpan(prefix).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    private static void EnsureSupported(ArchiveEntry entry)
    {
        if (!entry.HasSupportedEncryption)
        {
            throw new TurbozipException(
                ErrorCode.UnsupportedFeature, $"'{entry.Name}' uses an encryption that is not supported.");
        }

        if (!entry.HasSupportedMethod)
        {
            throw new TurbozipException(
                ErrorCode.UnsupportedFeature, $"'{entry.Name}' uses compression method {(int)entry.Method}, which is not supported"
                    + (entry.Method == EntryMethod.Deflate64 ? " with encryption." : "."));
        }
    }

    private sealed record ExtractionPlan(List<(ArchiveEntry Entry, string Path)> Folders, List<(ArchiveEntry Entry, string Path)> Files);

    private sealed record DecodedBlock(PooledBuffer Data, uint Crc32) : IDisposable
    {
        public void Dispose() => Data.Dispose();
    }

    private sealed class NullOutput : IOutputFile
    {
        public Stream Stream => Stream.Null;

        public void Commit(DateTimeOffset? modified, int? unixMode) { }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
