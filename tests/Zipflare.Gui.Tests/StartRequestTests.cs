using Zipflare.Application.UseCases;
using Zipflare.Domain;
using Zipflare.Gui.ViewModels;

namespace Zipflare.Gui.Tests;

public sealed class StartRequestTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly Engine _engine = Engine.Create();
    private readonly MainViewModel _main;

    public StartRequestTests() => _main = new MainViewModel(_engine, _dialogs);

    public void Dispose() => _dir.Dispose();

    /// <summary>A list as the context menu leaves it.</summary>
    private static string MenuList(params string[] paths)
    {
        var list = Path.Combine(Path.GetTempPath(), $"zipflare-{Guid.NewGuid():N}.list");
        File.WriteAllText(list, string.Join('\n', paths) + "\n");
        return list;
    }

    private Task CompressAsync(string input, string output, long? volumeSize = null, string? password = null) =>
        _engine.Compress.ExecuteAsync(
            new CompressRequest([input], output, new CompressionSettings(VolumeSize: volumeSize), password),
            null, null, TestContext.Current.CancellationToken);

    private async Task<OperationViewModel> FinishedAsync()
    {
        var operation = Assert.IsType<OperationViewModel>(_main.Page);
        await operation.Completion;
        return operation;
    }

    [Fact]
    public void Parse_Nothing_IsTheStartPage()
    {
        var request = StartRequest.Parse([]);

        Assert.Equal((StartAction.None, null), (request.Action, request.Error));
    }

    [Fact]
    public void Parse_Paths_AreMadeAbsolute()
    {
        var request = StartRequest.Parse(["a.txt", _dir.At("b.zip")]);

        Assert.Equal(StartAction.Open, request.Action);
        Assert.Equal([Path.GetFullPath("a.txt"), _dir.At("b.zip")], request.Paths);
    }

    [Theory]
    [InlineData("--extract", StartAction.Extract)]
    [InlineData("--extract-here", StartAction.ExtractHere)]
    [InlineData("--extract-to", StartAction.ExtractTo)]
    public void Parse_Extractions(string option, StartAction expected)
    {
        var request = StartRequest.Parse([option, _dir.At("b.zip")]);

        Assert.Equal((expected, _dir.At("b.zip")), (request.Action, Assert.Single(request.Paths)));
    }

    [Fact]
    public void Parse_Lists_AreRead_AndTheMenusOwnIsDeleted()
    {
        string[] paths = [_dir.At("com espaço.txt"), _dir.At("ação.txt")];
        var (add, compress) = (MenuList(paths), MenuList(paths));

        var added = StartRequest.Parse(["--add", add]);
        var compressed = StartRequest.Parse(["--compress", compress, _dir.At("x.zip")]);

        Assert.Equal(StartAction.Add, added.Action);
        Assert.Equal(paths, added.Paths);
        Assert.Equal((StartAction.Compress, _dir.At("x.zip")), (compressed.Action, compressed.Output));
        Assert.Equal(paths, compressed.Paths);
        Assert.False(File.Exists(add) || File.Exists(compress));
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("zipflare-notes.list")] // the right name, but not in the temporary folder itself
    public void Parse_AListOfTheUser_IsNotDeleted(string name)
    {
        var list = _dir.File(name, "a.txt"u8.ToArray());

        StartRequest.Parse(["--add", list]);

        Assert.True(File.Exists(list));
    }

    [Theory]
    [InlineData("--unknown", "x")]
    [InlineData("--add")]
    [InlineData("--add", "missing.list")]
    [InlineData("--compress", "missing.list")]
    [InlineData("--extract")]
    [InlineData("--extract-here", "a.zip", "b.zip")]
    [InlineData("--extract-here", "")]
    public void Parse_Mistakes_AreExplained(params string[] args)
    {
        var request = StartRequest.Parse(args);

        Assert.Equal(StartAction.None, request.Action);
        Assert.False(string.IsNullOrEmpty(request.Error));
    }

    [Fact]
    public async Task Mistake_IsShownOnTheStartPage()
    {
        await _main.StartAsync(new(StartAction.None, [], Error: "What?"));

        Assert.IsType<StartPage>(_main.Page);
        Assert.Equal("What?", _main.ErrorMessage);
    }

    [Fact]
    public async Task Add_AZip_IsCompressed_NotOpened()
    {
        await CompressAsync(_dir.File("a.txt", [1]), _dir.At("a.zip"));

        await _main.StartAsync(new(StartAction.Add, [_dir.At("a.zip")]));

        Assert.Single(Assert.IsType<CompressViewModel>(_main.Page).Inputs);
    }

    [Fact]
    public async Task Compress_RunsAtOnce()
    {
        await _main.StartAsync(new(
            StartAction.Compress, [_dir.File("a.txt", [1]), _dir.File("b.txt", [2])], _dir.At("menu.zip")));

        Assert.Equal(OperationState.Succeeded, (await FinishedAsync()).State);
        Assert.Equal(["a.txt", "b.txt"], _engine.List.Execute(_dir.At("menu.zip")).Select(e => e.Name));
    }

    [Fact]
    public async Task Compress_OverAFile_AsksFirst()
    {
        var output = _dir.File("a.zip", [7]);

        await _main.StartAsync(new(StartAction.Compress, [_dir.File("a.txt", [1])], output));

        Assert.Single(_dialogs.Questions);
        Assert.IsType<CompressViewModel>(_main.Page);
        Assert.Equal([7], File.ReadAllBytes(output));
    }

    [Theory]
    [InlineData(StartAction.ExtractHere, "big.zip.001", "big.bin")]
    [InlineData(StartAction.ExtractHere, "big.zip.002", "big.bin")]
    [InlineData(StartAction.ExtractTo, "big.zip.002", "big/big.bin")]
    public async Task Extract_AtOnce(StartAction action, string archive, string expected)
    {
        var content = TempDir.Random(200 * 1024);
        await CompressAsync(_dir.File("big.bin", content), _dir.At("big.zip"), 64 * 1024);
        File.Delete(_dir.At("big.bin"));

        await _main.StartAsync(new(action, [_dir.At(archive)]));

        Assert.Equal(OperationState.Succeeded, (await FinishedAsync()).State);
        Assert.Equal(content, File.ReadAllBytes(_dir.At(expected)));
    }

    [Fact]
    public async Task ExtractHere_OverAFile_LeavesItAlone_AndReturnsToTheArchive()
    {
        var file = _dir.File("a.txt", [1]);
        await CompressAsync(file, _dir.At("a.zip"));
        File.WriteAllBytes(file, [7]);

        await _main.StartAsync(new(StartAction.ExtractHere, [_dir.At("a.zip")]));
        var operation = await FinishedAsync();
        operation.CloseCommand.Execute(null);

        Assert.Equal(OperationState.Failed, operation.State);
        Assert.Equal([7], File.ReadAllBytes(file));
        Assert.Equal(_dir.Path, Assert.IsType<ArchiveViewModel>(_main.Page).Destination);
    }

    [Fact]
    public async Task Extract_AsksForTheFolder()
    {
        await CompressAsync(_dir.File("a.txt", [1]), _dir.At("a.zip"));

        await _main.StartAsync(new(StartAction.Extract, [_dir.At("a.zip")]));
        Assert.IsType<ArchiveViewModel>(_main.Page); // no folder picked
        Assert.False(Directory.Exists(_dir.At("a")));

        _dialogs.Picked = _dir.At("chosen");
        await _main.StartAsync(new(StartAction.Extract, [_dir.At("a.zip")]));
        await FinishedAsync();
        Assert.True(File.Exists(_dir.At("chosen/a.txt")));
    }

    [Fact]
    public async Task ExtractTo_AsksForThePassword()
    {
        await CompressAsync(_dir.File("a.txt", [1]), _dir.At("s.zip"), password: "secret");
        _dialogs.Passwords.Enqueue("secret");

        await _main.StartAsync(new(StartAction.ExtractTo, [_dir.At("s.zip")]));

        Assert.Equal(OperationState.Succeeded, (await FinishedAsync()).State);
        Assert.True(File.Exists(_dir.At("s/a.txt")));
    }

    [Fact]
    public async Task MissingPaths_AreNamed_AndTheOthersGoOn()
    {
        await _main.StartAsync(new(StartAction.Open, [_dir.At("gone.txt"), _dir.File("a.txt", [1])]));

        Assert.Single(Assert.IsType<CompressViewModel>(_main.Page).Inputs);
        Assert.Contains("gone.txt", _main.ErrorMessage);
    }

    [Fact]
    public async Task MissingArchive_StaysOnTheStartPage()
    {
        await _main.StartAsync(new(StartAction.ExtractHere, [_dir.At("gone.zip")]));

        Assert.IsType<StartPage>(_main.Page);
        Assert.Contains("gone.zip", _main.ErrorMessage);
    }
}
