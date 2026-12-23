using Turbozip.Application.UseCases;
using Turbozip.Infrastructure.Deflate;
using Turbozip.Infrastructure.FileSystem;
using Turbozip.Infrastructure.Zip;

namespace Turbozip.IntegrationTests;

public class ExtractInteropTests
{
    [Theory]
    [InlineData()]
    [InlineData("-mm=Copy")]
    [InlineData("-mcp=850")] // OEM names plus the Unicode Path extra field, as on a Portuguese Windows
    public async Task ZipFrom7Zip_Extracts(params string[] options)
    {
        // OEM code pages are what Windows uses; 7-Zip elsewhere does not write them.
        if (!OperatingSystem.IsWindows() && options is ["-mcp=850"])
            return;

        using var temp = new TempDir();
        var source = Directory.CreateDirectory(Path.Combine(temp.Path, "tree"));
        var content = new byte[2_000_000];
        new Random(3).NextBytes(content.AsSpan(0, content.Length / 2));
        File.WriteAllBytes(Path.Combine(source.CreateSubdirectory("sub").FullName, "big.bin"), content);
        File.WriteAllText(Path.Combine(source.FullName, "ação €.txt"), "olá");
        File.WriteAllText(Path.Combine(source.FullName, "relação.txt"), "x");
        source.CreateSubdirectory("empty");
        var zip = Path.Combine(temp.Path, "a.zip");
        var (exitCode, output) = SevenZip.Run(["a", "-tzip", .. options, zip, source.FullName]);
        Assert.True(exitCode == 0, output);

        var destination = Path.Combine(temp.Path, "out", "");
        await new ExtractArchive(new LocalFileSystem(), new DeflateBlockCodec(), new ZipArchiveReaderFactory())
            .ExecuteAsync(new ExtractRequest(zip, destination), null, null, CancellationToken.None);

        var tree = Path.Combine(destination, "tree");
        Assert.Equal(content, File.ReadAllBytes(Path.Combine(tree, "sub", "big.bin")));
        Assert.Equal("olá", File.ReadAllText(Path.Combine(tree, "ação €.txt")));
        Assert.Equal("x", File.ReadAllText(Path.Combine(tree, "relação.txt")));
        Assert.True(Directory.Exists(Path.Combine(tree, "empty")));
    }
}
