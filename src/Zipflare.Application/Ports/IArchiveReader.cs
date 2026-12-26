using Zipflare.Domain;

namespace Zipflare.Application.Ports;

/// <summary>One compressed block. The consumer disposes <paramref name="Data"/>, after applying <paramref name="Decrypt"/>.</summary>
public record EncodedBlock(PooledBuffer Data, int UncompressedLength, Action<Memory<byte>>? Decrypt);

/// <summary>Different entries may be read concurrently.</summary>
public interface IArchiveReader : IAsyncDisposable
{
    IReadOnlyList<ArchiveEntry> Entries { get; }

    /// <summary>Null when the entry has no usable block index; it is then read through <see cref="OpenEntry"/>.</summary>
    ValueTask<BlockIndex?> ReadIndexAsync(ArchiveEntry e, CancellationToken ct);

    IAsyncEnumerable<EncodedBlock> ReadBlocksAsync(ArchiveEntry e, BlockIndex index, CancellationToken ct);

    /// <summary>
    /// The uncompressed content. Reading to the end throws <c>CorruptArchive</c> unless the sizes match the
    /// declared ones; the CRC is for the caller to check.
    /// </summary>
    Stream OpenEntry(ArchiveEntry e);
}

public interface IArchiveReaderFactory
{
    IArchiveReader Open(string path, string? password);
}
