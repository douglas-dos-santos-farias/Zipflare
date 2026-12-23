namespace Turbozip.Domain.Tests;

public class EntryPathTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "turbozip-out");

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../../x")]
    [InlineData("..\\x")]
    [InlineData("/etc/x")]
    [InlineData("\\x")]
    [InlineData("C:\\x")]
    [InlineData("c:x")]
    [InlineData("\\\\srv\\x")]
    [InlineData("//srv/x")]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("a/..")]
    [InlineData("a\0b")]
    [InlineData("../turbozip-out-evil/x")]
    public void Resolve_Throws_UnsafePath(string name)
    {
        var error = Assert.Throws<TurbozipException>(() => EntryPath.Resolve(Root, name));

        Assert.Equal(ErrorCode.UnsafePath, error.Code);
    }

    [Theory]
    [InlineData("a/b.txt")]
    [InlineData("a\\b.txt")]
    public void Resolve_Accepts(string name) =>
        Assert.Equal(Path.GetFullPath(Path.Combine(Root, "a", "b.txt")), EntryPath.Resolve(Root, name));

    [Fact]
    public void Resolve_Accepts_DriveRootAsDestination()
    {
        var root = Path.GetPathRoot(Root)!;

        Assert.Equal(Path.Combine(root, "x"), EntryPath.Resolve(root, "x"));
    }
}
