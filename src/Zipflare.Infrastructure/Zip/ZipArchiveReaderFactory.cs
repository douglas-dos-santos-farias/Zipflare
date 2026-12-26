using Zipflare.Application.Ports;
using Zipflare.Domain;
using Zipflare.Infrastructure.Crypto;
using Zipflare.Infrastructure.Volumes;

namespace Zipflare.Infrastructure.Zip;

public sealed class ZipArchiveReaderFactory : IArchiveReaderFactory
{
    public IArchiveReader Open(string path, string? password)
    {
        WinZipAes.EnsureNotEmpty(password);

        if (!path.EndsWith(".001", StringComparison.Ordinal))
            return new ZipArchiveReader(() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16), password);

        var volumes = new VolumeReadStream(path);
        try
        {
            return new ZipArchiveReader(volumes.Reopen, password);
        }
        catch (ZipflareException e) when (e.Code == ErrorCode.CorruptArchive)
        {
            // The central directory is at the end of the set: a volume missing anywhere shows up here.
            throw new ZipflareException(
                e.Code,
                $"{e.Message} The volume '{Path.GetFileName(volumes.NextPart)}' is missing, or the set is damaged.",
                e);
        }
    }
}
