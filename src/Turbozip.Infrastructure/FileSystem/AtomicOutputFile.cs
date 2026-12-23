using Turbozip.Application.Ports;
using Turbozip.Domain;

namespace Turbozip.Infrastructure.FileSystem;

/// <summary>Writes to <c>destination.guid.tmp</c> next to the destination and renames it on <see cref="Commit"/>.</summary>
internal sealed class AtomicOutputFile : IOutputFile
{
    private readonly string _destination;
    private readonly string _temporary;
    private readonly OverwritePolicy _policy;
    private readonly FileStream _stream;

    // Set once the temporary is renamed or deleted.
    private bool _closed;

    public AtomicOutputFile(string destination, OverwritePolicy policy)
    {
        _destination = destination;
        _policy = policy;
        _temporary = $"{destination}.{Guid.NewGuid():N}.tmp";
        _stream = new FileStream(_temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0, useAsync: true);
    }

    public Stream Stream => _stream;

    public static TurbozipException Exists(string path, Exception? inner = null) =>
        new(ErrorCode.DestinationExists, $"Destination already exists: '{path}'.", inner);

    public void Commit(DateTimeOffset? modified, int? unixMode)
    {
        if (_closed)
            throw new InvalidOperationException("The output file is already committed or discarded.");

        try
        {
            // Data must be on disk before it takes the place of a file the user already has.
            // ponytail: new files are not fsynced, a power cut can leave them incomplete; flush always if that matters.
            if (_policy == OverwritePolicy.Overwrite && File.Exists(_destination))
                _stream.Flush(flushToDisk: true);
            _stream.Dispose();

            if (modified is { } time)
                File.SetLastWriteTimeUtc(_temporary, time.UtcDateTime);

            // Permission bits only: setuid and friends from an archive are not restored.
            if (!OperatingSystem.IsWindows() && unixMode is { } mode)
                File.SetUnixFileMode(_temporary, (UnixFileMode)(mode & 0x1FF));

            Publish();
        }
        finally
        {
            Discard();
        }
    }

    public ValueTask DisposeAsync()
    {
        Discard();
        return ValueTask.CompletedTask;
    }

    private void Publish()
    {
        if (_policy == OverwritePolicy.Overwrite)
        {
            File.Move(_temporary, _destination, overwrite: true);
        }
        else
        {
            try
            {
                MoveWithoutOverwriting(_temporary, _destination);
            }
            catch (IOException e) when (Path.Exists(_destination))
            {
                // It appeared after CreateOutput. Skip keeps it, like one that was there from the start.
                if (_policy == OverwritePolicy.Fail)
                    throw Exists(_destination, e);
                return;
            }
        }

        _closed = true;
    }

    internal static void MoveWithoutOverwriting(string source, string destination)
    {
        if (OperatingSystem.IsWindows())
        {
            File.Move(source, destination, overwrite: false);
            return;
        }

        // On Unix, File.Move may check and then rename, replacing a file created in between.
        // Claiming the name with an exclusive create is atomic; the rename then replaces only our own placeholder.
        new FileStream(destination, FileMode.CreateNew).Dispose();
        try
        {
            File.Move(source, destination, overwrite: true);
        }
        catch
        {
            File.Delete(destination);
            throw;
        }
    }

    private void Discard()
    {
        if (_closed)
            return;

        try
        {
            _stream.Dispose();
        }
        finally
        {
            File.Delete(_temporary);
            _closed = true;
        }
    }
}
