using Turbozip.Application.Ports;

namespace Turbozip.Application.UseCases;

/// <summary>Extraction into nowhere: every file is read, inflated and checked.</summary>
public sealed class TestArchive(IFileSystem files, IBlockCodec codec, IArchiveReaderFactory readers)
{
    public Task ExecuteAsync(
        string archive, string? password, int? threads, IProgress<ProgressInfo>? progress, CancellationToken ct) =>
        new ExtractArchive(files, codec, readers).TestAsync(archive, password, threads, progress, ct);
}
