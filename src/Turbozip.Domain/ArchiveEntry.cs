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
    Aes256,
}

public enum OverwritePolicy
{
    Fail,
    Overwrite,
    Skip,
}

public record ArchiveEntry(
    string Name,
    long Size,
    long CompressedSize,
    uint Crc32,
    DateTimeOffset Modified,
    int? UnixMode,
    bool IsDirectory,
    EntryMethod Method,
    EntryEncryption Encryption);
