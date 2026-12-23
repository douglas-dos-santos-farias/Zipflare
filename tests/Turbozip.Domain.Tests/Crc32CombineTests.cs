using System.IO.Hashing;

namespace Turbozip.Domain.Tests;

public class Crc32CombineTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(65536)]
    [InlineData(200_000)]
    public void Combine_MatchesCrcOfWholeBuffer(int cut)
    {
        var data = new byte[200_000];
        new Random(42).NextBytes(data);

        var first = Crc32.HashToUInt32(data.AsSpan(0, cut));
        var second = Crc32.HashToUInt32(data.AsSpan(cut));

        Assert.Equal(Crc32.HashToUInt32(data), Crc32Combine.Combine(first, second, data.Length - cut));
    }
}
