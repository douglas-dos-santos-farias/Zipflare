using Turbozip.Application.UseCases;
using Turbozip.Domain;
using Turbozip.Infrastructure.Deflate;
using Turbozip.Infrastructure.FileSystem;
using Turbozip.Infrastructure.Zip;

namespace Turbozip.IntegrationTests;

public sealed class AesInteropTests : IDisposable
{
    private const string Password = "test-password";

    private readonly TempDir _temp = new();
    private readonly byte[] _big = new byte[3_000_000];
    private readonly LocalFileSystem _files = new();
    private readonly DeflateBlockCodec _codec = new();

    public AesInteropTests() => new Random(9).NextBytes(_big.AsSpan(0, _big.Length / 2));

    public void Dispose() => _temp.Dispose();

    private string At(params string[] names) => Path.Combine([_temp.Path, .. names]);

    private string Tree()
    {
        var tree = Directory.CreateDirectory(At("tree")).FullName;
        Directory.CreateDirectory(Path.Combine(tree, "folder"));
        File.WriteAllBytes(Path.Combine(tree, "big.bin"), _big);
        File.WriteAllText(Path.Combine(tree, "small.txt"), "olá");
        File.WriteAllBytes(Path.Combine(tree, "empty.txt"), []);
        return tree;
    }

    private void AssertTree(string tree)
    {
        Assert.Equal(_big, File.ReadAllBytes(Path.Combine(tree, "big.bin")));
        Assert.Equal("olá", File.ReadAllText(Path.Combine(tree, "small.txt")));
        Assert.Empty(File.ReadAllBytes(Path.Combine(tree, "empty.txt")));
        Assert.True(Directory.Exists(Path.Combine(tree, "folder")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(CompressionSettings.MinVolumeSize)]
    public async Task OurAes_PassesSevenZip(long? volumeSize)
    {
        await new CompressArchive(_files, _codec, new ZipArchiveWriterFactory(_files)).ExecuteAsync(
            new CompressRequest([Tree()], At("x.zip"), new CompressionSettings(VolumeSize: volumeSize), Password),
            null, null, default);
        var archive = At(volumeSize is null ? "x.zip" : "x.zip.001");

        var (exitCode, output) = SevenZip.Run("x", "-p" + Password, "-o" + At("out"), archive);

        Assert.True(exitCode == 0, output);
        AssertTree(At("out", "tree"));
        Assert.NotEqual(0, SevenZip.Run("t", "-pwrong", archive).ExitCode);
    }

    [Theory]
    [InlineData("-mem=AES256")]
    [InlineData("-mem=AES256", "-mm=Copy")]
    [InlineData("-mem=AES256", "-v64k")]
    [InlineData("-mem=AES128")]
    [InlineData("-mem=AES192")]
    public async Task SevenZipAes_Extracts(params string[] options)
    {
        var (exitCode, output) = SevenZip.Run(["a", "-tzip", .. options, "-p" + Password, At("x.zip"), Tree()]);
        Assert.True(exitCode == 0, output);
        var archive = File.Exists(At("x.zip.001")) ? At("x.zip.001") : At("x.zip");

        await new ExtractArchive(_files, _codec, new ZipArchiveReaderFactory())
            .ExecuteAsync(new ExtractRequest(archive, At("out", ""), Password), null, null, default);

        AssertTree(At("out", "tree"));
    }
}
