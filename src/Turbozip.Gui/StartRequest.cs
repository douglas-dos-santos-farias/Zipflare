namespace Turbozip.Gui;

public enum StartAction { None, Open, Add, Compress, Extract, ExtractHere, ExtractTo }

/// <summary>What the window was opened for. <c>Output</c> is only for <see cref="StartAction.Compress"/>.</summary>
public sealed record StartRequest(
    StartAction Action, IReadOnlyList<string> Paths, string? Output = null, string? Error = null)
{
    public static StartRequest Nothing { get; } = new(StartAction.None, []);

    /// <summary>Never throws: a mistake is in <see cref="Error"/>.</summary>
    public static StartRequest Parse(IReadOnlyList<string> args)
    {
        try
        {
            return args switch
            {
                [] => Nothing,
                ["--add", var list] => new(StartAction.Add, ReadList(list)),
                ["--compress", var list, var output] => new(StartAction.Compress, ReadList(list), Path.GetFullPath(output)),
                ["--extract", var archive] => new(StartAction.Extract, [Path.GetFullPath(archive)]),
                ["--extract-here", var archive] => new(StartAction.ExtractHere, [Path.GetFullPath(archive)]),
                ["--extract-to", var archive] => new(StartAction.ExtractTo, [Path.GetFullPath(archive)]),
                [var option, ..] when option.StartsWith("--", StringComparison.Ordinal) =>
                    Nothing with { Error = $"TurboZip was opened with arguments it does not understand: {string.Join(' ', args)}" },
                _ => new(StartAction.Open, [.. args.Select(Path.GetFullPath)]),
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Nothing with { Error = e.Message };
        }
    }

    /// <summary>One path per line: a selection may not fit in a command line.</summary>
    private static string[] ReadList(string list)
    {
        list = Path.GetFullPath(list);
        string[] paths = [.. File.ReadAllLines(list).Where(l => l.Length > 0).Select(Path.GetFullPath)];

        // The context menu leaves it behind for the window to delete. Any other file is the user's.
        var name = Path.GetFileName(list);
        if (name.StartsWith("turbozip-", StringComparison.Ordinal) && name.EndsWith(".list", StringComparison.Ordinal)
            && string.Equals(Path.GetDirectoryName(list), Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                File.Delete(list);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // It was read: a leftover in the temporary folder is no reason to stop.
            }
        }

        return paths;
    }
}
