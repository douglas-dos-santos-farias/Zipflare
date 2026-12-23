using Turbozip.Domain;
using Turbozip.Infrastructure.Deflate;

namespace Turbozip.Infrastructure.Tests;

public class DeflateBlockCodecTests
{
    private readonly DeflateBlockCodec _codec = new();

    private static byte[] Data(int length, bool random)
    {
        var data = new byte[length];
        if (random)
            new Random(1).NextBytes(data);
        else
            for (var i = 0; i < length; i++)
                data[i] = (byte)(i % 7);
        return data;
    }

    public static TheoryData<int, bool, bool, int> Blocks()
    {
        var cases = new TheoryData<int, bool, bool, int>();
        foreach (var length in new[] { 0, 1, 1 << 20 })
        foreach (var random in new[] { false, true })
        foreach (var isLast in new[] { false, true })
        foreach (var level in new[] { 0, 1, 6, 9 })
            cases.Add(length, random, isLast, level);
        return cases;
    }

    [Theory]
    [MemberData(nameof(Blocks))]
    public void Codec_RoundTrips_Blocks(int length, bool random, bool isLast, int level)
    {
        var original = Data(length, random);

        using var compressed = _codec.Compress(original, isLast, level);
        using var restored = _codec.Decompress(compressed.Memory, length);

        Assert.Equal(original, restored.Memory.ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void Blocks_Concatenate_IntoOneDeflateStream(int lastLength)
    {
        var first = Data(100_000, random: false);
        var last = Data(lastLength, random: true);
        using var a = _codec.Compress(first, isLast: false, 6);
        using var b = _codec.Compress(last, isLast: true, 6);

        byte[] joined = [.. a.Memory.Span, .. b.Memory.Span];
        using var restored = _codec.Decompress(joined, first.Length + last.Length);

        Assert.Equal([.. first, .. last], restored.Memory.ToArray());
        Assert.Equal([0x00, 0x00, 0xFF, 0xFF], a.Memory[^4..].ToArray());
        Assert.NotEqual(0, b.Length); // the stream needs its final block even when there is no data left
    }

    [Theory]
    [InlineData(999)]
    [InlineData(1001)]
    [InlineData(0)]
    public void Decompress_Throws_CorruptArchive_OnWrongLength(int declared)
    {
        using var compressed = _codec.Compress(Data(1000, random: false), isLast: true, 6);

        var error = Assert.Throws<TurbozipException>(() => _codec.Decompress(compressed.Memory, declared));
        Assert.Equal(ErrorCode.CorruptArchive, error.Code);
    }

    [Fact]
    public void Decompress_Throws_CorruptArchive_OnGarbage()
    {
        byte[] garbage = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

        var error = Assert.Throws<TurbozipException>(() => _codec.Decompress(garbage, 100));
        Assert.Equal(ErrorCode.CorruptArchive, error.Code);
    }
}
