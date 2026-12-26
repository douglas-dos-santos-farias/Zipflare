using System.Text;
using Zipflare.Domain;

namespace Zipflare.Infrastructure.Crypto;

/// <summary>
/// Traditional PKWARE encryption (APPNOTE.TXT 6.1), for reading only: it is weak, and never written.
/// The entry's data is a 12-byte header, then the compressed bytes, all encrypted.
/// </summary>
public sealed class ZipCryptoStream : Stream
{
    public const int HeaderLength = 12;

    private static readonly uint[] Table = CrcTable();

    private readonly Stream _inner;
    private uint _key0 = 0x12345678, _key1 = 0x23456789, _key2 = 0x34567890;

    private ZipCryptoStream(Stream inner, ReadOnlySpan<byte> password)
    {
        _inner = inner;
        foreach (var b in password)
            Update(b);
    }

    /// <summary>
    /// Decrypts <paramref name="header"/> and returns what decrypts the bytes that follow it, read from
    /// <paramref name="data"/>. Null when its last byte is not <paramref name="checkByte"/>: the password is wrong.
    /// About one wrong password in 256 gets through, so only the CRC of the content settles it.
    /// </summary>
    public static ZipCryptoStream? TryOpen(Stream data, string password, Span<byte> header, byte checkByte)
    {
        byte[] bytes;
        try
        {
            // ponytail: UTF-8 only. Tools that used a local code page for an accented password will not match.
            bytes = new UTF8Encoding(false, true).GetBytes(password);
        }
        catch (EncoderFallbackException)
        {
            // Not kept as the inner exception: its message quotes part of the password.
            throw new ZipflareException(ErrorCode.Usage, "The password is not valid text.");
        }

        var stream = new ZipCryptoStream(data, bytes);
        stream.Decrypt(header);
        return header[^1] == checkByte ? stream : null;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var read = _inner.Read(buffer);
        Decrypt(buffer[..read]);
        return read;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _inner.Dispose();
    }

    private void Decrypt(Span<byte> data)
    {
        for (var i = 0; i < data.Length; i++)
        {
            var t = (ushort)(_key2 | 2);
            data[i] ^= (byte)((t * (t ^ 1)) >> 8);
            Update(data[i]);
        }
    }

    private void Update(byte plain)
    {
        _key0 = Table[(byte)(_key0 ^ plain)] ^ (_key0 >> 8);
        _key1 = (_key1 + (byte)_key0) * 134775813 + 1;
        _key2 = Table[(byte)(_key2 ^ (_key1 >> 24))] ^ (_key2 >> 8);
    }

    /// <summary>The CRC-32 step without the final inversion, which the cipher uses and the BCL does not expose.</summary>
    private static uint[] CrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var crc = i;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            table[i] = crc;
        }

        return table;
    }
}
