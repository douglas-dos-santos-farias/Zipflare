using Avalonia;
using Avalonia.Headless;
using Zipflare.Gui.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace Zipflare.Gui.Tests;

public static class TestApp
{
    // Drawn for real only to take the README pictures: the other tests need no pixels.
    public static AppBuilder BuildAvaloniaApp() => Environment.GetEnvironmentVariable("ZIPFLARE_SCREENSHOTS") is null
        ? AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions())
        : AppBuilder.Configure<App>().UseSkia().WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
