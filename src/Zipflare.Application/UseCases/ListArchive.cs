using Zipflare.Application.Ports;
using Zipflare.Domain;

namespace Zipflare.Application.UseCases;

public sealed class ListArchive(IArchiveReaderFactory readers)
{
    public IReadOnlyList<ArchiveEntry> Execute(string archive)
    {
        try
        {
            var reader = readers.Open(archive, null);
            try
            {
                return reader.Entries;
            }
            finally
            {
                reader.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ZipflareException(ErrorCode.Failure, e.Message, e);
        }
    }
}
