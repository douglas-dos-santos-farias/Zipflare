using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Turbozip.Client;

internal static class ExecutableLocator
{
    private const int Executable = 0b111_101_101; // 0755
    private const int CanExecute = 1; // X_OK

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

        // Restoring a package loses the execute bit.
        if (!windows)
            EnsureExecutable(found, path => chmod(path, Executable) == 0, path => access(path, CanExecute) == 0);
        return found;
    }

    /// <summary>A failed chmod (another user's file, a read-only folder) is fine when the bit is already there.</summary>
    internal static void EnsureExecutable(string path, Func<string, bool> makeExecutable, Func<string, bool> canExecute)
    {
        if (!makeExecutable(path) && !canExecute(path))
            throw new UnauthorizedAccessException(
                $"'{path}' is not executable and this user cannot change it. Run: chmod +x '{path}'");
    }

    public static IEnumerable<string> DefaultRoots()
    {
        yield return AppContext.BaseDirectory;
        // Classic ASP.NET: the base is the site, the assemblies are in bin.
        yield return Path.Combine(AppContext.BaseDirectory, "bin");
        // Loaded from memory there is no location, and .NET Framework throws on the empty path.
        var location = typeof(ExecutableLocator).Assembly.Location;
        if (location.Length > 0)
            yield return Path.GetDirectoryName(location)!;
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int chmod(string path, int mode);

    [DllImport("libc", SetLastError = true)]
    private static extern int access(string path, int mode);
}
