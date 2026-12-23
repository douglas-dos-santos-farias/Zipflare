using System.IO.Compression;
using System.Runtime.InteropServices;
using Turbozip.Application;
using Turbozip.Application.Ports;
using Turbozip.Domain;

namespace Turbozip.Infrastructure.Deflate;

public sealed class DeflateBlockCodec : IBlockCodec
{
    // An empty final block, for streams where DeflateStream writes nothing at all.
    private static ReadOnlySpan<byte> EmptyFinalBlock => [0x03, 0x00];

    public PooledBuffer Compress(ReadOnlyMemory<byte> input, bool isLast, int level)
    {
        using var output = new PooledStream(input.Length + 128);
        var deflate = new DeflateStream(output, new ZLibCompressionOptions { CompressionLevel = level }, leaveOpen: true);
        int length;
        using (deflate)
        {
            deflate.Write(input.Span);
            deflate.Flush();
            // A non-final block is what was written up to here: Dispose appends the final marker.
            length = output.Written;
        }

        if (isLast)
        {
            if (output.Written == 0)
                output.Write(EmptyFinalBlock);
            length = output.Written;
        }

        return output.Detach(length);
    }

    public PooledBuffer Decompress(ReadOnlyMemory<byte> input, int uncompressedLength)
    {
        if (!MemoryMarshal.TryGetArray(input, out var segment))
            segment = input.ToArray();

        var output = PooledBuffer.Rent(uncompressedLength);
        try
        {
            using var deflate = new DeflateStream(
                new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false),
                CompressionMode.Decompress);
            var read = deflate.ReadAtLeast(output.Memory.Span, uncompressedLength, throwOnEndOfStream: false);
            if (read != uncompressedLength || deflate.ReadByte() != -1)
                throw Corrupt("Block does not have the declared size.");
            return output;
        }
        catch (InvalidDataException e)
        {
            output.Dispose();
            throw Corrupt("Block is not valid deflate data.", e);
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    private static TurbozipException Corrupt(string message, Exception? inner = null) =>
        new(ErrorCode.CorruptArchive, message, inner);

    /// <summary>Write-only stream over a pooled buffer that grows as needed.</summary>
    private sealed class PooledStream(int capacity) : Stream
    {
        private PooledBuffer? _buffer = PooledBuffer.Rent(capacity);

        public int Written { get; private set; }

        public PooledBuffer Detach(int length)
        {
            var buffer = _buffer!;
            _buffer = null;
            buffer.Trim(length);
            return buffer;
        }

        public override void Write(ReadOnlySpan<byte> data)
        {
            var needed = checked(Written + data.Length);
            if (needed > _buffer!.Length)
            {
                var larger = PooledBuffer.Rent(Math.Max(needed, checked(_buffer.Length * 2)));
                _buffer.Memory.Span[..Written].CopyTo(larger.Memory.Span);
                _buffer.Dispose();
                _buffer = larger;
            }

            data.CopyTo(_buffer.Memory.Span[Written..]);
            Written = needed;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Flush() { }

        protected override void Dispose(bool disposing)
        {
            _buffer?.Dispose();
            _buffer = null;
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
