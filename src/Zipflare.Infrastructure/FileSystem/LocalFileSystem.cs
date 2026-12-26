using System.Text.RegularExpressions;
using Zipflare.Application.Ports;
using Zipflare.Domain;

namespace Zipflare.Infrastructure.FileSystem;

public sealed partial class LocalFileSystem : IFileSystem
{
    // Hidden and system files are part of the input too, and an unreadable folder must not be silently left out.
    private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    public IReadOnlyList<SourceFile> Scan(
        IReadOnlyList<string> inputs, string excludedPath, Action<string> warn, bool splitOutput = false,
        CancellationToken ct = default)
    {
        var excluded = Path.GetFullPath(excludedPath);
        var found = new List<SourceFile>();

        foreach (var input in inputs)
        {
            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!info.Exists)
                throw new ZipflareException(ErrorCode.Failure, $"Input not found: '{input}'.");

            // Leaving it out would archive less than asked, possibly nothing, over the user's only copy.
            if (info is FileInfo && OutputSuffixOf(info.FullName, excluded, splitOutput) is not null)
                throw new ZipflareException(ErrorCode.Usage, $"Input is the output file or one of its volumes: '{input}'.");

            // A drive root has no name of its own: its contents go to the top of the archive.
            Add(info, Path.GetDirectoryName(path) is null ? "" : info.Name);
        }

        return found;

        void Add(FileSystemInfo info, string name)
        {
            ct.ThrowIfCancellationRequested();

            // LinkTarget is set for symbolic links and junctions only: cloud placeholders and the like are read normally.
            if (info.LinkTarget is not null)
            {
                warn($"Skipping link: '{info.FullName}'.");
                return;
            }

            // Opening a FIFO blocks and a device may never end.
            if (info is FileInfo && OperatingSystem.IsLinux() && !LinuxFileType.IsRegular(info.FullName))
            {
                warn($"Skipping special file: '{info.FullName}'.");
                return;
            }

            if (info is FileInfo && OutputSuffixOf(info.FullName, excluded, splitOutput) is { } suffix)
            {
                // A volume may also be a file of the user's that happens to be named like one.
                if (suffix.Length > 0 && !suffix.Value.EndsWith(".tmp", PathComparison))
                    warn($"Skipping output volume: '{info.FullName}'.");
                return;
            }

            // The size and date that come with a directory listing lag behind a file that is open for writing.
            info.Refresh();

            var directory = info as DirectoryInfo;
            if (name.Length > 0)
            {
                found.Add(new SourceFile(info.FullName, new EntrySource(
                    name,
                    info is FileInfo file ? file.Length : 0,
                    new DateTimeOffset(info.LastWriteTimeUtc),
                    OperatingSystem.IsWindows() ? null : (int)info.UnixFileMode,
                    directory is not null)));
            }

            if (directory is null)
                return;

            var prefix = name.Length > 0 ? name + "/" : "";
            foreach (var child in directory.EnumerateFileSystemInfos("*", Everything).OrderBy(c => c.Name, StringComparer.Ordinal))
                Add(child, prefix + child.Name);
        }
    }

    public Stream OpenRead(string path) => new FileStream(
        path,
        FileMode.Open,
        FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete,
        bufferSize: 0,
        FileOptions.Asynchronous | FileOptions.SequentialScan);

    public IOutputFile? CreateOutput(string path, OverwritePolicy policy)
    {
        var full = Path.GetFullPath(path);
        if (policy != OverwritePolicy.Overwrite && Path.Exists(full))
            return policy == OverwritePolicy.Skip ? null : throw AtomicOutputFile.Exists(full);

        return new AtomicOutputFile(full, policy);
    }

    public bool CreateDirectory(string path)
    {
        var created = !Directory.Exists(path);
        Directory.CreateDirectory(path);
        return created;
    }

    public void RestoreDirectory(string path, DateTimeOffset modified, int? unixMode)
    {
        // A link's target may be anywhere.
        if (new DirectoryInfo(path).LinkTarget is not null)
            return;

        Directory.SetLastWriteTimeUtc(path, modified.UtcDateTime);

        // Permission bits only, as for files.
        if (!OperatingSystem.IsWindows() && unixMode is { } mode)
            File.SetUnixFileMode(path, (UnixFileMode)(mode & 0x1FF));
    }

    /// <summary>
    /// Null unless the path is the output itself, a volume of it (.001 and up) or a temporary of either;
    /// otherwise what follows the output's name, matched: a volume number, a temporary's tail, both or nothing.
    /// A split output never writes the bare name, so nothing following it is not a match then.
    /// </summary>
    private static Match? OutputSuffixOf(string path, string output, bool splitOutput) =>
        path.StartsWith(output, PathComparison) && OutputSuffix().Match(path, output.Length) is { Success: true } match
            && (match.Length > 0 || !splitOutput)
                ? match
                : null;

    [GeneratedRegex(@"\G(\.[0-9]{3,})?(\.[0-9a-f]{32}\.tmp)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OutputSuffix();
}
