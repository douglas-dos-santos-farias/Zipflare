using Turbozip.Application.Ports;
using Turbozip.Domain;
using Turbozip.Infrastructure.Crypto;
using Turbozip.Infrastructure.Volumes;

namespace Turbozip.Infrastructure.Zip;

public sealed class ZipArchiveWriterFactory(IFileSystem files) : IArchiveWriterFactory
{
    public IArchiveWriter? Create(string path, CompressionSettings settings, string? password, OverwritePolicy policy)
    {
        WinZipAes.EnsureNotEmpty(password);

        var output = settings.VolumeSize is not { } size ? files.CreateOutput(path, policy)
            : policy == OverwritePolicy.Skip && VolumeOutputFile.Exists(path) ? null
            : new VolumeOutputFile(path, size, policy);
        return output is null ? null : new ZipArchiveWriter(output, settings.BlockSize, password);
    }
}
