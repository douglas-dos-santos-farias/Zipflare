using System;
using System.Collections.Generic;
using System.IO;

namespace Turbozip.Client;

/// <summary>What a killed turbozip leaves behind: files named <c>destination.guid.tmp</c>, the guid led by its run.</summary>
internal static class Temporaries
{
    /// <summary>16 hex digits, handed to the process in TURBOZIP_RUN_ID.</summary>
    public static string NewRunId() => Guid.NewGuid().ToString("N").Substring(0, 16);

    /// <summary>
    /// Best effort, and only what carries the run: other operations, other programs and the set being overwritten
    /// (renamed to temporaries without it) are left alone.
    /// </summary>
    public static void Delete(string folder, string runId, bool recursive)
    {
        var folders = new Stack<string>();
        folders.Push(folder);
        while (folders.Count > 0)
        {
            var current = folders.Pop();
            try
            {
                foreach (var path in Directory.GetFiles(current))
                {
                    if (IsOfRun(Path.GetFileName(path), runId))
                        TryDelete(path);
                }

                if (!recursive)
                    continue;

                // Listed with their attributes: asking again could fail on one and lose the others.
                foreach (var child in new DirectoryInfo(current).GetDirectories())
                {
                    // A link may lead anywhere.
                    if ((child.Attributes & FileAttributes.ReparsePoint) == 0)
                        folders.Push(child.FullName);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Cleaning up must not hide why it was needed.
            }
        }
    }

    // name.<run><16 hex>.tmp
    private static bool IsOfRun(string name, string runId)
    {
        var start = name.Length - ".tmp".Length - 32;
        return start > 0 && name[start - 1] == '.' && name.EndsWith(".tmp", StringComparison.Ordinal)
            && string.CompareOrdinal(name, start, runId, 0, runId.Length) == 0;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
