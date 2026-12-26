namespace Zipflare.Domain.Tests;

public class CompressionSettingsTests
{
    [Fact]
    public void Settings_Defaults()
    {
        var settings = new CompressionSettings();

        Assert.Equal(6, settings.Level);
        Assert.Equal(1 << 20, settings.BlockSize);
        Assert.Null(settings.VolumeSize);
        Assert.Equal(Environment.ProcessorCount, settings.DegreeOfParallelism);
        Assert.Equal(3, new CompressionSettings(Threads: 3).DegreeOfParallelism);
    }

    [Theory]
    [InlineData(0, 1, 64 * 1024, 64 * 1024L)]
    [InlineData(9, 1024, 16 * 1024 * 1024, long.MaxValue)]
    public void Settings_AcceptLimits(int level, int threads, int blockSize, long volumeSize) =>
        _ = new CompressionSettings(level, threads, blockSize, volumeSize);

    [Theory]
    [InlineData(10, null, 1 << 20, null)]
    [InlineData(-1, null, 1 << 20, null)]
    [InlineData(6, null, 1024, null)]
    [InlineData(6, null, 16 * 1024 * 1024 + 1, null)]
    [InlineData(6, 0, 1 << 20, null)]
    [InlineData(6, 1025, 1 << 20, null)]
    [InlineData(6, null, 1 << 20, 1000L)]
    public void Settings_Reject(int level, int? threads, int blockSize, long? volumeSize)
    {
        var error = Assert.Throws<ZipflareException>(() => new CompressionSettings(level, threads, blockSize, volumeSize));

        Assert.Equal(ErrorCode.Usage, error.Code);
    }
}
