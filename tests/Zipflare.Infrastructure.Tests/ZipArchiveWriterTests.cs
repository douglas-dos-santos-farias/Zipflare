using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using System.Text;
using Zipflare.Application.Ports;
using Zipflare.Domain;
using Zipflare.Infrastructure.Deflate;
using Zipflare.Infrastructure.Zip;

namespace Zipflare.Infrastructure.Tests;

public class ZipArchiveWriterTests
{
    private const int BlockSize = CompressionSettings.MinBlockSize;

    private static readonly DateTimeOffset Modified = new(new DateTime(2024, 5, 17, 13, 45, 30, DateTimeKind.Local));
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly DeflateBlockCodec _codec = new();
    private readonly FakeOutput _output = new();

    private static byte[] Data(int length)
    {
        var data = new byte[length];
        var random = new Random(length);
        for (var i = 0; i < length; i++)
            data[i] = (byte)random.Next('a', 'h');
        return data;
    }

    private static EntrySource File(string name, long size) => new(name, size, Modified, null, false);

    private async Task Add(ZipArchiveWriter writer, string name, byte[] data)
    {
        await writer.BeginEntryAsync(File(name, data.Length), Ct);
        for (var offset = 0; offset < data.Length; offset += BlockSize)
        {
            var block = data.AsMemory(offset, Math.Min(BlockSize, data.Length - offset));
            using var compressed = _codec.Compress(block, offset + block.Length == data.Length, 6);
            await writer.WriteBlockAsync(compressed.Memory, block.Length, Crc32.HashToUInt32(block.Span), Ct);
        }

        await writer.EndEntryAsync(Ct);
    }

    private ZipArchive Read() => new(new MemoryStream(_output.Bytes), ZipArchiveMode.Read);

