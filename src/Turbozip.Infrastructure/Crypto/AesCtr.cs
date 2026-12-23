using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Turbozip.Infrastructure.Crypto;

/// <summary>
/// AES in counter mode as WinZip defines it: a 16-byte little-endian counter that starts at 1. Encrypts and
/// decrypts alike, from any offset, and is safe to use from several threads.
/// </summary>
public sealed class AesCtr(byte[] key)
{
    private const int BlockLength = 16;
    private const int BatchLength = 256 * BlockLength;

    public void Transform(Span<byte> data, long streamOffset)
    {
        // One per call: the class makes no promise about sharing an instance between threads.
        using var aes = Aes.Create();
        aes.Key = key;

        Span<byte> counters = stackalloc byte[BatchLength];
        Span<byte> keystream = stackalloc byte[BatchLength];
        counters.Clear();
        var block = streamOffset / BlockLength;
        var skip = (int)(streamOffset % BlockLength);
        while (!data.IsEmpty)
        {
            var length = Math.Min(data.Length, BatchLength - skip);
            var used = (skip + length + BlockLength - 1) / BlockLength * BlockLength;
            for (var at = 0; at < used; at += BlockLength)
                BinaryPrimitives.WriteInt64LittleEndian(counters[at..], ++block);

            aes.EncryptEcb(counters[..used], keystream, PaddingMode.None);
            Xor(data[..length], keystream.Slice(skip, length));
            data = data[length..];
            skip = 0;
        }
    }

    private static void Xor(Span<byte> data, ReadOnlySpan<byte> keystream)
    {
        var vectors = MemoryMarshal.Cast<byte, Vector<byte>>(data);
        var keys = MemoryMarshal.Cast<byte, Vector<byte>>(keystream);
        for (var i = 0; i < vectors.Length; i++)
            vectors[i] ^= keys[i];
        for (var i = vectors.Length * Vector<byte>.Count; i < data.Length; i++)
            data[i] ^= keystream[i];
    }
}
