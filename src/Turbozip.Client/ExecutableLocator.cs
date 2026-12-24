using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Turbozip.Client;

internal static class ExecutableLocator
{
    private const int Executable = 0b111_101_101; // 0755

    /// <summary>The explicit path, else the one the package copied next to the application.</summary>
    public static string Find(string? explicitPath, IEnumerable<string> roots)
    {
        if (explicitPath is not null)
        {
            var chosen = Path.GetFullPath(explicitPath);
            return File.Exists(chosen) ? chosen : throw new FileNotFoundException($"turbozip not found at '{chosen}'.", chosen);
        }

        var windows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var rid = windows && Environment.Is64BitOperatingSystem ? "win-x64"
            : RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && RuntimeInformation.OSArchitecture == Architecture.X64 ? "linux-x64"
            : throw new PlatformNotSupportedException(
                $"The package ships turbozip for win-x64 and linux-x64 only; set {nameof(TurbozipClientOptions.ExecutablePath)}.");

        var candidates = roots.Select(root => Path.Combine(root, "turbozip", rid, windows ? "turbozip.exe" : "turbozip")).ToList();
        var found = candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException($"turbozip not found. Looked at: '{string.Join("', '", candidates)}'.");

        // Restoring a package loses the execute bit. A failure means a read-only folder, where it must be set already.
        if (!windows)
            _ = chmod(found, Executable);
        return found;
    }

    public static IEnumerable<string> DefaultRoots()
    {
        yield return AppContext.BaseDirectory;
        // Classic ASP.NET: the base is the site, the assemblies are in bin.
        yield return Path.Combine(AppContext.BaseDirectory, "bin");
        if (Path.GetDirectoryName(typeof(ExecutableLocator).Assembly.Location) is { Length: > 0 } folder)
            yield return folder;
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int chmod(string path, int mode);
}
