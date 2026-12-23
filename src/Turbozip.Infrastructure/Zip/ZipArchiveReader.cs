using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using System.Runtime.CompilerServices;
using System.Text;
using Turbozip.Application;
using Turbozip.Application.Ports;
using Turbozip.Domain;

namespace Turbozip.Infrastructure.Zip;

/// <summary>
/// Reads a ZIP through its central directory (APPNOTE.TXT). Nothing in the file is trusted: every offset,
/// size and count is checked against the file before it is used.
/// </summary>
public sealed class ZipArchiveReader : IArchiveReader
{
    // ponytail: the directory is read at once; 512 MiB is some five million entries.
    private const int MaxDirectorySize = 512 << 20;

    // Deflate cannot expand by more than this, which bounds what an entry may claim.
    private const int MaxDeflateRatio = 1032;

    private const int EndLength = 22;
    private const int LocatorLength = 20;
    private const int Zip64EndLength = 56;
    private const int CentralLength = 46;
    private const int LocalLength = 30;
    private const int IndexExtraLength = 13;
    private const ushort Zip64ExtraId = 0x0001;
    private const ushort AesExtraId = 0x9901;
    private const ushort UnicodePathExtraId = 0x7075;
    private const int AesMethod = 99;

    private static readonly Encoding Cp437 = CodePagesEncodingProvider.Instance.GetEncoding(437)!;

    // A new stream per use, so entries can be read concurrently.
    private readonly Func<Stream> _open;
    private readonly List<ArchiveEntry> _entries = [];

    // By reference: two entries of an archive may be equal in every visible field.
    private readonly Dictionary<ArchiveEntry, Location> _locations = new(ReferenceEqualityComparer.Instance);
    private long _directoryOffset;

    public ZipArchiveReader(Func<Stream> open)
    {
        _open = open;
        using var stream = open();
        ReadDirectory(stream);
        LocateData(stream);
    }

    public IReadOnlyList<ArchiveEntry> Entries => _entries;

    public async ValueTask<BlockIndex?> ReadIndexAsync(ArchiveEntry e, CancellationToken ct)
    {
        var location = _locations[e];
        if (e.Method != EntryMethod.Deflate || e.Encryption != EntryEncryption.None
            || location.IndexOffset < 0
            || location.IndexLength <= 0
            // No valid index is longer than one size per smallest block, plus header and checksum.
            || location.IndexLength > 17 + 4 * (e.Size / CompressionSettings.MinBlockSize + 1)
            || location.IndexOffset > _directoryOffset - location.IndexLength)
        {
            return null;
        }

        var stream = _open();
        await using (stream.ConfigureAwait(false))
        {
            var data = new byte[location.IndexLength];
            stream.Position = location.IndexOffset;
            return await stream.ReadAtLeastAsync(data, data.Length, false, ct).ConfigureAwait(false) == data.Length
                ? BlockIndex.TryParse(data, e.CompressedSize, e.Size)
                : null;
        }
    }

    public async IAsyncEnumerable<EncodedBlock> ReadBlocksAsync(
        ArchiveEntry e, BlockIndex index, [EnumeratorCancellation] CancellationToken ct)
    {
        var stream = _open();
        await using (stream.ConfigureAwait(false))
        {
            stream.Position = _locations[e].DataOffset;
            var remaining = e.Size;
            foreach (var size in index.CompressedSizes)
            {
                var data = PooledBuffer.Rent(size);
                try
                {
                    if (await stream.ReadAtLeastAsync(data.Memory, size, false, ct).ConfigureAwait(false) != size)
                        throw Corrupt("The archive is truncated.");
                }
                catch
                {
                    data.Dispose();
                    throw;
                }

                var length = (int)Math.Min(index.BlockSize, remaining);
                remaining -= length;
                yield return new EncodedBlock(data, length, null);
            }
        }
    }

