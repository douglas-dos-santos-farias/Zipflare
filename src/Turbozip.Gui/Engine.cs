using Turbozip.Application.Ports;
using Turbozip.Application.UseCases;
using Turbozip.Infrastructure.Deflate;
using Turbozip.Infrastructure.FileSystem;
using Turbozip.Infrastructure.Zip;

namespace Turbozip.Gui;

/// <summary>The use cases, wired the same way the command line wires them.</summary>
public sealed record Engine(CompressArchive Compress, ExtractArchive Extract, ListArchive List, IArchiveReaderFactory Readers)
{
    public static Engine Create()
    {
        var files = new LocalFileSystem();
        var codec = new DeflateBlockCodec();
        var readers = new ZipArchiveReaderFactory();
        return new Engine(
            new CompressArchive(files, codec, new ZipArchiveWriterFactory(files)),
            new ExtractArchive(files, codec, readers),
            new ListArchive(readers),
            readers);
    }
}
