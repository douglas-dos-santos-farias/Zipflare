using Avalonia;
using Avalonia.Headless;
using Zipflare.Gui.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace Zipflare.Gui.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
