using System.Text;
using Turbozip.Application.Ports;
using Turbozip.Domain;

namespace Turbozip.Infrastructure.Zip;

/// <summary>
/// Writes a ZIP forward only: entries, then the block indexes, then the central directory.
/// The indexes sit outside any entry, so streaming readers stop cleanly before them.
/// </summary>
public sealed class ZipArchiveWriter(IOutputFile output, int blockSize) : IArchiveWriter
{
    // Leaves room for deflate to expand an incompressible entry and still fit 32 bits.
    private const long Zip64Threshold = 0xFF000000;

    private readonly List<ZipEntryRecord> _entries = [];

    // ponytail: 4 bytes per block stay in memory until CompleteAsync (800 KiB for 200 GiB at 1 MiB blocks).
    private readonly List<(ZipEntryRecord Entry, int[] Sizes)> _indexes = [];
    private readonly List<int> _blocks = [];

    private ZipEntryRecord? _current;
    private long _declaredSize;
    private long _position;
    private bool _completed;

    // After a failed write the stream holds an unknown part of the data, so nothing more can be added or committed.
    private bool _failed;

    public async ValueTask BeginEntryAsync(EntrySource e, CancellationToken ct)
    {
        ThrowIfFailed();
        if (_completed || _current is not null)
            throw new InvalidOperationException("The previous entry or the archive is already finished or still open.");

        var name = e.IsDirectory && !e.Name.EndsWith('/') ? e.Name + '/' : e.Name;
        var encoded = Encoding.UTF8.GetBytes(name);
        if (encoded.Length > ushort.MaxValue)
            throw new TurbozipException(ErrorCode.Failure, $"Entry name is too long: '{name}'.");

        // Empty entries are stored with everything known up front: streaming readers reject descriptors on them.
        var empty = e.IsDirectory || e.Size == 0;
        var type = e.IsDirectory ? 0x4000 : 0x8000;
        var mode = e.UnixMode is { } unix ? (uint)((unix & 0xFFF) | type) << 16 : 0;

        _current = new ZipEntryRecord
        {
            Name = encoded,
            Method = (ushort)(empty ? EntryMethod.Store : EntryMethod.Deflate),
            Flags = (ushort)(ZipRecords.Utf8Flag | (empty ? 0 : ZipRecords.DataDescriptorFlag)),
            DosDateTime = DosDateTime.From(e.Modified),
            ExternalAttributes = mode | (e.IsDirectory ? 0x10u : 0),
            Unix = e.UnixMode is not null,
            Zip64 = !empty && e.Size >= Zip64Threshold,
            Offset = _position,
        };
        _declaredSize = e.IsDirectory ? 0 : e.Size;
        _blocks.Clear();

        await WriteAsync(ZipRecords.LocalHeader(_current), ct).ConfigureAwait(false);
    }

    public async ValueTask WriteBlockAsync(ReadOnlyMemory<byte> compressed, int uncompressedLength, uint crc32, CancellationToken ct)
    {
        var entry = Current();
        entry.Crc32 = Crc32Combine.Combine(entry.Crc32, crc32, uncompressedLength);
        entry.Size += uncompressedLength;

        // A stored entry is empty; an empty deflate block sent for it is dropped.
        if (entry.Method == (ushort)EntryMethod.Store)
            return;

        entry.CompressedSize += compressed.Length;
        _blocks.Add(compressed.Length);
        await WriteAsync(compressed, ct).ConfigureAwait(false);
    }

    public async ValueTask EndEntryAsync(CancellationToken ct)
    {
        var entry = Current();

        // The zip64 decision was made on the declared size, and a file changing under us is not a valid copy.
        if (entry.Size != _declaredSize)
        {
            throw new TurbozipException(
                ErrorCode.Failure,
                $"'{Encoding.UTF8.GetString(entry.Name)}' changed size while being read: expected {_declaredSize} bytes, got {entry.Size}.");
        }

        if (entry.Method != (ushort)EntryMethod.Store)
            await WriteAsync(ZipRecords.DataDescriptor(entry), ct).ConfigureAwait(false);

        if (_blocks.Count > 1)
            _indexes.Add((entry, [.. _blocks]));

        _entries.Add(entry);
        _current = null;
    }

    public async ValueTask CompleteAsync(CancellationToken ct)
    {
        ThrowIfFailed();
        if (_completed || _current is not null)
            throw new InvalidOperationException("The archive is already finished or an entry is still open.");

        foreach (var (entry, sizes) in _indexes)
        {
            var index = new BlockIndex(blockSize, sizes).Serialize();
            entry.IndexOffset = _position;
            entry.IndexLength = index.Length;
            await WriteAsync(index, ct).ConfigureAwait(false);
        }

        var directoryOffset = _position;
        foreach (var entry in _entries)
            await WriteAsync(ZipRecords.CentralHeader(entry), ct).ConfigureAwait(false);

        await WriteAsync(ZipRecords.End(_entries.Count, directoryOffset, _position - directoryOffset), ct).ConfigureAwait(false);
        try
        {
            await output.Stream.FlushAsync(ct).ConfigureAwait(false);
            output.Commit(null, null);
        }
        catch
        {
            _failed = true;
            throw;
        }

        _completed = true;
    }

    public ValueTask DisposeAsync() => output.DisposeAsync();

    private ZipEntryRecord Current()
    {
        ThrowIfFailed();
        return _current ?? throw new InvalidOperationException("No entry is open.");
    }

    private void ThrowIfFailed()
    {
        if (_failed)
            throw new InvalidOperationException("A previous write failed; the archive cannot be completed.");
    }

    private async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        try
        {
            await output.Stream.WriteAsync(data, ct).ConfigureAwait(false);
        }
        catch
        {
            _failed = true;
            throw;
        }

        _position += data.Length;
    }
}
