using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace Turbozip.Gui.Services;

/// <summary>Makes TurboZip what opens a .zip.</summary>
public interface IDefaultApp
{
    /// <summary>Only what an installer registered can be the default.</summary>
    bool IsAvailable { get; }

    /// <summary>What to tell the user. Throws <see cref="IOException"/> when it could not be done.</summary>
    Task<string> MakeDefaultAsync();
}

public sealed class DefaultApp : IDefaultApp
{
    private const string DesktopEntry = "turbozip.desktop";

    public bool IsAvailable { get; } = OperatingSystem.IsWindows()
        ? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\RegisteredApplications", "TurboZip", null) is not null
        : File.Exists("/usr/share/applications/" + DesktopEntry);

    public async Task<string> MakeDefaultAsync()
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows leaves the choice to the user: all a program can do is open the right page.
            await RunAsync(new("ms-settings:defaultapps?registeredAppMachine=TurboZip") { UseShellExecute = true });
            return "In Settings, choose TurboZip for .zip files.";
        }

        await RunAsync(new("xdg-mime", ["default", DesktopEntry, "application/zip"]));
        var current = await RunAsync(new("xdg-mime", ["query", "default", "application/zip"]) { RedirectStandardOutput = true });
        return current.Trim() == DesktopEntry
            ? "TurboZip now opens .zip files."
            : throw new IOException("The system did not accept TurboZip as the default for .zip files.");
    }

    private static async Task<string> RunAsync(ProcessStartInfo start)
    {
        try
        {
            // Null when an open program, such as Settings, took the request.
            using var process = Process.Start(start);
            if (process is null || start.UseShellExecute)
                return "";

            var output = start.RedirectStandardOutput ? await process.StandardOutput.ReadToEndAsync() : "";
            await process.WaitForExitAsync();
            return output;
        }
        catch (Win32Exception e)
        {
            throw new IOException(
                start.UseShellExecute
                    ? $"Settings could not be opened: {e.Message}"
                    : $"{start.FileName} was not found. Install xdg-utils and try again.",
                e);
        }
    }
}
