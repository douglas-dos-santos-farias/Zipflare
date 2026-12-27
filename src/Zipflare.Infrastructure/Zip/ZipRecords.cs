using Zipflare.Infrastructure.Crypto;

namespace Zipflare.Infrastructure.Zip;

/// <summary>What the writer remembers about an entry until the central directory.</summary>
internal sealed class ZipEntryRecord
{
    public required byte[] Name { get; init; }

    /// <summary>How the data is compressed, also when the headers say AES.</summary>
    public required ushort Method { get; init; }

    public required bool Encrypted { get; init; }
    public required ushort Flags { get; init; }
    public required uint DosDateTime { get; init; }
    public required uint ExternalAttributes { get; init; }
    public required bool Unix { get; init; }

    /// <summary>Declared up front: the local header and data descriptor use 64-bit sizes.</summary>
    public required bool Zip64 { get; init; }

    public required long Offset { get; init; }
    public uint Crc32 { get; set; }
    public long CompressedSize { get; set; }
    public long Size { get; set; }
    public long IndexOffset { get; set; }
    public int IndexLength { get; set; }
}

/// <summary>Byte layout of the ZIP records (APPNOTE.TXT), little-endian.</summary>
internal static class ZipRecords
{
    public const ushort EncryptedFlag = 1;
    public const ushort DataDescriptorFlag = 1 << 3;
    public const ushort Utf8Flag = 1 << 11;
    public const ushort IndexExtraId = 0x5A54;

    private const ushort Zip64ExtraId = 0x0001;
    private const ushort Version = 20;
    private const ushort Zip64Version = 45;
    private const ushort AesVersion = 51;
    private const int AesExtraLength = 11;
    private const byte UnixHost = 3;

    public static byte[] LocalHeader(ZipEntryRecord e) => Build(w =>
    {
        w.Write(0x04034B50u);
        w.Write(e.Encrypted ? AesVersion : e.Zip64 ? Zip64Version : Version);
        w.Write(e.Flags);
        w.Write(e.Encrypted ? WinZipAes.Method : e.Method);
        w.Write(e.DosDateTime);
        w.Write(0u); // CRC and sizes come in the data descriptor; entries without one are empty,
        w.Write(e.Zip64 ? uint.MaxValue : (uint)e.CompressedSize); // bar the salt and MAC of an encrypted one.
        w.Write(e.Zip64 ? uint.MaxValue : 0u);
        w.Write((ushort)e.Name.Length);
        w.Write((ushort)((e.Zip64 ? 20 : 0) + (e.Encrypted ? AesExtraLength : 0)));
        w.Write(e.Name);
        if (e.Zip64)
        {
            w.Write(Zip64ExtraId);
            w.Write((ushort)16);
            w.Write(0L);
            w.Write(0L);
        }

        if (e.Encrypted)
            WriteAesExtra(w, e);
    });

    public static byte[] DataDescriptor(ZipEntryRecord e) => Build(w =>
    {
        w.Write(0x08074B50u);
        w.Write(e.Encrypted ? 0 : e.Crc32);
        if (e.Zip64)
        {
            w.Write(e.CompressedSize);
            w.Write(e.Size);
        }
        else
        {
            w.Write(checked((uint)e.CompressedSize));
            w.Write(checked((uint)e.Size));
        }
    });

    public static byte[] CentralHeader(ZipEntryRecord e)
    {
        // Only the values that do not fit go to the zip64 extra, in this order.
        long[] large = [.. new[] { e.Size, e.CompressedSize, e.Offset }.Where(v => v >= uint.MaxValue)];
        var version = e.Encrypted ? AesVersion : e.Zip64 || large.Length > 0 ? Zip64Version : Version;
        var extraLength = (large.Length > 0 ? 4 + 8 * large.Length : 0) + (e.IndexLength > 0 ? 17 : 0)
            + (e.Encrypted ? AesExtraLength : 0);

        return Build(w =>
        {
            w.Write(0x02014B50u);
            w.Write((byte)Zip64Version);
            w.Write(e.Unix ? UnixHost : (byte)0);
            w.Write(version);
            w.Write(e.Flags);
            w.Write(e.Encrypted ? WinZipAes.Method : e.Method);
            w.Write(e.DosDateTime);
            w.Write(e.Encrypted ? 0 : e.Crc32); // AE-2: the MAC stands for the CRC, which would leak content.
            w.Write(Cap(e.CompressedSize));
            w.Write(Cap(e.Size));
            w.Write((ushort)e.Name.Length);
            w.Write((ushort)extraLength);
            w.Write((ushort)0); // comment length
            w.Write((ushort)0); // disk number
            w.Write((ushort)0); // internal attributes
            w.Write(e.ExternalAttributes);
            w.Write(Cap(e.Offset));
            w.Write(e.Name);
            if (large.Length > 0)
            {
                w.Write(Zip64ExtraId);
                w.Write((ushort)(8 * large.Length));
                foreach (var value in large)
                    w.Write(value);
            }

            if (e.IndexLength > 0)
            {
                w.Write(IndexExtraId);
                w.Write((ushort)13);
                w.Write((byte)1); // version
                w.Write(e.IndexOffset);
                w.Write(e.IndexLength);
            }

            if (e.Encrypted)
                WriteAesExtra(w, e);
        });
    }

    /// <summary>End of central directory, preceded by the zip64 record and locator when a value does not fit.</summary>
    public static byte[] End(long entries, long directoryOffset, long directorySize) => Build(w =>
    {
        if (entries >= ushort.MaxValue || directoryOffset >= uint.MaxValue || directorySize >= uint.MaxValue)
        {
            w.Write(0x06064B50u);
            w.Write(44L); // size of the rest of this record
            w.Write(Zip64Version);
            w.Write(Zip64Version);
            w.Write(0u); // this disk
            w.Write(0u); // disk of the central directory
            w.Write(entries);
            w.Write(entries);
            w.Write(directorySize);
            w.Write(directoryOffset);

            w.Write(0x07064B50u);
            w.Write(0u);
            w.Write(directoryOffset + directorySize); // where the zip64 record starts
            w.Write(1u); // number of disks
        }

        w.Write(0x06054B50u);
        w.Write((ushort)0);
        w.Write((ushort)0);
        w.Write((ushort)Math.Min(entries, ushort.MaxValue));
        w.Write((ushort)Math.Min(entries, ushort.MaxValue));
        w.Write(Cap(directorySize));
        w.Write(Cap(directoryOffset));
        w.Write((ushort)0); // comment length
    });

    private static void WriteAesExtra(BinaryWriter w, ZipEntryRecord e)
    {
        w.Write(WinZipAes.ExtraId);
        w.Write((ushort)7);
        w.Write((ushort)2); // AE-2
        w.Write("AE"u8);
        w.Write((byte)3); // AES-256
        w.Write(e.Method);
    }

    private static uint Cap(long value) => (uint)Math.Min(value, uint.MaxValue);

    // BinaryWriter is always little-endian.
    private static byte[] Build(Action<BinaryWriter> write)
    {
        var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        write(writer);
        writer.Flush();
        return buffer.ToArray();
    }
}
