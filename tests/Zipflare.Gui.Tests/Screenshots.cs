using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Zipflare.Application.UseCases;
using Zipflare.Gui.ViewModels;
using Zipflare.Gui.Views;

namespace Zipflare.Gui.Tests;

/// <summary>Writes the pictures of the README. Run alone, with ZIPFLARE_SCREENSHOTS set to the folder for them.</summary>
public class Screenshots
{
    private static readonly string? Out = Environment.GetEnvironmentVariable("ZIPFLARE_SCREENSHOTS");

    [AvaloniaFact]
    public async Task ForTheReadme()
    {
        Assert.SkipWhen(Out is null, "Only when ZIPFLARE_SCREENSHOTS is set.");

        // The paths are on screen: not under anyone's profile.
        var root = OperatingSystem.IsWindows() ? @"C:\Users\Public\zipflare-demo" : "/tmp/zipflare-demo";
        Assert.False(Directory.Exists(root), $"{root} already exists.");
        var project = Path.Combine(root, "Backup");
        Directory.CreateDirectory(Path.Combine(project, "photos"));
        try
        {
            Sized(Path.Combine(project, "customers.db"), 1536);
            Sized(Path.Combine(project, "events.log"), 212);
            Sized(Path.Combine(project, "report.pdf"), 4);
            var zip = Zip(Path.Combine(root, "site-backup.zip"));

            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                var window = new MainWindow { RequestedThemeVariant = theme };
                window.Show();
                Save(window, "start", theme);

                await window.ViewModel.OpenPathsAsync([project]);
                Save(window, "compress", theme);

                window.ViewModel.BackCommand.Execute(null);
                await window.ViewModel.OpenPathsAsync([zip]);
                Save(window, "archive", theme);

                var time = new Clock();
                var operation = new OperationViewModel(
                    "Compressing Backup.zip",
                    "Compressed Backup.zip",
                    (progress, _, ct) =>
                    {
                        progress.Report(new ProgressInfo(19L << 30, 30L << 30, "Backup/customers.db"));
                        return Task.Delay(Timeout.Infinite, ct);
                    },
                    time);
                var running = operation.RunAsync();
                Thread.Sleep(200); // the operation reports from another thread
                time.Seconds = 52;
                operation.Refresh();
                window.Content = new OperationView { DataContext = operation };
                Save(window, "progress", theme);
                operation.Cancel();
                await running;
                window.Close();
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void Save(Window window, string name, ThemeVariant theme)
    {
        // Long enough for the page transition and the blocks to settle.
        for (var i = 0; i < 150; i++)
        {
            Thread.Sleep(16);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }

        Directory.CreateDirectory(Out!);
        using var frame = window.CaptureRenderedFrame()!;
        using var file = File.Create(Path.Combine(Out!, $"{name}-{theme.ToString()!.ToLowerInvariant()}.png"));
        frame.Save(file, new PngBitmapEncoderOptions());
    }

    private static void Sized(string path, int mebibytes)
    {
        using var file = File.Create(path);
        file.SetLength((long)mebibytes << 20);
    }

    private static string Zip(string path)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var random = new Random(1);
        foreach (var (name, kibibytes, noise) in new[]
        {
            ("database/orders.db", 9400, 0.35), ("database/customers.db", 3100, 0.3),
            ("logs/access.log", 5200, 0.08), ("logs/error.log", 640, 0.12),
            ("media/banner.jpg", 880, 1.0), ("media/intro.mp4", 7300, 0.97),
            ("docs/manual.pdf", 2100, 0.8), ("docs/readme.txt", 12, 0.2),
            ("config/settings.json", 6, 0.25),
        })
        {
            // Only the noisy part does not compress: the bars differ like those of real files.
            var content = new byte[kibibytes * 1024];
            random.NextBytes(content.AsSpan(0, (int)(content.Length * noise)));
            var entry = zip.CreateEntry(name);
            entry.LastWriteTime = new DateTimeOffset(2026, 12, 20, 9, 30, 0, TimeSpan.Zero);
            using var stream = entry.Open();
            stream.Write(content);
        }

        return path;
    }

    private sealed class Clock : TimeProvider
    {
        public long Seconds { get; set; }

        public override long TimestampFrequency => 1;

        public override long GetTimestamp() => Seconds;
    }
}
