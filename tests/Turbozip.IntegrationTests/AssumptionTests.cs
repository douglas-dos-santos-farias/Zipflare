using System.Buffers.Binary;
using System.IO.Compression;

namespace Turbozip.IntegrationTests;

/// <summary>Format assumptions the design depends on. If one fails, revisit the design.</summary>
public class AssumptionTests
{
    [Fact]
    public void FlushedChunks_AreIndependentAndConcatenable()
    {
        const int size = 100_000;
        var original = new byte[3 * size];
        var random = new Random(1);
        for (var i = 0; i < original.Length; i++)
            original[i] = (byte)random.Next('a', 'h'); // compressible, not trivially so

        var chunks = Enumerable.Range(0, 3)
            .Select(i => Compress(original.AsSpan(i * size, size), final: i == 2))
            .ToArray();

        for (var i = 0; i < chunks.Length; i++)
        {
            if (i < 2)
                Assert.Equal(new byte[] { 0x00, 0x00, 0xFF, 0xFF }, chunks[i][^4..]);
            Assert.Equal(original.AsSpan(i * size, size).ToArray(), Decompress(chunks[i]));
        }

        Assert.Equal(original, Decompress(chunks.SelectMany(c => c).ToArray()));
    }

    [Fact]
    public void SevenZip_AcceptsGapBeforeCentralDirectory()
    {
        const int gap = 4096;
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in new[] { "a.txt", "b.txt" })
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(new string(name[0], 1000));
            }
        }

        // No archive comment, so the end of central directory record is the last 22 bytes.
        var zip = stream.ToArray();
        var directoryOffset = BinaryPrimitives.ReadInt32LittleEndian(zip.AsSpan(zip.Length - 6));
        byte[] gapped = [.. zip[..directoryOffset], .. new byte[gap], .. zip[directoryOffset..]];
        BinaryPrimitives.WriteInt32LittleEndian(gapped.AsSpan(gapped.Length - 6), directoryOffset + gap);

        using var temp = new TempDir();
        var (exitCode, output) = SevenZip.Run("t", temp.File("gap.zip", gapped));

        Assert.True(exitCode == 0, output);
        Assert.DoesNotContain("Warning", output, StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] Compress(ReadOnlySpan<byte> data, bool final)
    {
        var output = new MemoryStream();
        var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true);
        deflate.Write(data);
        deflate.Flush();
        // A non-final chunk is taken before Dispose, which would append the final block.
        var flushed = final ? null : output.ToArray();
        deflate.Dispose();
        return flushed ?? output.ToArray();
    }

    private static byte[] Decompress(byte[] compressed)
    {
        var output = new MemoryStream();
        using var deflate = new DeflateStream(new MemoryStream(compressed), CompressionMode.Decompress);
        deflate.CopyTo(output);
        return output.ToArray();
    }
}
