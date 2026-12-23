using Turbozip.Application.Ports;
using Turbozip.Domain;

namespace Turbozip.Infrastructure.Zip;

public sealed class ZipArchiveWriterFactory(IFileSystem files) : IArchiveWriterFactory
{
    public IArchiveWriter? Create(string path, CompressionSettings settings, string? password, OverwritePolicy policy)
    {
        // Refused, never ignored: the user would take the result for an encrypted or split archive.
        if (password is not null)
            throw new TurbozipException(ErrorCode.UnsupportedFeature, "Encryption is not supported yet.");
        if (settings.VolumeSize is not null)
            throw new TurbozipException(ErrorCode.UnsupportedFeature, "Volumes are not supported yet.");

        return files.CreateOutput(path, policy) is { } output ? new ZipArchiveWriter(output, settings.BlockSize) : null;
    }
}
