using Turbozip.Domain;

namespace Turbozip.Application.Ports;

public record SourceFile(string FullPath, EntrySource Entry);

public interface IFileSystem
{
    /// <summary>
    /// Files and folders under <paramref name="inputs"/>, named relative to each input's parent with '/'.
    /// Links are reported to <paramref name="warn"/> and skipped; <paramref name="excludedPath"/>,
    /// its volumes and temporaries are left out silently.
    /// </summary>
    IReadOnlyList<SourceFile> Scan(IReadOnlyList<string> inputs, string excludedPath, Action<string> warn);

    Stream OpenRead(string path);

    /// <summary>Null when the policy is <c>Skip</c> and the destination exists.</summary>
    IOutputFile? CreateOutput(string path, OverwritePolicy policy);

    void CreateDirectory(string path);
}
