using Turbozip.Application.Ports;
using Turbozip.Domain;
using Turbozip.Infrastructure.Volumes;

namespace Turbozip.Infrastructure.Zip;

public sealed class ZipArchiveWriterFactory(IFileSystem files) : IArchiveWriterFactory
{
    public IArchiveWriter? Create(string path, CompressionSettings settings, string? password, OverwritePolicy policy)
    {
        // Refused, never ignored: the user would take the result for an encrypted archive.
        if (password is not null)
            throw new TurbozipException(ErrorCode.UnsupportedFeature, "Encryption is not supported yet.");

        var output = settings.VolumeSize is not { } size ? files.CreateOutput(path, policy)
            : policy == OverwritePolicy.Skip && VolumeOutputFile.Exists(path) ? null
            : new VolumeOutputFile(path, size, policy);
        return output is null ? null : new ZipArchiveWriter(output, settings.BlockSize);
    }
}
