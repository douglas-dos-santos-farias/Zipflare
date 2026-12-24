using System;
using System.Collections.Generic;

namespace Turbozip.Client;

public sealed class TurbozipProgress
{
    internal TurbozipProgress(long processedBytes, long totalBytes, string currentEntry, long bytesPerSecond) =>
        (ProcessedBytes, TotalBytes, CurrentEntry, BytesPerSecond) = (processedBytes, totalBytes, currentEntry, bytesPerSecond);

    public long ProcessedBytes { get; }

    public long TotalBytes { get; }

    public string CurrentEntry { get; }

    public long BytesPerSecond { get; }
}

public sealed class TurbozipResult
{
    internal TurbozipResult(IReadOnlyList<string> warnings, TimeSpan elapsed) => (Warnings, Elapsed) = (warnings, elapsed);

    /// <summary>What was skipped and why; the operation succeeded all the same.</summary>
    public IReadOnlyList<string> Warnings { get; }

    public TimeSpan Elapsed { get; }
}

public sealed class TurbozipEntry
{
    internal TurbozipEntry(string name, long size, long compressedSize, DateTimeOffset modified, bool isEncrypted) =>
        (Name, Size, CompressedSize, Modified, IsEncrypted) = (name, size, compressedSize, modified, isEncrypted);

    public string Name { get; }

    public long Size { get; }

    public long CompressedSize { get; }

    public DateTimeOffset Modified { get; }

    public bool IsEncrypted { get; }

    public bool IsDirectory => Name.EndsWith("/", StringComparison.Ordinal);
}
