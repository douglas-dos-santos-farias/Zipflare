using System.Globalization;
using Turbozip.Application.Ports;
using Turbozip.Domain;
using Turbozip.Infrastructure.FileSystem;

namespace Turbozip.Infrastructure.Volumes;

/// <summary>
/// The volumes <c>basePath.001</c>, <c>.002</c>... of one file, written to temporaries and renamed on
/// <see cref="Commit"/>, <c>.001</c> last.
/// </summary>
public sealed class VolumeOutputFile : IOutputFile
{
    private readonly string _basePath;
    private readonly OverwritePolicy _policy;
    private readonly VolumeWriteStream _stream;

    // Set once the temporaries are renamed or deleted.
    private bool _closed;

    public VolumeOutputFile(string basePath, long volumeSize, OverwritePolicy policy)
    {
        _basePath = Path.GetFullPath(basePath);
        _policy = policy;
        var exists = Exists(_basePath);
        if (exists && policy != OverwritePolicy.Overwrite)
            throw AtomicOutputFile.Exists(Part(_basePath, 1));

        // Data must be on disk before it takes the place of a set the user already has.
        _stream = new VolumeWriteStream(_basePath, volumeSize, flushToDisk: exists);
    }

    public Stream Stream => _stream;

    /// <summary>True when any volume of <paramref name="basePath"/> is there, the first or a higher one.</summary>
    public static bool Exists(string basePath)
    {
        var full = Path.GetFullPath(basePath);
        var folder = Path.GetDirectoryName(full)!;
        var prefix = Path.GetFileName(full) + ".";
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return Directory.Exists(folder) && Directory.EnumerateFiles(folder).Any(path =>
        {
            var name = Path.GetFileName(path);
            if (!name.StartsWith(prefix, comparison))
                return false;

            var suffix = name[prefix.Length..];
            return int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && number > 0 && suffix == number.ToString("D3", CultureInfo.InvariantCulture);
        });
    }

    internal static string Part(string basePath, int number) =>
        string.Create(CultureInfo.InvariantCulture, $"{basePath}.{number:D3}");

    public void Commit(DateTimeOffset? modified, int? unixMode)
    {
        if (_closed)
            throw new InvalidOperationException("The output file is already committed or discarded.");

        try
        {
            _stream.Close();
            foreach (var temporary in _stream.Temporaries)
            {
                if (modified is { } time)
                    File.SetLastWriteTimeUtc(temporary, time.UtcDateTime);
                if (!OperatingSystem.IsWindows() && unixMode is { } mode)
                    File.SetUnixFileMode(temporary, (UnixFileMode)(mode & 0x1FF));
            }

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
        // A set that appeared after the constructor. Skip keeps it, like one that was there from the start.
        if (_policy != OverwritePolicy.Overwrite && Exists(_basePath))
        {
            if (_policy == OverwritePolicy.Fail)
                throw AtomicOutputFile.Exists(Part(_basePath, 1));
            return;
        }

        var count = _stream.Temporaries.Count;
        var backups = new List<(string Original, string Backup)>();
        var placed = new List<string>();
        try
        {
            // The old set is moved aside whole, so that a failure can put it back. Past the new last volume
            // only the unbroken run is stale: a number further on may be a file of the user's.
            if (_policy == OverwritePolicy.Overwrite)
            {
                for (var number = 1; ; number++)
                {
                    var part = Part(_basePath, number);
                    if (File.Exists(part))
                    {
                        var backup = $"{part}.{Guid.NewGuid():N}.tmp";
                        File.Move(part, backup);
                        backups.Add((part, backup));
                    }
                    else if (number > count)
                    {
                        break;
                    }
                }
            }

            for (var number = count; number > 0; number--)
            {
                var part = Part(_basePath, number);
                AtomicOutputFile.MoveWithoutOverwriting(_stream.Temporaries[number - 1], part);
                placed.Add(part);
            }
        }
        catch
        {
            placed.ForEach(File.Delete);

            // .001 goes back last. A backup that cannot be restored stays on disk.
            for (var i = backups.Count - 1; i >= 0; i--)
                File.Move(backups[i].Backup, backups[i].Original);
            throw;
        }

        _closed = true;
        foreach (var (_, backup) in backups)
        {
            try
            {
                File.Delete(backup);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The new set is in place: a leftover temporary is not a failure.
            }
        }
    }

    private void Discard()
    {
        if (_closed)
            return;

        _stream.Dispose();
        _stream.Temporaries.ForEach(File.Delete);
        _closed = true;
    }
}
