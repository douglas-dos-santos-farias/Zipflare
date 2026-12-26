using System;
using System.Collections.Generic;

namespace Zipflare.Client;

public sealed class ZipflareProgress
{
    internal ZipflareProgress(long processedBytes, long totalBytes, string currentEntry, long bytesPerSecond) =>
        (ProcessedBytes, TotalBytes, CurrentEntry, BytesPerSecond) = (processedBytes, totalBytes, currentEntry, bytesPerSecond);

    public long ProcessedBytes { get; }

    public long TotalBytes { get; }

    public string CurrentEntry { get; }

    public long BytesPerSecond { get; }
}

public sealed class ZipflareResult
{
    internal ZipflareResult(IReadOnlyList<string> warnings, TimeSpan elapsed) => (Warnings, Elapsed) = (warnings, elapsed);

    /// <summary>What was skipped and why; the operation succeeded all the same.</summary>
    public IReadOnlyList<string> Warnings { get; }

    public TimeSpan Elapsed { get; }
}

public sealed class ZipflareEntry
{
    internal ZipflareEntry(string name, long size, long compressedSize, DateTimeOffset modified, bool isEncrypted) =>
        (Name, Size, CompressedSize, Modified, IsEncrypted) = (name, size, compressedSize, modified, isEncrypted);

    public string Name { get; }

    public long Size { get; }

    public long CompressedSize { get; }

    public DateTimeOffset Modified { get; }

    public bool IsEncrypted { get; }

    public bool IsDirectory => Name.EndsWith("/", StringComparison.Ordinal);
}
