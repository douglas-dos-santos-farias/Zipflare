using Avalonia;
using Avalonia.Headless;
using Turbozip.Gui.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace Turbozip.Gui.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
