using Turbozip.Application.Ports;
using Turbozip.Domain;

namespace Turbozip.Infrastructure.Zip;

public sealed class ZipArchiveReaderFactory : IArchiveReaderFactory
{
    public IArchiveReader Open(string path, string? password)
    {
        if (password is not null)
            throw new TurbozipException(ErrorCode.UnsupportedFeature, "Encryption is not supported yet.");

        return new ZipArchiveReader(
            () => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16));
    }
}
