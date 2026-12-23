namespace Turbozip.Domain;

public enum EntryMethod
{
    Store = 0,
    Deflate = 8,
    Deflate64 = 9,
}

public enum EntryEncryption
{
    None,
    ZipCrypto,

    /// <summary>WinZip AES. Archives from other tools may use 128 or 192-bit keys, read all the same.</summary>
    Aes256,

    /// <summary>PKWARE strong encryption and whatever else cannot be read.</summary>
    Unsupported,
}

public enum OverwritePolicy
{
    Fail,
    Overwrite,
    Skip,
}

/// <param name="HasCrc">False when the format stores no CRC and authenticates the data instead (AE-2).</param>
public record ArchiveEntry(
    string Name,
    long Size,
    long CompressedSize,
    uint Crc32,
    DateTimeOffset Modified,
    int? UnixMode,
    bool IsDirectory,
    EntryMethod Method,
    EntryEncryption Encryption,
    bool HasCrc = true)
{
    public bool HasSupportedEncryption => Encryption != EntryEncryption.Unsupported;

    /// <summary>Deflate64 is read only without encryption.</summary>
    public bool HasSupportedMethod => Method is EntryMethod.Store or EntryMethod.Deflate
        || (Method == EntryMethod.Deflate64 && Encryption == EntryEncryption.None);
}
