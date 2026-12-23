namespace Turbozip.IntegrationTests;

/// <summary>Writes several GiB: runs only when TURBOZIP_LARGE_TESTS is set, which the Linux CI job does.</summary>
internal sealed class LargeFactAttribute : FactAttribute
{
    public LargeFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TURBOZIP_LARGE_TESTS")))
            Skip = "Set TURBOZIP_LARGE_TESTS=1 to run.";
    }
}

public sealed class LargeFileTests : IDisposable
{
    private readonly TempDir _temp = new();

    private string At(params string[] names) => Path.Combine([_temp.Path, .. names]);

    [LargeFact]
    [Trait("Category", "Large")]
    public void Over4GiB_RoundTrips_And_SevenZipAccepts()
    {
        const long Length = 4_402_341_478; // 4.1 GiB
        var marker = "turbozip"u8.ToArray();
        long[] marks = [0, 1L << 32, Length - marker.Length];
        using (var file = File.Create(At("huge.bin")))
        {
            // Sparse on Linux: the markers show that the parts beyond 4 GiB land where they belong.
            file.SetLength(Length);
            foreach (var mark in marks)
            {
                file.Position = mark;
                file.Write(marker);
            }
        }

        var compress = Cli.Run(null, "compress", At("huge.bin"), "-o", At("x.zip"), "--json");
        Assert.True(compress.ExitCode == 0, compress.Output + compress.Error);

        var (exitCode, output) = SevenZip.Run("t", At("x.zip"));
        Assert.True(exitCode == 0, output);

        var extract = Cli.Run(null, "extract", At("x.zip"), "-d", At("out"), "--json");
        Assert.True(extract.ExitCode == 0, extract.Output + extract.Error);

        AssertSame(At("huge.bin"), At("out", "huge.bin"));
    }

    private static void AssertSame(string expected, string actual)
    {
        using var left = File.OpenRead(expected);
        using var right = File.OpenRead(actual);
        Assert.Equal(left.Length, right.Length);
        var a = new byte[1 << 20];
        var b = new byte[1 << 20];
        int read;
        while ((read = left.ReadAtLeast(a, a.Length, throwOnEndOfStream: false)) > 0)
        {
            right.ReadExactly(b, 0, read);
            Assert.True(a.AsSpan(0, read).SequenceEqual(b.AsSpan(0, read)), $"Differs near offset {left.Position - read}.");
        }
    }

    public void Dispose() => _temp.Dispose();
}
