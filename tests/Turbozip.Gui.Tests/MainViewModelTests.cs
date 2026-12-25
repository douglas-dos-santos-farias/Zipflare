using Turbozip.Application.Ports;
using Turbozip.Application.UseCases;
using Turbozip.Domain;
using Turbozip.Gui.ViewModels;

namespace Turbozip.Gui.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly Engine _engine = Engine.Create();
    private readonly MainViewModel _main;

    public MainViewModelTests() => _main = new MainViewModel(_engine, _dialogs);

    public void Dispose() => _dir.Dispose();

    private Task CompressAsync(string input, string output, long? volumeSize = null) => _engine.Compress.ExecuteAsync(
        new CompressRequest([input], output, new CompressionSettings(VolumeSize: volumeSize)),
        null, null, TestContext.Current.CancellationToken);

    private async Task<OperationViewModel> RunCompressionAsync()
    {
        await Assert.IsType<CompressViewModel>(_main.Page).CompressCommand.ExecuteAsync(null);
        var operation = Assert.IsType<OperationViewModel>(_main.Page);
        await operation.Completion;
        return operation;
    }

    [Theory]
    [InlineData("a.zip", "a.zip")]
    [InlineData("A.ZIP", "A.ZIP")]
    [InlineData("a.zip.001", "a.zip.001")]
    [InlineData("a.zip.002", "a.zip.001")]
    [InlineData("a.txt", null)]
    [InlineData("a.001", null)]
    public void ArchiveOf_Cases(string path, string? expected) => Assert.Equal(expected, MainViewModel.ArchiveOf(path));

    [Fact]
    public void ArchiveOf_Folder_IsNotAnArchive()
    {
        Directory.CreateDirectory(_dir.At("x.zip"));

        Assert.Null(MainViewModel.ArchiveOf(_dir.At("x.zip")));
    }

    [Fact]
    public async Task Drop_LaterVolume_OpensTheSet()
    {
        await CompressAsync(_dir.File("big.bin", TempDir.Random(200 * 1024)), _dir.At("big.zip"), 64 * 1024);

        await _main.OpenPathsAsync([_dir.At("big.zip.002")]);

        var archive = Assert.IsType<ArchiveViewModel>(_main.Page);
        Assert.Equal("big.bin", Assert.Single(archive.Entries).Name);
        Assert.Equal("big.zip - TurboZip", _main.Title);
    }

    [Fact]
    public async Task Drop_OnCompressPage_AddsZipAsInput()
    {
        await _main.OpenPathsAsync([_dir.File("a.txt", [1])]);

        await _main.OpenPathsAsync([_dir.File("b.zip", [1])]);

        Assert.Equal(2, Assert.IsType<CompressViewModel>(_main.Page).Inputs.Count);
    }

    [Fact]
    public async Task Drop_TwoZips_StartsCompression()
    {
        await _main.OpenPathsAsync([_dir.File("a.zip", [1]), _dir.File("b.zip", [1])]);

        Assert.Equal(2, Assert.IsType<CompressViewModel>(_main.Page).Inputs.Count);
    }

    [Fact]
    public async Task Drop_CorruptZip_StaysAndShowsError()
    {
        await _main.OpenPathsAsync([_dir.File("bad.zip", [1, 2, 3])]);

        Assert.IsType<StartPage>(_main.Page);
        Assert.False(string.IsNullOrEmpty(_main.ErrorMessage));
    }

    [Fact]
    public async Task Close_AfterFailure_ReturnsToCompress_WithInputs()
    {
        var input = _dir.File("a.txt", [1]);
        await _main.OpenPathsAsync([input]);
        var compress = _main.Page;
        File.Delete(input);

        var operation = await RunCompressionAsync();
        Assert.Equal(OperationState.Failed, operation.State);
        operation.CloseCommand.Execute(null);

        Assert.Same(compress, _main.Page);
        Assert.Single(Assert.IsType<CompressViewModel>(_main.Page).Inputs);
    }

    [Fact]
    public async Task Close_AfterSuccess_ReturnsToStart()
    {
        await _main.OpenPathsAsync([_dir.File("a.txt", [1])]);

        var operation = await RunCompressionAsync();
        operation.CloseCommand.Execute(null);

        Assert.IsType<StartPage>(_main.Page);
    }

    [Fact]
    public async Task CancelAndWait_LeavesNoTemporaries()
    {
        await _main.OpenPathsAsync([_dir.File("a.bin", TempDir.Random(64 << 20))]);
        var compress = Assert.IsType<CompressViewModel>(_main.Page);
        compress.Level = 9;
        await compress.CompressCommand.ExecuteAsync(null);
        var operation = Assert.IsType<OperationViewModel>(_main.Page);
        Assert.True(_main.IsBusy);
        await _main.OpenPathsAsync([_dir.File("b.txt", [1])]);
        Assert.Same(operation, _main.Page);

        await _main.CancelAndWaitAsync();

        Assert.False(_main.IsBusy);
        Assert.Contains(operation.State, new[] { OperationState.Cancelled, OperationState.Succeeded });
        Assert.Empty(Directory.GetFiles(_dir.Path, "*.tmp"));
    }

    [Fact]
    public async Task StartCommands_OpenTheRightPage()
    {
        await _main.AddFilesCommand.ExecuteAsync(null);
        Assert.IsType<StartPage>(_main.Page); // nothing picked

        _dialogs.Files = [_dir.File("a.txt", [1])];
        await _main.AddFilesCommand.ExecuteAsync(null);
        Assert.IsType<CompressViewModel>(_main.Page);

        _main.BackCommand.Execute(null);
        await CompressAsync(_dir.At("a.txt"), _dir.At("a.zip"));
        _dialogs.Picked = _dir.At("a.zip");
        await _main.OpenArchiveCommand.ExecuteAsync(null);
        Assert.IsType<ArchiveViewModel>(_main.Page);
    }

    private async Task<ArchiveViewModel> OpenEncryptedAsync()
    {
        await _engine.Compress.ExecuteAsync(
            new CompressRequest([_dir.File("a.txt", [1])], _dir.At("s.zip"), new CompressionSettings(), "secret"),
            null, null, TestContext.Current.CancellationToken);
        await _main.OpenPathsAsync([_dir.At("s.zip")]);
        return Assert.IsType<ArchiveViewModel>(_main.Page);
    }

    [Fact]
    public async Task PendingExtraction_DisablesTheOtherButton()
    {
        var archive = await OpenEncryptedAsync();
        archive.Selected.Add(archive.Entries[0]);
        _dialogs.Prompt = new();

        var extraction = archive.ExtractAllCommand.ExecuteAsync(null);

        Assert.False(archive.ExtractSelectedCommand.CanExecute(null));
        Assert.False(archive.ExtractAllCommand.CanExecute(null));
        _dialogs.Prompt.SetResult(null);
        await extraction;
        Assert.True(archive.ExtractSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task Back_WhileThePasswordIsChecked_ExtractsNothing()
    {
        var archive = await OpenEncryptedAsync();
        _dialogs.Prompt = new();
        var extraction = archive.ExtractAllCommand.ExecuteAsync(null);

        _main.BackCommand.Execute(null);
        _dialogs.Prompt.SetResult("secret");
        await extraction;

        Assert.IsType<StartPage>(_main.Page);
        Assert.False(Directory.Exists(_dir.At("s")));
    }

    /// <summary>Archives take as long to open as the test wants.</summary>
    private sealed class SlowReaders(IArchiveReaderFactory readers) : IArchiveReaderFactory
    {
        public ManualResetEventSlim Gate { get; } = new();

        public IArchiveReader Open(string path, string? password)
        {
            Gate.Wait();
            return readers.Open(path, password);
        }
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); !done(); await Task.Delay(5, TestContext.Current.CancellationToken))
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "Still not there after 10 s");
    }

    [Fact]
    public async Task SlowOpen_SaysSo_UntilThePageIsThere()
    {
        await CompressAsync(_dir.File("a.txt", [1]), _dir.At("a.zip"));
        var readers = new SlowReaders(_engine.Readers);
        var main = new MainViewModel(_engine with { List = new ListArchive(readers) }, _dialogs);

        var open = main.OpenPathsAsync([_dir.At("a.zip")]);
        await UntilAsync(() => main.Opening is not null);
        Assert.Equal("Opening a.zip", main.Opening);
        readers.Gate.Set();
        await open;

        Assert.Null(main.Opening);
        Assert.IsType<ArchiveViewModel>(main.Page);
    }

    [Fact]
    public async Task SlowOpen_ThatFails_LeavesOnlyTheError()
    {
        var readers = new SlowReaders(_engine.Readers);
        var main = new MainViewModel(_engine with { List = new ListArchive(readers) }, _dialogs);

        var open = main.OpenPathsAsync([_dir.File("bad.zip", [1, 2, 3])]);
        await UntilAsync(() => main.Opening is not null);
        readers.Gate.Set();
        await open;

        Assert.Null(main.Opening);
        Assert.False(string.IsNullOrEmpty(main.ErrorMessage));
    }

    [Fact]
    public async Task SlowOpen_LeftBehind_SaysNothingMore()
    {
        var readers = new SlowReaders(_engine.Readers);
        var main = new MainViewModel(_engine with { List = new ListArchive(readers) }, _dialogs);
        _dialogs.Files = [_dir.File("a.txt", [1])];

        var open = main.OpenPathsAsync([_dir.File("bad.zip", [1, 2, 3])]);
        await UntilAsync(() => main.Opening is not null);
        await main.AddFilesCommand.ExecuteAsync(null);
        Assert.Null(main.Opening);
        readers.Gate.Set();
        await open;

        Assert.IsType<CompressViewModel>(main.Page);
        Assert.Null(main.ErrorMessage);
    }

    [Fact]
    public async Task SlowOpen_DoesNotReplaceAPageChosenMeanwhile()
    {
        using (var zip = System.IO.Compression.ZipFile.Open(_dir.At("slow.zip"), System.IO.Compression.ZipArchiveMode.Create))
        {
            for (var i = 0; i < 20_000; i++)
                zip.CreateEntry($"{i}.txt");
        }

        _dialogs.Files = [_dir.File("a.txt", [1])];
        var open = _main.OpenPathsAsync([_dir.At("slow.zip")]);
        await _main.AddFilesCommand.ExecuteAsync(null);
        await open;

        Assert.IsType<CompressViewModel>(_main.Page);
    }
}
