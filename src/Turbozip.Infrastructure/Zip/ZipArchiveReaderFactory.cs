using Turbozip.Application.Ports;
using Turbozip.Domain;
using Turbozip.Infrastructure.Volumes;

namespace Turbozip.Infrastructure.Zip;

public sealed class ZipArchiveReaderFactory : IArchiveReaderFactory
{
    public IArchiveReader Open(string path, string? password)
    {
        if (password is not null)
            throw new TurbozipException(ErrorCode.UnsupportedFeature, "Encryption is not supported yet.");

        if (!path.EndsWith(".001", StringComparison.Ordinal))
            return new ZipArchiveReader(() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16));

        var volumes = new VolumeReadStream(path);
        try
        {
            return new ZipArchiveReader(volumes.Reopen);
        }
        catch (TurbozipException e) when (e.Code == ErrorCode.CorruptArchive)
        {
            // The central directory is at the end of the set: a volume missing anywhere shows up here.
            throw new TurbozipException(
                e.Code,
                $"{e.Message} The volume '{Path.GetFileName(volumes.NextPart)}' is missing, or the set is damaged.",
                e);
        }
    }
}
