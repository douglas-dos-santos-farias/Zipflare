using Turbozip.Domain;

namespace Turbozip.Application.Ports;

public record SourceFile(string FullPath, EntrySource Entry);

public interface IFileSystem
{
    /// <summary>
    /// Files and folders under <paramref name="inputs"/>, named relative to each input's parent with '/'.
    /// Links are reported to <paramref name="warn"/> and skipped; <paramref name="excludedPath"/>,
    /// its volumes and temporaries are left out silently. With <paramref name="splitOutput"/> only volumes are
    /// written, so a file at <paramref name="excludedPath"/> itself is an ordinary input.
    /// </summary>
    IReadOnlyList<SourceFile> Scan(
        IReadOnlyList<string> inputs, string excludedPath, Action<string> warn, bool splitOutput = false,
        CancellationToken ct = default);

    Stream OpenRead(string path);

    /// <summary>Null when the policy is <c>Skip</c> and the destination exists.</summary>
    IOutputFile? CreateOutput(string path, OverwritePolicy policy);

    /// <summary>Creates the folder and its parents; false when it was already there.</summary>
    bool CreateDirectory(string path);

    /// <summary>Applies an archived folder's date and, on Unix, permissions. A link is left alone.</summary>
    void RestoreDirectory(string path, DateTimeOffset modified, int? unixMode);
}
