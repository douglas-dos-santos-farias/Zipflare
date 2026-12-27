using Zipflare.Application.UseCases;
using Zipflare.Domain;
using Zipflare.Gui.ViewModels;

namespace Zipflare.Gui.Tests;

public sealed class ArchiveViewModelTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly Engine _engine = Engine.Create();
    private OperationViewModel? _shown;

    public void Dispose() => _dir.Dispose();

    /// <summary>data.zip holding in/a.txt and in/logs/b.txt.</summary>
    private async Task<ArchiveViewModel> OpenAsync(string? password = null)
    {
        _dir.File("in/a.txt", "aaa"u8.ToArray());
        _dir.File("in/logs/b.txt", "bb"u8.ToArray());
        await _engine.Compress.ExecuteAsync(
            new CompressRequest([_dir.At("in")], _dir.At("data.zip"), new CompressionSettings(), password),
            null, null, TestContext.Current.CancellationToken);
        return await ArchiveViewModel.OpenAsync(_dir.At("data.zip"), _engine, _dialogs, operation => _shown = operation);
    }

    private async Task<OperationViewModel> RunShownAsync()
    {
        var operation = Assert.IsType<OperationViewModel>(_shown);
        await operation.RunAsync();
        return operation;
    }

    private static EntryRow Row(ArchiveViewModel viewModel, string name) => viewModel.Entries.Single(e => e.Name == name);

    [Fact]
    public async Task Open_ListsEntries_AndSummary()
    {
        var viewModel = await OpenAsync();

        Assert.Equal(["in/", "in/a.txt", "in/logs/", "in/logs/b.txt"], viewModel.Entries.Select(e => e.Name));
        Assert.Equal("data.zip", viewModel.Name);
        Assert.Equal("4 entries, 5 B", viewModel.Summary);
        Assert.Equal(_dir.At("data"), viewModel.Destination);
        Assert.Equal(("3 B", ""), (Row(viewModel, "in/a.txt").Size, Row(viewModel, "in/").Size));
    }

    [Fact]
    public async Task ExtractAll_RestoresFiles()
    {
        var viewModel = await OpenAsync();

        await viewModel.ExtractAllCommand.ExecuteAsync(null);
        var operation = await RunShownAsync();

        Assert.Equal(OperationState.Succeeded, operation.State);
        Assert.Equal("aaa"u8.ToArray(), File.ReadAllBytes(_dir.At("data/in/a.txt")));
        Assert.Equal("bb"u8.ToArray(), File.ReadAllBytes(_dir.At("data/in/logs/b.txt")));
    }

    [Fact]
    public async Task ExtractSelected_Folder_ExtractsOnlyItsContent()
    {
        var viewModel = await OpenAsync();
        Assert.False(viewModel.ExtractSelectedCommand.CanExecute(null));

        viewModel.Selected.Add(Row(viewModel, "in/logs/"));
        Assert.True(viewModel.ExtractSelectedCommand.CanExecute(null));
        Assert.Equal("Extract 1 selected", viewModel.SelectedLabel);
        await viewModel.ExtractSelectedCommand.ExecuteAsync(null);
        await RunShownAsync();

        Assert.True(File.Exists(_dir.At("data/in/logs/b.txt")));
        Assert.False(File.Exists(_dir.At("data/in/a.txt")));
    }

    [Theory]
    [InlineData(0, OperationState.Failed)]
    [InlineData(2, OperationState.Succeeded)]
    public async Task ExistingFile_IsKept(int overwriteIndex, OperationState expected)
    {
        var viewModel = await OpenAsync();
        _dir.File("data/in/a.txt", "old"u8.ToArray());
        viewModel.OverwriteIndex = overwriteIndex;

        await viewModel.ExtractAllCommand.ExecuteAsync(null);
        var operation = await RunShownAsync();

        Assert.Equal(expected, operation.State);
        Assert.Equal("old"u8.ToArray(), File.ReadAllBytes(_dir.At("data/in/a.txt")));
    }

    [Fact]
    public async Task Encrypted_AsksAgainAfterWrongPassword()
    {
        var viewModel = await OpenAsync("right");
        _dialogs.Passwords.Enqueue("bad");
        _dialogs.Passwords.Enqueue("right");
        Assert.EndsWith(", password protected", viewModel.Summary);

        await viewModel.ExtractAllCommand.ExecuteAsync(null);
        var operation = await RunShownAsync();

        Assert.Equal([false, true], _dialogs.Wrong);
        Assert.Equal(OperationState.Succeeded, operation.State);
    }

    [Fact]
    public async Task Encrypted_CancelledPrompt_ExtractsNothing()
    {
        var viewModel = await OpenAsync("right");
        viewModel.Selected.Add(Row(viewModel, "in/logs/"));

        await viewModel.ExtractSelectedCommand.ExecuteAsync(null);

        Assert.Single(_dialogs.Wrong);
        Assert.Null(_shown);
        Assert.False(Directory.Exists(_dir.At("data")));
    }

    [Fact]
    public async Task UnencryptedSelection_DoesNotAsk()
    {
        var viewModel = await OpenAsync();

        await viewModel.ExtractAllCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Wrong);
        Assert.NotNull(_shown);
    }
}
