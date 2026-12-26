using System.Diagnostics;
using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Turbozip.Gui.Controls;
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
    public void ARequest_RunsOnceTheWindowIsOpen()
    {
        var window = new MainWindow(new(StartAction.Open, [_dir.File("a.txt", [1])]));
        Assert.IsType<StartPage>(window.ViewModel.Page);

        window.Show();

        Find<CompressView>(window);
        window.Close();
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

        var buttons = window.GetVisualDescendants().OfType<ListBox>().Single()
            .GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();

        Assert.Equal(2, buttons.Count); // expand and remove
        Assert.All(buttons, button =>
        {
            var icon = button.GetVisualDescendants().OfType<Icon>().Single();
            var room = icon.GetVisualParent()!.Bounds.Size;
            Assert.True(icon.Bounds.Width >= 14 && icon.Bounds.Width <= room.Width, $"{icon.Bounds} in {room}");
        });
        window.Close();
    }

    // Nothing may be cut off at the smallest size the window allows.
    [AvaloniaFact]
    public async Task Buttons_FitTheSmallestWindow()
    {
        var window = Show();
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        AssertButtonsFit(window);

        await window.ViewModel.OpenPathsAsync([_dir.File("a.bin", [1])]);
        AssertButtonsFit(window);

        window.ViewModel.BackCommand.Execute(null);
        await window.ViewModel.OpenPathsAsync([Zip(3)]);
        AssertButtonsFit(window);
        window.Close();
    }

    private static void AssertButtonsFit(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        var area = new Rect(window.ClientSize);
        var buttons = window.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.FindAncestorOfType<ScrollViewer>() is null).ToList();
        Assert.NotEmpty(buttons);
        Assert.All(buttons, b =>
        {
            var at = new Rect(b.TranslatePoint(default, window)!.Value, b.Bounds.Size);
            Assert.True(area.Contains(at), $"'{b.Content}' at {at}, window {area}");
            Assert.True(b.Bounds.Width + 0.5 >= b.DesiredSize.Width - b.Margin.Left - b.Margin.Right, $"'{b.Content}' is clipped");
        });
    }

    // The end of the path, where the name is, was out of sight.
    [AvaloniaFact]
    public async Task LongPaths_AreShownWhole()
    {
        var window = Show();
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        var path = @"C:\Users\someone\Documents\Projects\Customer\Deliveries\2026\December\Final version\customer-delivery.zip";

        await window.ViewModel.OpenPathsAsync([_dir.File("a.bin", [1])]);
        Assert.IsType<CompressViewModel>(window.ViewModel.Page).Output = path;
        AssertShownWhole(window, "Output");
        AssertButtonsFit(window);

        window.ViewModel.BackCommand.Execute(null);
        await window.ViewModel.OpenPathsAsync([Zip(3)]);
        Assert.IsType<ArchiveViewModel>(window.ViewModel.Page).Destination = path;
        AssertShownWhole(window, "Destination");
        AssertButtonsFit(window);
        window.Close();
    }

    private static void AssertShownWhole(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var scroll = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == name)
            .GetVisualDescendants().OfType<ScrollViewer>().Single();
        Assert.True(
            scroll.Extent.Width <= scroll.Viewport.Width + 0.5 && scroll.Extent.Height <= scroll.Viewport.Height + 0.5,
            $"{name}: {scroll.Extent} in {scroll.Viewport}");
    }

    [AvaloniaFact]
    public void StartBlocks_LightOnlyAroundThePointer_AndRestWithoutIt()
    {
        var window = Show();
        var grid = Find<BlockGrid>(window);
        var left = new Point(60, 60);
        var right = new Point(grid.Bounds.Width - 20, 60);
        // It opens in its resting state, without filling up first.
        Assert.Equal((0, 1), (grid.LevelAt(left), grid.LevelAt(right)));

        window.MouseMove(grid.TranslatePoint(left, window)!.Value);
        Until(() => grid.LevelAt(left) > 0.8 && grid.LevelAt(right) == 0);

        // Below the blocks, still in the window.
        window.MouseMove(grid.TranslatePoint(new Point(60, grid.Bounds.Height + 40), window)!.Value);
        Until(() => grid.LevelAt(left) == 0 && grid.LevelAt(right) == 1);
        window.Close();
    }

    [AvaloniaFact]
    public void EmptyPassword_KeepsThePromptOpen_AndSaysSo()
    {
        var prompt = new PromptWindow("a.zip is password protected", "Extract", password: true);
        prompt.Show();
        Dispatcher.UIThread.RunJobs();

        prompt.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(prompt.IsVisible);
        var error = prompt.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "Error");
        Assert.Equal((true, "Enter the password."), (error.IsVisible, error.Text));
        Assert.True(prompt.GetVisualDescendants().OfType<TextBox>().Single().IsFocused);

        prompt.KeyTextInput("secret");
        prompt.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(prompt.IsVisible);
    }

    private static void Until(Func<bool> done)
    {
        for (var clock = Stopwatch.StartNew(); !done(); Thread.Sleep(5))
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "Still not there after 10 s");
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
