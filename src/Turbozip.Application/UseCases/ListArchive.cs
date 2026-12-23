using Turbozip.Application.Ports;
using Turbozip.Domain;

namespace Turbozip.Application.UseCases;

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
            throw new TurbozipException(ErrorCode.Failure, e.Message, e);
        }
    }
}
