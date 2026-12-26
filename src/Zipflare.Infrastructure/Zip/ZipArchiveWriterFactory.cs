using Zipflare.Application.Ports;
using Zipflare.Domain;
using Zipflare.Infrastructure.Crypto;
using Zipflare.Infrastructure.Volumes;

namespace Zipflare.Infrastructure.Zip;

public sealed class ZipArchiveWriterFactory(IFileSystem files) : IArchiveWriterFactory
{
    public IArchiveWriter? Create(string path, CompressionSettings settings, string? password, OverwritePolicy policy)
    {
        WinZipAes.EnsureWritable(password);

        var output = settings.VolumeSize is not { } size ? files.CreateOutput(path, policy)
            : policy == OverwritePolicy.Skip && VolumeOutputFile.Exists(path) ? null
            : new VolumeOutputFile(path, size, policy);
        return output is null ? null : new ZipArchiveWriter(output, settings.BlockSize, password);
    }
}