    private static byte[] Content(ZipArchiveEntry entry)
    {
        var content = new MemoryStream();
        using var stream = entry.Open();
        stream.CopyTo(content);
        return content.ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1000)]
    [InlineData(BlockSize)]
    [InlineData(2 * BlockSize + 500)]
    public async Task Entry_RoundTrips(int length)
    {
        var data = Data(length);
        await using (var writer = new ZipArchiveWriter(_output, BlockSize))
        {
            await Add(writer, "file.bin", data);
            await writer.CompleteAsync(Ct);
        }

        using var archive = Read();
        var entry = Assert.Single(archive.Entries);
        Assert.Equal("file.bin", entry.FullName);
        Assert.Equal(length, entry.Length);
        Assert.Equal(Crc32.HashToUInt32(data), entry.Crc32);
        Assert.Equal(Modified.DateTime, entry.LastWriteTime.DateTime);
        Assert.Equal(data, Content(entry));
    }

    [Fact]
    public async Task EmptyFolder_AndNonAsciiName_RoundTrip()
    {
        var data = Data(100);
        await using (var writer = new ZipArchiveWriter(_output, BlockSize))
        {
            await writer.BeginEntryAsync(new EntrySource("pasta", 0, Modified, Convert.ToInt32("755", 8), true), Ct);
            await writer.EndEntryAsync(Ct);
            await Add(writer, "ação.txt", data);
            await writer.CompleteAsync(Ct);
        }

        using var archive = Read();
        Assert.Equal(["pasta/", "ação.txt"], archive.Entries.Select(e => e.FullName));
        Assert.Equal(0, archive.Entries[0].Length);
        Assert.Equal(Convert.ToInt32("40755", 8), archive.Entries[0].ExternalAttributes >>> 16);
        Assert.Equal(data, Content(archive.Entries[1]));
    }

    [Fact]
    public async Task Index_IsPresentOnlyForMultiBlockEntries()
    {
        await using (var writer = new ZipArchiveWriter(_output, BlockSize))
        {
            await Add(writer, "one", Data(BlockSize));
            await Add(writer, "three", Data(2 * BlockSize + 1));
            await Add(writer, "empty", []);
            await Add(writer, "two", Data(2 * BlockSize));
            await writer.CompleteAsync(Ct);
        }

        var entries = CentralDirectory(_output.Bytes);
        Assert.Null(entries["one"].Index);
        Assert.Null(entries["empty"].Index);
        foreach (var (name, blocks) in new[] { ("three", 3), ("two", 2) })
        {
            var (compressed, uncompressed, index) = entries[name];
            var (offset, length) = index!.Value;
            var parsed = BlockIndex.TryParse(_output.Bytes.AsSpan((int)offset, length), compressed, uncompressed);
            Assert.NotNull(parsed);
            Assert.Equal(BlockSize, parsed.BlockSize);
            Assert.Equal(blocks, parsed.CompressedSizes.Length);
        }

        // Indexes follow the last entry and end where the central directory starts.
        var (threeOffset, threeLength) = entries["three"].Index!.Value;
        var (twoOffset, twoLength) = entries["two"].Index!.Value;
        Assert.Equal(threeOffset + threeLength, twoOffset);
        Assert.Equal(twoOffset + twoLength, BinaryPrimitives.ReadUInt32LittleEndian(_output.Bytes.AsSpan(^6)));
    }

    [Fact]
    public async Task Writes70000Entries()
    {
        await using (var writer = new ZipArchiveWriter(_output, BlockSize))
        {
            for (var i = 0; i < 70_000; i++)
                await Add(writer, $"{i}", []);
            await writer.CompleteAsync(Ct);
        }

        using var archive = Read();
        Assert.Equal(70_000, archive.Entries.Count);
        Assert.Equal("69999", archive.Entries[^1].FullName);
    }

    [Theory]
    [InlineData(1970, 1980, 1, 1)]
    [InlineData(2200, 2107, 12, 31)]
    public async Task Pre1980Timestamp_IsClampedTo1980(int year, int expectedYear, int month, int day)
    {
        await using (var writer = new ZipArchiveWriter(_output, BlockSize))
        {
            var modified = new DateTimeOffset(new DateTime(year, 6, 15, 12, 0, 0, DateTimeKind.Local));
            await writer.BeginEntryAsync(new EntrySource("old", 0, modified, null, false), Ct);
            await writer.EndEntryAsync(Ct);
            await writer.CompleteAsync(Ct);
        }

        using var archive = Read();
        Assert.Equal(new DateTime(expectedYear, month, day), archive.Entries[0].LastWriteTime.Date);
    }

    [Fact]
    public async Task NeverSeeks()
    {
        var output = new FakeOutput(new ForwardOnlyStream());
        await using var writer = new ZipArchiveWriter(output, BlockSize);
        await Add(writer, "file", Data(3 * BlockSize));
        await writer.CompleteAsync(Ct);

        Assert.True(output.Committed);
    }

    /// <summary>The writer trusts the block lengths, so a 4 GiB entry needs no 4 GiB of data.</summary>
    [Fact]
    public async Task HugeEntry_UsesZip64()
    {
        const int blockLength = 1 << 30;
        await using (var writer = new ZipArchiveWriter(_output, blockLength))
        {
            await writer.BeginEntryAsync(File("huge", 4L * blockLength), Ct);
            for (var i = 0; i < 4; i++)
                await writer.WriteBlockAsync(new byte[10], blockLength, 0, Ct);
            await writer.EndEntryAsync(Ct);
            await writer.CompleteAsync(Ct);
        }

        using var archive = Read();
        Assert.Equal(4L * blockLength, archive.Entries[0].Length);
        Assert.Equal(40, archive.Entries[0].CompressedLength);

        // Local header: version 45, sizes deferred, zip64 extra; then a descriptor with 8-byte sizes.
        var zip = _output.Bytes.AsSpan();
        const int data = 30 + 4 + 20;
        Assert.Equal(45, BinaryPrimitives.ReadUInt16LittleEndian(zip[4..]));
        Assert.Equal(uint.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(zip[18..]));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(zip[34..]));
        Assert.Equal(40, BinaryPrimitives.ReadInt64LittleEndian(zip[(data + 40 + 8)..]));
        Assert.Equal(4L * blockLength, BinaryPrimitives.ReadInt64LittleEndian(zip[(data + 40 + 16)..]));
    }

    /// <summary>Level 1 grows incompressible data by several percent: just under 4 GiB must still fit.</summary>
    [Fact]
    public async Task IncompressibleEntry_JustUnder4GiB_UsesZip64()
    {
        const int block = 1 << 20;
        const int blocks = 4000;
        var compressed = new byte[block + block / 8]; // the worst case of fixed Huffman codes
        await using var writer = new ZipArchiveWriter(new FakeOutput(Stream.Null), block);
        await writer.BeginEntryAsync(File("random", (long)blocks * block), Ct);
        for (var i = 0; i < blocks; i++)
            await writer.WriteBlockAsync(compressed, block, 0, Ct);

        await writer.EndEntryAsync(Ct);
        await writer.CompleteAsync(Ct);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(11)]
    public async Task SizeChangedWhileReading_Fails(int declared)
    {
        await using var writer = new ZipArchiveWriter(_output, BlockSize);
        await writer.BeginEntryAsync(File("file", declared), Ct);
        await writer.WriteBlockAsync(new byte[5], 10, 0, Ct);

        var error = await Assert.ThrowsAsync<ZipflareException>(async () => await writer.EndEntryAsync(Ct));
        Assert.Equal(ErrorCode.Failure, error.Code);
    }

    [Fact]
    public async Task DisposeWithoutComplete_DoesNotCommit()
    {
        await using (var writer = new ZipArchiveWriter(_output, BlockSize))
            await Add(writer, "file", Data(10));

        Assert.False(_output.Committed);
        Assert.True(_output.Disposed);
    }

    [Fact]
    public async Task CompleteWithOpenEntry_DoesNotCommit()
    {
        await using var writer = new ZipArchiveWriter(_output, BlockSize);
        await writer.BeginEntryAsync(File("file", 1), Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await writer.CompleteAsync(Ct));
        Assert.False(_output.Committed);
    }

    [Theory]
    [InlineData(1)] // local header
    [InlineData(2)] // block
    [InlineData(3)] // data descriptor
    [InlineData(4)] // central directory
    [InlineData(5)] // end record
    [InlineData(6)] // flush
    public async Task FailedWrite_PoisonsTheWriter(int failingCall)
    {
        var output = new FakeOutput(new FailOnceStream(failingCall));
        await using var writer = new ZipArchiveWriter(output, BlockSize);
        async Task WriteAll()
        {
            await Add(writer, "file", Data(10));
            await writer.CompleteAsync(Ct);
        }

        await Assert.ThrowsAsync<IOException>(WriteAll);

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await writer.EndEntryAsync(Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await writer.BeginEntryAsync(File("next", 0), Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await writer.CompleteAsync(Ct));
        Assert.False(output.Committed);
    }

    [Fact]
    public async Task FailedCommit_IsNotRetried()
    {
        var output = new FakeOutput { FailCommit = true };
        await using var writer = new ZipArchiveWriter(output, BlockSize);
        await Assert.ThrowsAsync<IOException>(async () => await writer.CompleteAsync(Ct));
        output.FailCommit = false;

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await writer.CompleteAsync(Ct));
        Assert.False(output.Committed);
    }

    /// <summary>Throws on the given write or flush, once.</summary>
    private sealed class FailOnceStream(int failingCall) : MemoryStream
    {
        private int _calls;

        private void Count()
        {
            if (++_calls == failingCall)
                throw new IOException("disk full");
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Count();
            return base.WriteAsync(buffer, cancellationToken);
        }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            Count();
            return Task.CompletedTask;
        }
    }

    private static Dictionary<string, (long Compressed, long Uncompressed, (long Offset, int Length)? Index)> CentralDirectory(byte[] zip)
    {
        var result = new Dictionary<string, (long, long, (long, int)?)>();
        var position = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(zip.Length - 6));
        for (var i = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(zip.Length - 12)); i > 0; i--)
        {
            var header = zip.AsSpan(position);
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
            var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(header[30..]);
            var extra = header.Slice(46 + nameLength, extraLength);
            (long, int)? index = null;
            if (extraLength > 0)
            {
                Assert.Equal(17, extraLength);
                Assert.Equal(0x5A54, BinaryPrimitives.ReadUInt16LittleEndian(extra));
                Assert.Equal(13, BinaryPrimitives.ReadUInt16LittleEndian(extra[2..]));
                Assert.Equal(1, extra[4]);
                index = (BinaryPrimitives.ReadInt64LittleEndian(extra[5..]), BinaryPrimitives.ReadInt32LittleEndian(extra[13..]));
            }

            result.Add(
                Encoding.UTF8.GetString(header.Slice(46, nameLength)),
                (BinaryPrimitives.ReadUInt32LittleEndian(header[20..]), BinaryPrimitives.ReadUInt32LittleEndian(header[24..]), index));
            position += 46 + nameLength + extraLength;
        }

        return result;
    }

    private sealed class FakeOutput(Stream? stream = null) : IOutputFile
    {
        public Stream Stream { get; } = stream ?? new MemoryStream();
        public byte[] Bytes => ((MemoryStream)Stream).ToArray();
        public bool Committed { get; private set; }
        public bool Disposed { get; private set; }

        public bool FailCommit { get; set; }

        public void Commit(DateTimeOffset? modified, int? unixMode)
        {
            if (FailCommit)
                throw new IOException("rename failed");
            Committed = true;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ForwardOnlyStream : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override void Write(byte[] buffer, int offset, int count) { }
        public override void Flush() { }
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
