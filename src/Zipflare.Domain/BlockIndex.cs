using System.Buffers.Binary;
using System.IO.Hashing;

namespace Zipflare.Domain;

/// <summary>
/// Compressed size of each block of an entry. Little-endian layout:
/// "TZIX", u8 version, i32 block size, i32 count, u32[count] sizes, u32 CRC32 of everything before it.
/// </summary>
public record BlockIndex(int BlockSize, int[] CompressedSizes)
{
    private const byte Version = 1;
    private const int HeaderLength = 13;
    private const int ChecksumLength = 4;

    private static ReadOnlySpan<byte> Magic => "TZIX"u8;

    public byte[] Serialize()
    {
        var data = new byte[HeaderLength + CompressedSizes.Length * sizeof(uint) + ChecksumLength];
        var span = data.AsSpan();

        Magic.CopyTo(span);
        span[4] = Version;
        BinaryPrimitives.WriteInt32LittleEndian(span[5..], BlockSize);
        BinaryPrimitives.WriteInt32LittleEndian(span[9..], CompressedSizes.Length);
        for (var i = 0; i < CompressedSizes.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(span[(HeaderLength + i * sizeof(uint))..], (uint)CompressedSizes[i]);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(span[^ChecksumLength..], Crc32.HashToUInt32(span[..^ChecksumLength]));
        return data;
    }

    /// <summary>Returns null when the data is invalid or does not match the entry; the caller then reads serially.</summary>
    public static BlockIndex? TryParse(ReadOnlySpan<byte> data, long deflateSize, long uncompressedSize)
    {
        if (data.Length < HeaderLength + ChecksumLength
            || !data.StartsWith(Magic)
            || data[4] != Version
            || BinaryPrimitives.ReadUInt32LittleEndian(data[^ChecksumLength..]) != Crc32.HashToUInt32(data[..^ChecksumLength]))
        {
            return null;
        }

        var blockSize = BinaryPrimitives.ReadInt32LittleEndian(data[5..]);
        var count = BinaryPrimitives.ReadInt32LittleEndian(data[9..]);

        // The block size bounds the decoder's buffers, so it is checked against the same limits as when writing.
        if (blockSize is < CompressionSettings.MinBlockSize or > CompressionSettings.MaxBlockSize
            || uncompressedSize < 0
            || count != uncompressedSize / blockSize + (uncompressedSize % blockSize == 0 ? 0 : 1)
            || data.Length != HeaderLength + (long)count * sizeof(uint) + ChecksumLength)
        {
            return null;
        }

        var sizes = new int[count];
        long total = 0;
        for (var i = 0; i < count; i++)
        {
            // Deflate barely expands incompressible data, so twice the block size is already impossible.
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data[(HeaderLength + i * sizeof(uint))..]);
            if (size == 0 || size > 2L * blockSize)
            {
                return null;
            }

            sizes[i] = (int)size;
            total += size;
        }

        return total == deflateSize ? new BlockIndex(blockSize, sizes) : null;
    }
}
