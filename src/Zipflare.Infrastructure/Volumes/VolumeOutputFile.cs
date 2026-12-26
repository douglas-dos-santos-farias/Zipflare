using System.Globalization;
using Zipflare.Application.Ports;
using Zipflare.Domain;
using Zipflare.Infrastructure.FileSystem;

namespace Zipflare.Infrastructure.Volumes;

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
        var existing = Existing(_basePath);
        if (existing is not null && policy != OverwritePolicy.Overwrite)
            throw AtomicOutputFile.Exists(existing);

        // Data must be on disk before it takes the place of a set the user already has.
        _stream = new VolumeWriteStream(_basePath, volumeSize, flushToDisk: existing is not null);
    }

    public Stream Stream => _stream;

    /// <summary>How the old set is moved aside and back; replaced in tests to stand for a locked file.</summary>
    internal Action<string, string> Move { get; init; } = File.Move;

    /// <summary>True when any volume of <paramref name="basePath"/> is there, the first or a higher one.</summary>
    public static bool Exists(string basePath) => Existing(basePath) is not null;

    private static string? Existing(string basePath)
    {
        var full = Path.GetFullPath(basePath);
        var folder = Path.GetDirectoryName(full)!;
        var prefix = Path.GetFileName(full) + ".";
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return !Directory.Exists(folder) ? null : Directory.EnumerateFiles(folder).Where(path =>
        {
            var name = Path.GetFileName(path);
            if (!name.StartsWith(prefix, comparison))
                return false;

            var suffix = name[prefix.Length..];
            return int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && number > 0 && suffix == number.ToString("D3", CultureInfo.InvariantCulture);
        }).Min(StringComparer.Ordinal);
    }

    internal static string Part(string basePath, int number) =>
        string.Create(CultureInfo.InvariantCulture, $"{basePath}.{number:D3}");

    public void Commit(DateTimeOffset? modified, int? unixMode)
    {
        if (_closed)
            throw new InvalidOperationException("The output file is already committed or discarded.");

        try
        {
            _stream.Complete();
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
        if (_policy != OverwritePolicy.Overwrite && Existing(_basePath) is { } existing)
        {
            if (_policy == OverwritePolicy.Fail)
                throw AtomicOutputFile.Exists(existing);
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
                        Move(part, backup);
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
        catch (Exception e)
        {
            // Every step is attempted: one locked file must not leave the rest of the old set under other names.
            placed.ForEach(TryDelete);

            // .001 goes back last. A backup that cannot be restored stays on disk.
            var stranded = new List<string>();
            for (var i = backups.Count - 1; i >= 0; i--)
            {
                try
                {
                    Move(backups[i].Backup, backups[i].Original);
                }
                catch (Exception restore) when (restore is IOException or UnauthorizedAccessException)
                {
                    stranded.Add(Path.GetFileName(backups[i].Backup));
                }
            }

            if (stranded.Count == 0)
                throw;

            throw new ZipflareException(
                (e as ZipflareException)?.Code ?? ErrorCode.Failure,
                $"{e.Message} Previous volumes could not be restored and are kept as: '{string.Join("', '", stranded)}'.",
                e);
        }

        _closed = true;
        // The new set is in place: a leftover temporary is not a failure.
        backups.ForEach(b => TryDelete(b.Backup));
    }

    private void Discard()
    {
        if (_closed)
            return;

        // Nothing here may throw: it would hide the error that led here.
        _stream.Dispose();
        _stream.Temporaries.ForEach(TryDelete);
        _closed = true;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
