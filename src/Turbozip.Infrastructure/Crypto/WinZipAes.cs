using System.Security.Cryptography;
using System.Text;
using Turbozip.Domain;

namespace Turbozip.Infrastructure.Crypto;

/// <summary>
/// WinZip AES: the entry's data is salt, password verifier, ciphertext and the first 10 bytes of the
/// HMAC-SHA1 of the ciphertext. Its method is 99, and the extra field 0x9901 holds the real one.
/// </summary>
public static class WinZipAes
{
    public const ushort Method = 99;
    public const ushort ExtraId = 0x9901;
    public const int SaltLength = 16; // AES-256, the only strength written
    public const int VerifierLength = 2;
    public const int MacLength = 10;
    private const int MaxWritableLength = 99; // 7-Zip rejects longer ones as wrong

    /// <summary>The key strength follows from the salt: 8, 12 or 16 bytes for AES-128, 192 or 256.</summary>
    public static (byte[] EncryptionKey, byte[] MacKey, byte[] Verifier) Derive(string password, ReadOnlySpan<byte> salt)
    {
        var length = salt.Length * 2;
        byte[] keys;
        try
        {
            keys = Rfc2898DeriveBytes.Pbkdf2(password, salt, 1000, HashAlgorithmName.SHA1, 2 * length + VerifierLength);
        }
        catch (EncoderFallbackException)
        {
            // Not kept as the inner exception: its message quotes part of the password.
            throw new TurbozipException(ErrorCode.Usage, "The password is not valid text.");
        }

        return (keys[..length], keys[length..(2 * length)], keys[(2 * length)..]);
    }

    /// <summary>For writing: 7-Zip cannot open an archive whose password goes beyond printable ASCII.</summary>
    public static void EnsureWritable(string? password)
    {
        EnsureNotEmpty(password);
        if (password.AsSpan().ContainsAnyExceptInRange(' ', '~'))
        {
            throw new TurbozipException(
                ErrorCode.Usage, "The password may only have printable ASCII characters: other tools could not open the archive.");
        }

        if (password?.Length > MaxWritableLength)
        {
            throw new TurbozipException(
                ErrorCode.Usage,
                $"The password may have at most {MaxWritableLength} characters: other tools could not open the archive.");
        }
    }

    public static void EnsureNotEmpty(string? password)
    {
        if (password?.Length == 0)
            throw new TurbozipException(ErrorCode.Usage, "The password cannot be empty.");
    }
}
