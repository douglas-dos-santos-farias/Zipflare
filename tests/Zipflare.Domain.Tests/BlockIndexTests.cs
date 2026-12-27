using System.Buffers.Binary;
using System.IO.Hashing;

namespace Zipflare.Domain.Tests;

public class BlockIndexTests
{
    private const int BlockSize = 1 << 16;
    private const long Uncompressed = 2L * BlockSize + 1;
    private const long Deflated = 100 + 200 + 5;

    private static byte[] Valid() => new BlockIndex(BlockSize, [100, 200, 5]).Serialize();

    // Rewrites one field and fixes the checksum, so only that field is wrong.
    private static byte[] Patched(int offset, int value)
    {
        var data = Valid();
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), value);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(data.Length - 4), Crc32.HashToUInt32(data.AsSpan(0, data.Length - 4)));
        return data;
    }

    [Fact]
    public void BlockIndex_RoundTrips()
    {
        var parsed = BlockIndex.TryParse(Valid(), Deflated, Uncompressed);

        Assert.NotNull(parsed);
        Assert.Equal(BlockSize, parsed.BlockSize);
        Assert.Equal([100, 200, 5], parsed.CompressedSizes);
    }

    [Fact]
    public void Serialize_UsesDocumentedLayout()
    {
        var data = Valid();

        Assert.Equal("TZIX"u8.ToArray(), data[..4]);
        Assert.Equal(1, data[4]);
        Assert.Equal(BlockSize, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(5)));
        Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(9)));
        Assert.Equal(13 + 3 * 4 + 4, data.Length);
    }

    [Fact]
    public void TryParse_ReturnsNull_ForWrongMagic() =>
        Assert.Null(BlockIndex.TryParse(Patched(0, 0x12345678), Deflated, Uncompressed));

    [Fact]
    public void TryParse_ReturnsNull_ForAlteredByte()
    {
        var data = Valid();
        data[14] ^= 1;

        Assert.Null(BlockIndex.TryParse(data, Deflated, Uncompressed));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(16)]
    [InlineData(28)]
    public void TryParse_ReturnsNull_WhenTruncated(int length) =>
        Assert.Null(BlockIndex.TryParse(Valid().AsSpan(0, length), Deflated, Uncompressed));

    [Fact]
    public void TryParse_ReturnsNull_WhenSizesDoNotAddUp() =>
        Assert.Null(BlockIndex.TryParse(Valid(), Deflated + 1, Uncompressed));

    [Theory]
    [InlineData(2L * BlockSize)]
    [InlineData(3L * BlockSize + 1)]
    public void TryParse_ReturnsNull_WhenCountDoesNotMatch(long uncompressed) =>
        Assert.Null(BlockIndex.TryParse(Valid(), Deflated, uncompressed));

    // Hostile values with a correct checksum must not reach the decoder's allocations.
    [Theory]
    [InlineData(5, 0)]
    [InlineData(5, int.MaxValue)]
    [InlineData(9, int.MaxValue)]
    [InlineData(9, -1)]
    [InlineData(13, -1)]
    public void TryParse_ReturnsNull_ForOutOfRangeField(int offset, int value) =>
        Assert.Null(BlockIndex.TryParse(Patched(offset, value), Deflated, Uncompressed));

    [Fact]
    public void TryParse_ReturnsNull_WhenBlockIsFarLargerThanBlockSize() =>
        Assert.Null(BlockIndex.TryParse(new BlockIndex(BlockSize, [3 * BlockSize]).Serialize(), 3 * BlockSize, BlockSize));
}
