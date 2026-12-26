using Avalonia;

namespace Zipflare.Gui;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // The Windows installer looks for it (AppMutex) and does not replace the files of an open window.
        using var open = OperatingSystem.IsWindows() ? new Mutex(false, "Zipflare.Gui") : null;
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args);
    }
}
