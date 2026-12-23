using System.IO.Compression;

namespace Turbozip.Infrastructure.Zip;

/// <summary>
/// The BCL inflates Deflate64 only from inside its own <see cref="ZipArchive"/>. Each entry is shown to it as an
/// archive of that entry alone, built around the bytes where they are: it never parses the real directory, and
/// works from whatever offset the reader has already checked, in one file or in volumes.
/// </summary>
internal static class Deflate64Reader
{
    /// <summary>Takes ownership of <paramref name="archive"/>: disposing the result's owner disposes it.</summary>
    /// <param name="size">The most to inflate: the BCL silently stops there.</param>
    public static (Stream Content, IDisposable Owner) Open(Stream archive, long dataOffset, long compressedSize, long size)
    {
        var zip = new ZipArchive(Wrap(archive, dataOffset, compressedSize, size), ZipArchiveMode.Read);
        try
        {
            return (zip.Entries[0].Open(), zip);
        }
        catch
        {
            zip.Dispose();
            throw;
        }
    }

    private static Spliced Wrap(Stream archive, long dataOffset, long compressedSize, long size)
    {
        const ushort version = 45, method = 9;
        const int localLength = 31; // 30 plus the name

        var head = new MemoryStream();
        var w = new BinaryWriter(head);
        w.Write(0x04034B50u);
        w.Write(version);
        w.Write((ushort)0); // flags
        w.Write(method);
        w.Write(0u); // time and date
        w.Write(0u); // CRC: the caller checks it
        w.Write(0u); // sizes: the central header's count
        w.Write(0u);
        w.Write((ushort)1);
        w.Write((ushort)0);
        w.Write((byte)'a');

        // Always zip64, so that no size needs a case of its own.
        var tail = new MemoryStream();
        w = new BinaryWriter(tail);
        w.Write(0x02014B50u);
        w.Write(version);
        w.Write(version);
        w.Write((ushort)0);
        w.Write(method);
        w.Write(0u);
        w.Write(0u);
        w.Write(uint.MaxValue);
        w.Write(uint.MaxValue);
        w.Write((ushort)1); // name
        w.Write((ushort)20); // extra
        w.Write((ushort)0); // comment
        w.Write((ushort)0); // disk
        w.Write((ushort)0);
        w.Write(0u);
        w.Write(0u); // offset of the local header
        w.Write((byte)'a');
        w.Write((ushort)1);
        w.Write((ushort)16);
        w.Write(size);
        w.Write(compressedSize);
        var directoryLength = tail.Length;
        var directory = localLength + compressedSize;

        w.Write(0x06064B50u); // zip64 end
        w.Write(44L);
        w.Write(version);
        w.Write(version);
        w.Write(0u);
        w.Write(0u);
        w.Write(1L);
        w.Write(1L);
        w.Write(directoryLength);
        w.Write(directory);
        w.Write(0x07064B50u); // locator
        w.Write(0u);
        w.Write(directory + directoryLength);
        w.Write(1u);
        w.Write(0x06054B50u);
        w.Write(0u); // disks
        w.Write(uint.MaxValue); // entry counts
        w.Write(uint.MaxValue); // directory length
        w.Write(uint.MaxValue); // directory offset
        w.Write((ushort)0);

        return new Spliced(head.ToArray(), archive, dataOffset, compressedSize, tail.ToArray());
    }

    /// <summary><c>head</c>, then <c>length</c> bytes of <c>inner</c> from <c>start</c>, then <c>tail</c>.</summary>
    private sealed class Spliced(byte[] head, Stream inner, long start, long length, byte[] tail) : Stream
    {
        private long _position;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => head.Length + length + tail.Length;

        public override long Position
        {
            get => _position;
            set
            {
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                _position = value;
            }
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = offset + origin switch
        {
            SeekOrigin.Begin => 0,
            SeekOrigin.Current => _position,
            _ => Length,
        };

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int read;
            var inData = _position - head.Length;
            if (inData < 0)
            {
                read = Copy(head.AsSpan((int)_position), buffer);
            }
            else if (inData < length)
            {
                inner.Position = start + inData;
                read = inner.Read(buffer[..(int)Math.Min(buffer.Length, length - inData)]);
            }
            else
            {
                read = Copy(tail.AsSpan((int)Math.Min(inData - length, tail.Length)), buffer);
            }

            _position += read;
            return read;

            static int Copy(ReadOnlySpan<byte> from, Span<byte> to)
            {
                var count = Math.Min(from.Length, to.Length);
                from[..count].CopyTo(to);
                return count;
            }
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
        }
    }
}
