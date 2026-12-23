namespace Turbozip.Application.Ports;

/// <summary>Raw deflate, one independent block at a time. The caller disposes the returned buffer.</summary>
public interface IBlockCodec
{
    /// <summary>Non-final blocks end byte-aligned, so blocks concatenate into a single deflate stream.</summary>
    PooledBuffer Compress(ReadOnlyMemory<byte> input, bool isLast, int level);

    /// <summary>Throws <c>CorruptArchive</c> unless the data inflates to exactly <paramref name="uncompressedLength"/> bytes.</summary>
    PooledBuffer Decompress(ReadOnlyMemory<byte> input, int uncompressedLength);
}
