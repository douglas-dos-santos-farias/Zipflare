using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Turbozip.Client;

/// <summary>What a killed turbozip leaves behind: files named <c>destination.guid.tmp</c>.</summary>
internal static class Temporaries
{
    // Coarse file system clocks may put a file slightly before the process that made it.
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(2);

    private static readonly Regex Name = new(@"\.[0-9a-f]{32}\.tmp\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// Best effort, and only what this run can have written: recent (the set being overwritten was renamed to
    /// the same pattern, but keeps its date) and not held by anyone (another operation's).
    /// </summary>
    public static void Delete(string folder, string namePrefix, bool recursive, DateTime startedUtc)
    {
        var comparison = RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;
        var folders = new Stack<string>();
        folders.Push(folder);
        while (folders.Count > 0)
        {
            var current = folders.Pop();
            try
            {
                foreach (var path in Directory.GetFiles(current))
                {
                    var name = Path.GetFileName(path);
                    if (name.StartsWith(namePrefix, comparison) && Name.IsMatch(name))
                        TryDelete(path, startedUtc - Slack);
                }

                if (!recursive)
                    continue;

                foreach (var child in Directory.GetDirectories(current))
                {
                    // A link may lead anywhere.
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                        folders.Push(child);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Cleaning up must not hide why it was needed.
            }
        }
    }

    private static void TryDelete(string path, DateTime since)
    {
        try
        {
            if (File.GetLastWriteTimeUtc(path) < since)
                return;

            new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose).Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
