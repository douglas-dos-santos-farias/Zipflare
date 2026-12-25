using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Turbozip.Gui.ViewModels;
using Turbozip.Gui.Views;

namespace Turbozip.Gui.Tests;

public sealed class ViewTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static MainWindow Show()
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Find<T>(Window window) where T : Control
    {
        Dispatcher.UIThread.RunJobs();
        return Assert.Single(window.GetVisualDescendants().OfType<T>());
    }

    private string Zip(int files)
    {
        var path = _dir.At("many.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        for (var i = 0; i < files; i++)
            zip.CreateEntry($"file-{i:00000}.txt", CompressionLevel.NoCompression);
        return path;
    }

    [AvaloniaFact]
    public async Task EachPage_GetsItsView()
    {
        var window = Show();
        Find<StartView>(window);

        await window.ViewModel.OpenPathsAsync([_dir.File("a.bin", TempDir.Random(64 << 20))]);
        Find<CompressView>(window);

        await Assert.IsType<CompressViewModel>(window.ViewModel.Page).CompressCommand.ExecuteAsync(null);
        Find<OperationView>(window);
        await window.ViewModel.CancelAndWaitAsync();

        window.ViewModel.BackCommand.Execute(null);
        await window.ViewModel.OpenPathsAsync([Zip(3)]);
        Find<ArchiveView>(window);
        Assert.Equal("many.zip - TurboZip", window.Title);
    }

    [AvaloniaFact]
    public async Task ArchiveList_IsVirtualized()
    {
        var window = Show();

        await window.ViewModel.OpenPathsAsync([Zip(70_000)]);
        Dispatcher.UIThread.RunJobs();

        Assert.InRange(window.GetVisualDescendants().OfType<ListBoxItem>().Count(), 1, 99);
    }

    [AvaloniaFact]
    public async Task Selecting_Rows_EnablesExtractSelected()
    {
        var window = Show();
        await window.ViewModel.OpenPathsAsync([Zip(3)]);
        var archive = Assert.IsType<ArchiveViewModel>(window.ViewModel.Page);
        var list = Find<ListBox>(window);

        list.Selection.Select(0);
        list.Selection.Select(2);

        Assert.Equal(["file-00000.txt", "file-00002.txt"], archive.Selected.Select(e => e.Name));
        Assert.True(archive.ExtractSelectedCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Closing_WhileBusy_CancelsFirst_ThenCloses()
    {
        var window = Show();
        var closed = new TaskCompletionSource();
        window.Closed += (_, _) => closed.SetResult();
        await window.ViewModel.OpenPathsAsync([_dir.File("a.bin", TempDir.Random(64 << 20))]);
        await Assert.IsType<CompressViewModel>(window.ViewModel.Page).CompressCommand.ExecuteAsync(null);
        var operation = Assert.IsType<OperationViewModel>(window.ViewModel.Page);

        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.True(operation.Completion.IsCompleted);
        Assert.Empty(Directory.GetFiles(_dir.Path, "*.tmp"));
    }

    [AvaloniaFact]
    public void UnexpectedError_OutsideAnOperation_IsShown_NotFatal()
    {
        var window = Show();

        Dispatcher.UIThread.Post(() => throw new InvalidOperationException("boom"));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("boom", window.ViewModel.ErrorMessage);
        window.Close();
    }

    [AvaloniaFact]
    public async Task InputListButtons_ShowTheirWholeSymbol()
    {
        var window = Show();
        Directory.CreateDirectory(_dir.At("folder"));
        await window.ViewModel.OpenPathsAsync([_dir.At("folder")]);
        Dispatcher.UIThread.RunJobs();

        var symbols = window.GetVisualDescendants().OfType<ListBox>().Single()
            .GetVisualDescendants().OfType<Button>()
            .SelectMany(b => b.GetVisualDescendants().OfType<TextBlock>())
            .Where(t => t.IsEffectivelyVisible)
            .ToList();

        Assert.Equal(2, symbols.Count); // expand and remove
        Assert.All(symbols, t => Assert.True(
            t.Bounds.Width >= t.TextLayout.Width, $"'{t.Text}' has {t.Bounds.Width} of {t.TextLayout.Width}"));
        window.Close();
    }
}
