using Avalonia.Headless.XUnit;
using Turbozip.Gui.Views;

namespace Turbozip.Gui.Tests;

public class WindowTests
{
    [AvaloniaFact]
    public void MainWindow_Opens()
    {
        var window = new MainWindow();
        window.Show();

        Assert.Equal("TurboZip", window.Title);
        Assert.Equal((880d, 600d), (window.Width, window.Height));
    }
}
