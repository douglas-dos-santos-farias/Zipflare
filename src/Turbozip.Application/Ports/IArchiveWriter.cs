using Turbozip.Domain;

namespace Turbozip.Application.Ports;

public record EntrySource(string Name, long Size, DateTimeOffset Modified, int? UnixMode, bool IsDirectory);

/// <summary>Entries are written one at a time: begin, blocks in order, end. Not thread safe.</summary>
public interface IArchiveWriter : IAsyncDisposable
{
    ValueTask BeginEntryAsync(EntrySource e, CancellationToken ct);

    /// <param name="crc32">CRC32 of this block's uncompressed data.</param>
    ValueTask WriteBlockAsync(ReadOnlyMemory<byte> compressed, int uncompressedLength, uint crc32, CancellationToken ct);

    ValueTask EndEntryAsync(CancellationToken ct);

    /// <summary>Finishes the archive and commits it. Disposing without this leaves nothing behind.</summary>
    ValueTask CompleteAsync(CancellationToken ct);
}

/// <summary>A file that only appears under its final name on <see cref="Commit"/>.</summary>
public interface IOutputFile : IAsyncDisposable
{
    Stream Stream { get; }

    void Commit(DateTimeOffset? modified, int? unixMode);
}

public interface IArchiveWriterFactory
{
    /// <summary>Null when the policy is <c>Skip</c> and the destination exists.</summary>
    IArchiveWriter? Create(string path, CompressionSettings settings, string? password, OverwritePolicy policy);
}
