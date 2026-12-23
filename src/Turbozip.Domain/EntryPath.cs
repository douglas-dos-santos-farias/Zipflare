namespace Turbozip.Domain;

public static class EntryPath
{
    /// <summary>Full path of an archive entry under the destination; throws UnsafePath if it is not strictly inside it.</summary>
    public static string Resolve(string destinationRoot, string entryName)
    {
        // Explicit checks: Path.IsPathRooted does not see drive letters or backslashes on Linux.
        if (string.IsNullOrEmpty(entryName)
            || entryName[0] is '/' or '\\'
            || (entryName.Length >= 2 && entryName[1] == ':' && char.IsAsciiLetter(entryName[0]))
            || entryName.Contains('\0'))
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

    private static TurbozipException Unsafe(string entryName) =>
        new(ErrorCode.UnsafePath, $"Unsafe entry path: '{entryName}'.");
}
