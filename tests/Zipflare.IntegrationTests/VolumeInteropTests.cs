using Zipflare.Application.UseCases;
using Zipflare.Domain;
using Zipflare.Infrastructure.Deflate;
using Zipflare.Infrastructure.FileSystem;
using Zipflare.Infrastructure.Zip;

namespace Zipflare.IntegrationTests;

public sealed class VolumeInteropTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly byte[] _big = new byte[500_000];
    private readonly LocalFileSystem _files = new();
    private readonly DeflateBlockCodec _codec = new();

    public VolumeInteropTests() => new Random(5).NextBytes(_big);

    private string At(params string[] names) => Path.Combine([_temp.Path, .. names]);

    private string Tree()
    {
        var tree = Directory.CreateDirectory(At("tree")).FullName;
        File.WriteAllBytes(Path.Combine(tree, "big.bin"), _big);
        for (var i = 0; i < 20; i++)
            File.WriteAllText(Path.Combine(tree, $"small{i}.txt"), $"file {i}");
        return tree;
    }

    private Task Compress(string tree, OverwritePolicy policy = OverwritePolicy.Fail, Action<string>? warn = null, CancellationToken ct = default) =>
        new CompressArchive(_files, _codec, new ZipArchiveWriterFactory(_files)).ExecuteAsync(
            new CompressRequest([tree], At("x.zip"), new CompressionSettings(VolumeSize: CompressionSettings.MinVolumeSize), Overwrite: policy),
            null, warn, ct);

    private Task Extract(string archive, string destination, OverwritePolicy policy = OverwritePolicy.Fail) =>
        new ExtractArchive(_files, _codec, new ZipArchiveReaderFactory())
            .ExecuteAsync(new ExtractRequest(archive, destination, Overwrite: policy), null, null, default);

    private void AssertTree(string tree)
    {
        Assert.Equal(_big, File.ReadAllBytes(Path.Combine(tree, "big.bin")));
        for (var i = 0; i < 20; i++)
            Assert.Equal($"file {i}", File.ReadAllText(Path.Combine(tree, $"small{i}.txt")));
    }

    [Fact]
    public async Task OurVolumes_PassSevenZip_AndExtract()
    {
        await Compress(Tree());

        Assert.False(File.Exists(At("x.zip")));
        Assert.True(Directory.GetFiles(_temp.Path, "x.zip.*").Length >= 8);
        var (exitCode, output) = SevenZip.Run("t", At("x.zip.001"));
        Assert.True(exitCode == 0, output);

        await Extract(At("x.zip.001"), At("out", ""));
        AssertTree(At("out", "tree"));
        await new TestArchive(_files, _codec, new ZipArchiveReaderFactory())
            .ExecuteAsync(At("x.zip.001"), null, null, null, default);
    }

    [Fact]
    public async Task SevenZipVolumes_Extract()
    {
        var (exitCode, output) = SevenZip.Run("a", "-tzip", "-v64k", At("x.zip"), Tree());
        Assert.True(exitCode == 0, output);
        Assert.True(File.Exists(At("x.zip.002")));

        await Extract(At("x.zip.001"), At("out", ""));

        AssertTree(At("out", "tree"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-1)] // the last one
    public async Task MissingPart_IsCorruptArchive_NamingIt_WithNoOutput(int part)
    {
        await Compress(Tree());
        if (part < 0)
            part = Directory.GetFiles(_temp.Path, "x.zip.*").Length;
        File.Delete(At($"x.zip.{part:D3}"));

        var error = await Assert.ThrowsAsync<ZipflareException>(() => Extract(At("x.zip.001"), At("out", "")));

        Assert.Equal(ErrorCode.CorruptArchive, error.Code);
        Assert.Contains($"x.zip.{part:D3}", error.Message);
        Assert.False(Directory.Exists(At("out")));
    }

    [Fact]
    public async Task ExistingSet_UnderSkip_IsKeptAndReported()
    {
        File.WriteAllText(At("x.zip.003"), "old");
        var warnings = new List<string>();

        await Compress(Tree(), OverwritePolicy.Skip, warnings.Add);

        Assert.Equal("old", File.ReadAllText(At("x.zip.003")));
        Assert.Single(Directory.GetFiles(_temp.Path));
        Assert.Contains(warnings, w => w.Contains("Skipping"));
    }

    [Theory]
    [InlineData(false)] // the folder that holds it
    [InlineData(true)] // named explicitly
    public async Task SplitOutput_ArchivesTheUsersBareZip(bool explicitInput)
    {
        var tree = Tree();
        File.WriteAllText(Path.Combine(tree, "x.zip"), "mine");
        File.WriteAllText(Path.Combine(tree, "x.zip.001"), "a volume");
        var output = Path.Combine(tree, "x.zip");
        var warnings = new List<string>();

        // Overwrite: the previous x.zip.001 is the set being replaced.
        await new CompressArchive(_files, _codec, new ZipArchiveWriterFactory(_files)).ExecuteAsync(
            new CompressRequest(
                [explicitInput ? output : tree], output,
                new CompressionSettings(VolumeSize: CompressionSettings.MinVolumeSize), Overwrite: OverwritePolicy.Overwrite),
            null, warnings.Add, default);

        await Extract(output + ".001", At("out", ""));
        Assert.Equal("mine", File.ReadAllText(explicitInput ? At("out", "x.zip") : At("out", "tree", "x.zip")));
        Assert.Equal("mine", File.ReadAllText(output));
        Assert.False(File.Exists(At("out", "tree", "x.zip.001")));
        Assert.Equal(explicitInput ? 0 : 1, warnings.Count);
    }

    [Fact]
    public async Task Cancelled_LeavesNothing()
    {
        var tree = Tree();
        using var cancel = new CancellationTokenSource();
        var compress = new CompressArchive(_files, _codec, new ZipArchiveWriterFactory(_files)).ExecuteAsync(
            new CompressRequest([tree], At("x.zip"), new CompressionSettings(VolumeSize: CompressionSettings.MinVolumeSize)),
            new CancelAt(cancel, 300_000), null, cancel.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => compress);

        Assert.Empty(Directory.GetFiles(_temp.Path));
    }

    [Fact]
    public async Task Overwrite_CannotReplaceAPartOfTheArchiveBeingRead()
    {
        // An entry named like the second volume, extracted next to the set.
        File.WriteAllText(At("x.zip.002"), "payload");
        var (exitCode, output) = SevenZip.Run("a", "-tzip", At("inner.zip"), At("x.zip.002"));
        Assert.True(exitCode == 0, output);
        File.Move(At("inner.zip"), At("x.zip.001"));
        File.Delete(At("x.zip.002"));

        var error = await Assert.ThrowsAsync<ZipflareException>(
            () => Extract(At("x.zip.001"), At(""), OverwritePolicy.Overwrite));

        Assert.Equal(ErrorCode.DestinationExists, error.Code);
        Assert.False(File.Exists(At("x.zip.002")));
    }

    public void Dispose() => _temp.Dispose();

    private sealed class CancelAt(CancellationTokenSource source, long bytes) : IProgress<ProgressInfo>
    {
        public void Report(ProgressInfo value)
        {
            if (value.ProcessedBytes >= bytes)
                source.Cancel();
        }
    }
}
