using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Turbozip.Gui.Services;
using Turbozip.Gui.ViewModels;
using Turbozip.Gui.Views;

namespace Turbozip.Gui.Tests;

public sealed class DefaultAppTests
{
    private sealed class FakeDefaultApp(bool available, Func<Task<string>> make) : IDefaultApp
    {
        public bool IsAvailable => available;

        public Task<string> MakeDefaultAsync() => make();
    }

    private static MainViewModel Create(Func<Task<string>> make) =>
        new(Engine.Create(), new FakeDialogs(), new FakeDefaultApp(true, make));

    [Fact]
    public async Task MakeDefault_SaysWhatHappened_UntilAnotherPage()
    {
        var main = Create(() => Task.FromResult("Done."));

        await main.MakeDefaultCommand.ExecuteAsync(null);
        Assert.Equal("Done.", main.Notice);

        main.BackCommand.Execute(null);
        Assert.Null(main.Notice);
    }

    [Fact]
    public async Task MakeDefault_Failure_IsAnError()
    {
        var works = false;
        var main = Create(() => works ? Task.FromResult("Done.") : throw new IOException("No xdg-mime."));

        await main.MakeDefaultCommand.ExecuteAsync(null);
        Assert.Equal((null, "No xdg-mime."), (main.Notice, main.ErrorMessage));

        works = true;
        await main.MakeDefaultCommand.ExecuteAsync(null);
        Assert.Equal(("Done.", null), (main.Notice, main.ErrorMessage));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Button_IsThereOnlyWhenInstalled_AndFits(bool installed)
    {
        var window = new MainWindow(StartRequest.Nothing, new FakeDefaultApp(installed, () => Task.FromResult("")));
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MakeDefault");

        Assert.Equal(installed, button.IsEffectivelyVisible);
        if (installed)
        {
            var area = new Rect(window.ClientSize);
            Assert.True(area.Contains(new Rect(button.TranslatePoint(default, window)!.Value, button.Bounds.Size)));
        }

        window.Close();
    }
}
