namespace Zipflare.Gui.Tests;

public class FormatTests
{
    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1023L, "1023 B")]
    [InlineData(49152L, "48 KiB")]
    [InlineData(812L << 20, "812 MiB")]
    [InlineData(200L << 30, "200.0 GiB")]
    public void Size_Formats(long bytes, string expected) => Assert.Equal(expected, Format.Size(bytes));

    [Theory]
    [InlineData(48, "48 s")]
    [InlineData(288, "4 min 48 s")]
    [InlineData(7500, "2 h 05 min")]
    public void Duration_Formats(int seconds, string expected) =>
        Assert.Equal(expected, Format.Duration(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Duration_UnderASecond_IsNotZero() => Assert.Equal("1 s", Format.Duration(TimeSpan.FromMilliseconds(500)));
}