    public Stream OpenEntry(ArchiveEntry e)
    {
        if (e.Encryption != EntryEncryption.None || e.Method is not (EntryMethod.Store or EntryMethod.Deflate))
            throw Unsupported($"'{e.Name}' cannot be read: encrypted or compressed with an unsupported method.");

        var stream = _open();
        try
        {
            var data = new Slice(stream, _locations[e].DataOffset, e.CompressedSize);
            return new EntryStream(
                e.Method == EntryMethod.Store ? data : new DeflateStream(data, CompressionMode.Decompress), data, e.Size);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>
    /// Finds where each entry's data starts and refuses entries that share bytes: a small archive could
    /// otherwise declare the same data many times over.
    /// </summary>
    private void LocateData(Stream stream)
    {
        // The data follows the local header, whose name and extra may differ in length from the central ones.
        Span<byte> header = stackalloc byte[LocalLength];
        long previousEnd = 0;
        foreach (var (entry, location) in _locations.OrderBy(pair => pair.Value.HeaderOffset))
        {
            if (location.HeaderOffset < previousEnd)
                throw Corrupt($"'{entry.Name}' overlaps another entry.");

            ReadAt(stream, location.HeaderOffset, header);
            if (U32(header) != 0x04034B50)
                throw Corrupt($"Bad local header of '{entry.Name}'.");

            location.DataOffset = location.HeaderOffset + LocalLength + U16(header[26..]) + U16(header[28..]);
            if (entry.CompressedSize > _directoryOffset - location.DataOffset)
                throw Corrupt($"'{entry.Name}' does not fit in the archive.");

            previousEnd = location.DataOffset + entry.CompressedSize;
        }
    }

    private void ReadDirectory(Stream stream)
    {
        var length = stream.Length;

        // The end record is last, followed only by a comment of up to 64 KiB.
        var tail = new byte[(int)Math.Min(length, EndLength + ushort.MaxValue)];
        ReadAt(stream, length - tail.Length, tail);
        var at = tail.Length - EndLength;
        while (at >= 0 && !(U32(tail.AsSpan(at)) == 0x06054B50 && U16(tail.AsSpan(at + 20)) <= tail.Length - at - EndLength))
            at--;
        if (at < 0)
            throw Corrupt("Not a ZIP archive: the end of central directory is missing.");

        var end = tail.AsSpan(at, EndLength);
        var endOffset = length - tail.Length + at;
        long disk = U16(end[4..]), directoryDisk = U16(end[6..]);
        long count = U16(end[10..]);
        long size = U32(end[12..]);
        long offset = U32(end[16..]);
        var limit = endOffset;

        if ((disk == ushort.MaxValue || count == ushort.MaxValue || size == uint.MaxValue || offset == uint.MaxValue)
            && endOffset >= LocatorLength)
        {
            Span<byte> locator = stackalloc byte[LocatorLength];
            ReadAt(stream, endOffset - LocatorLength, locator);
            if (U32(locator) == 0x07064B50)
            {
                limit = I64(locator[8..]);
                if (limit > endOffset - LocatorLength - Zip64EndLength)
                    throw Corrupt("Bad zip64 locator.");

                Span<byte> zip64 = stackalloc byte[Zip64EndLength];
                ReadAt(stream, limit, zip64);
                if (U32(zip64) != 0x06064B50)
                    throw Corrupt("Bad zip64 end of central directory.");

                disk = U32(zip64[16..]);
                directoryDisk = U32(zip64[20..]);
                count = I64(zip64[32..]);
                size = I64(zip64[40..]);
                offset = I64(zip64[48..]);
            }
        }

        if (disk != 0 || directoryDisk != 0)
            throw Unsupported("Multi-disk archives are not supported.");
        if (offset > limit || size > limit - offset || count > size / CentralLength)
            throw Corrupt("The central directory does not fit in the archive.");
        if (size > MaxDirectorySize)
            throw Unsupported("The central directory is too large.");

        _directoryOffset = offset;
        var directory = new byte[(int)size];
        ReadAt(stream, offset, directory);

        var rest = directory.AsSpan();
        for (long i = 0; i < count; i++)
            rest = rest[ReadEntry(rest)..];
        if (!rest.IsEmpty)
            throw Corrupt("The central directory has more data than entries.");
    }

    /// <returns>The length of the central header.</returns>
    private int ReadEntry(ReadOnlySpan<byte> header)
    {
        if (header.Length < CentralLength || U32(header) != 0x02014B50)
            throw Corrupt("Bad central directory header.");

        int nameLength = U16(header[28..]), extraLength = U16(header[30..]), commentLength = U16(header[32..]);
        var total = CentralLength + nameLength + extraLength + commentLength;
        if (total > header.Length)
            throw Corrupt("Truncated central directory.");

        var flags = U16(header[8..]);
        int method = U16(header[10..]);
        var rawName = header.Slice(CentralLength, nameLength);
        var name = ((flags & ZipRecords.Utf8Flag) != 0 ? Encoding.UTF8 : Cp437).GetString(rawName);
        long compressed = U32(header[20..]);
        long size = U32(header[24..]);
        long offset = U32(header[42..]);
        long indexOffset = -1;
        var indexLength = 0;
        // Bit 0 is encryption, bit 6 the "strong" kind.
        var encryption = (flags & 0x41) != 0 ? EntryEncryption.ZipCrypto : EntryEncryption.None;

        for (var extra = header.Slice(CentralLength + nameLength, extraLength); extra.Length >= 4;)
        {
            var id = U16(extra);
            int fieldLength = U16(extra[2..]);
            if (fieldLength > extra.Length - 4)
                break; // some tools pad the extra area with garbage

            var field = extra.Slice(4, fieldLength);
            if (id == Zip64ExtraId)
            {
                // Holds only the values that did not fit, in this order.
                if (size == uint.MaxValue)
                    size = Next(ref field);
                if (compressed == uint.MaxValue)
                    compressed = Next(ref field);
                if (offset == uint.MaxValue)
                    offset = Next(ref field);
            }
            else if (id == ZipRecords.IndexExtraId && field.Length == IndexExtraLength && field[0] == 1)
            {
                indexOffset = BinaryPrimitives.ReadInt64LittleEndian(field[1..]);
                indexLength = BinaryPrimitives.ReadInt32LittleEndian(field[9..]);
            }
            else if (id == AesExtraId && method == AesMethod && field.Length >= 7)
            {
                encryption = EntryEncryption.Aes256;
                method = U16(field[5..]);
            }

            // 7-Zip writes names in the OEM code page, which need not be 437, and the real one here.
            else if (id == UnicodePathExtraId && (flags & ZipRecords.Utf8Flag) == 0
                && field.Length > 5 && field[0] == 1 && U32(field[1..]) == Crc32.HashToUInt32(rawName))
            {
                name = Encoding.UTF8.GetString(field[5..]);
            }

            extra = extra[(4 + fieldLength)..];
        }

        if (offset >= _directoryOffset || compressed > _directoryOffset - offset)
            throw Corrupt($"'{name}' does not fit in the archive.");

        if (encryption == EntryEncryption.None
            && ((method == (int)EntryMethod.Store && size != compressed)
                || (method == (int)EntryMethod.Deflate && size / MaxDeflateRatio > compressed)))
        {
            throw Corrupt($"'{name}' declares an impossible size.");
        }

        // Upper bits of the external attributes are a Unix mode only when made on Unix (3) or macOS (19).
        var mode = header[5] is 3 or 19 ? (int)(U32(header[38..]) >> 16) : 0;

        var entry = new ArchiveEntry(
            name,
            size,
            compressed,
            U32(header[16..]),
            FromDos(U32(header[12..])),
            mode == 0 ? null : mode,
            name.EndsWith('/') || name.EndsWith('\\'),
            (EntryMethod)method,
            encryption);
        _entries.Add(entry);
        _locations.Add(entry, new Location(offset, indexOffset, indexLength));
        return total;

        static long Next(ref ReadOnlySpan<byte> field)
        {
            if (field.Length < 8)
                throw Corrupt("Truncated zip64 extra field.");

            var value = I64(field);
            field = field[8..];
            return value;
        }
    }

    /// <summary>Local time, as written; impossible dates become the first one the format has.</summary>
    private static DateTimeOffset FromDos(uint value)
    {
        int year = 1980 + (int)(value >> 25), month = (int)(value >> 21) & 15, day = (int)(value >> 16) & 31;
        int hour = (int)(value >> 11) & 31, minute = (int)(value >> 5) & 63, second = (int)(value & 31) * 2;
        var valid = month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month)
            && hour < 24 && minute < 60 && second < 60;
        return new DateTimeOffset(
            valid ? new DateTime(year, month, day, hour, minute, second) : new DateTime(1980, 1, 1));
    }

    private static void ReadAt(Stream stream, long offset, Span<byte> buffer)
    {
        if (offset < 0 || offset > stream.Length - buffer.Length)
            throw Corrupt("The archive is truncated.");

        stream.Position = offset;
        stream.ReadExactly(buffer);
    }

    private static ushort U16(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);

    private static uint U32(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt32LittleEndian(data);

    /// <summary>A 64-bit size or offset; one beyond <see cref="long"/> cannot be real.</summary>
    private static long I64(ReadOnlySpan<byte> data) =>
        BinaryPrimitives.ReadInt64LittleEndian(data) is >= 0 and var value ? value : throw Corrupt("Value out of range.");

    private static TurbozipException Corrupt(string message, Exception? inner = null) =>
        new(ErrorCode.CorruptArchive, message, inner);

    private static TurbozipException Unsupported(string message) => new(ErrorCode.UnsupportedFeature, message);

    private sealed record Location(long HeaderOffset, long IndexOffset, int IndexLength)
    {
        public long DataOffset { get; set; }
    }

    private abstract class ReadOnlyStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// The compressed bytes of one entry. The last one is only handed out alone: DeflateStream reads ahead,
    /// but asks for nothing more once the data ends, so <see cref="Position"/> reaching the end proves that
    /// nothing follows it.
    /// </summary>
    private sealed class Slice : ReadOnlyStream
    {
        private readonly Stream _inner;
        private readonly long _length;
        private long _position;

        public Slice(Stream inner, long start, long length)
        {
            (_inner, _length) = (inner, length);
            inner.Position = start;
        }

        public override long Length => _length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override int Read(Span<byte> buffer)
        {
            var left = _length - _position;
            var wanted = (int)Math.Min(buffer.Length, left > 1 ? left - 1 : left);
            if (wanted == 0)
                return 0;

            var read = _inner.Read(buffer[..wanted]);
            if (read == 0)
                throw Corrupt("The archive is truncated.");

            _position += read;
            return read;
        }

        protected override void Dispose(bool disposing) => _inner.Dispose();
    }

    /// <summary>Holds the content to the declared size, and the compressed data to being used up.</summary>
    private sealed class EntryStream(Stream content, Slice data, long size) : ReadOnlyStream
    {
        private long _remaining = size;

        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty)
                return 0;

            try
            {
                if (_remaining == 0)
                {
                    if (content.ReadByte() != -1)
                        throw Corrupt("Entry is larger than declared.");
                    if (data.Position != data.Length)
                        throw Corrupt("Entry has data after the end of its compressed stream.");
                    return 0;
                }

                var read = content.Read(buffer[..(int)Math.Min(buffer.Length, _remaining)]);
                if (read == 0)
                    throw Corrupt("Entry is shorter than declared.");

                _remaining -= read;
                return read;
            }
            catch (InvalidDataException e)
            {
                throw Corrupt("Entry is not valid deflate data.", e);
            }
        }

        protected override void Dispose(bool disposing)
        {
            content.Dispose();
            data.Dispose();
        }
    }
}
