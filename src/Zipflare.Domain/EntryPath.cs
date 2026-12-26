namespace Zipflare.Domain;

public static class EntryPath
{
    /// <summary>Full path of an archive entry under the destination; throws UnsafePath if it is not strictly inside it.</summary>
    public static string Resolve(string destinationRoot, string entryName)
    {
        // Explicit checks: Path.IsPathRooted does not see drive letters or backslashes on Linux.
        if (string.IsNullOrEmpty(entryName)
            || entryName[0] is '/' or '\\'
            || IsDrivePath(entryName)
            || entryName.Contains('\0')
            || (OperatingSystem.IsWindows() && entryName.Split('/', '\\').Any(IsRewrittenByWindows)))
        {
            throw Unsafe(entryName);
        }

        var root = Path.GetFullPath(destinationRoot);
        if (!Path.EndsInDirectorySeparator(root))
        {
            root += Path.DirectorySeparatorChar;
        }

        var full = Path.GetFullPath(root + entryName.Replace('\\', '/'));

        return full.Length > root.Length && full.StartsWith(root, StringComparison.Ordinal)
            ? full
            : throw Unsafe(entryName);
    }

    /// <summary>"C:", "C:/x" or "C:\x". On Unix "a:b" is an ordinary name; Windows refuses any colon below.</summary>
    private static bool IsDrivePath(string name) =>
        name.Length >= 2 && name[1] == ':' && char.IsAsciiLetter(name[0])
        && (name.Length == 2 || name[2] is '/' or '\\');

    /// <summary>Names Windows would turn into a device, an alternate stream or another name.</summary>
    private static bool IsRewrittenByWindows(string segment)
    {
        // "." and ".." are left to the containment check.
        if (segment is "" or "." or "..")
        {
            return false;
        }

        if (segment.Contains(':') || segment[^1] is '.' or ' ')
        {
            return true;
        }

        // Devices keep their meaning with any extension: "nul.txt" is still NUL.
        var stem = segment.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || (stem.Length == 4
                && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && stem[3] is (>= '1' and <= '9') or '\u00B9' or '\u00B2' or '\u00B3');
    }

    private static ZipflareException Unsafe(string entryName) =>
        new(ErrorCode.UnsafePath, $"Unsafe entry path: '{entryName}'.");
}
