namespace Zipflare.Client.Tests;

public sealed class CommandLineTests
{
    private static string F(string path) => Path.GetFullPath(path);

    [Fact]
    public void Compress_Defaults_PassOnlyWhatWasAsked() =>
        Assert.Equal(
            ["compress", F("a"), "-o", F("x.zip"), "--json", "--password-stdin"],
            CommandLine.Compress(["a"], "x.zip", new()));

    [Fact]
    public void Compress_AllOptions_AndNoPasswordOnTheCommandLine()
    {
        var args = CommandLine.Compress(["a"], "x.zip", new()
        {
            Level = 1,
            Threads = 2,
            BlockSize = 65536,
            VolumeSize = 1 << 20,
            Password = "s3cr3t",
            ExistingFiles = ExistingFiles.Overwrite,
        });

        Assert.Equal(
            ["compress", F("a"), "-o", F("x.zip"), "--level", "1", "--threads", "2", "--block-size", "65536",
             "--volume-size", "1048576", "--encrypt", "--overwrite", "--json", "--password-stdin"],
            args);
        Assert.DoesNotContain(args, a => a.Contains("s3cr3t", StringComparison.Ordinal));
    }

    [Fact]
    public void Extract_Test_List()
    {
        Assert.Equal(
            ["extract", F("x.zip"), "-d", F("d"), "--threads", "3", "--include", "./-x", "a/b", "--skip-existing",
             "--json", "--password-stdin"],
            CommandLine.Extract("x.zip", "d", new() { Threads = 3, Include = ["-x", "a/b"], ExistingFiles = ExistingFiles.Skip }));
        Assert.Equal(["test", F("x.zip"), "--json", "--password-stdin"], CommandLine.Test("x.zip", null));
        Assert.Equal(["list", F("x.zip"), "--json"], CommandLine.List("x.zip"));
    }

    [Fact]
    public void EmptySelection_IsRefused_NotEverything() =>
        Assert.Throws<ArgumentException>(() => CommandLine.Extract("x.zip", "d", new() { Include = [] }));

    [Fact]
    public void NoInputs_IsRefused() =>
        Assert.Throws<ArgumentException>(() => CommandLine.Compress([], "x.zip", new()));

    [Theory]
    [InlineData("")]
    [InlineData("a\nb")]
    [InlineData("a\r")]
    public void PasswordThatStdinCannotCarry_IsRefused(string password)
    {
        Assert.Throws<ArgumentException>(() => CommandLine.Compress(["a"], "x.zip", new() { Password = password }));
        Assert.Throws<ArgumentException>(() => CommandLine.Extract("x.zip", "d", new() { Password = password }));
        Assert.Throws<ArgumentException>(() => CommandLine.Test("x.zip", password));
    }

    [Fact]
    public void Join_QuotesAsWindowsParsesIt() =>
        Assert.Equal(
            "a \"b c\" \"d\\\"e\" \"f g\\\\\" \"\"",
            CommandLine.Join(["a", "b c", "d\"e", @"f g\", ""], windows: true));

    [Fact]
    public void Join_LimitsTheLengthOnWindowsOnly()
    {
        var huge = new[] { new string('a', 40_000) };

        var error = Assert.Throws<ArgumentException>(() => CommandLine.Join(huge, windows: true));
        Assert.Contains("folder", error.Message);
        Assert.Equal(huge[0], CommandLine.Join(huge, windows: false));
    }
}
