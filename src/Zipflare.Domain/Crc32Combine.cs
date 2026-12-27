namespace Zipflare.Domain;

/// <summary>Port of zlib's crc32_combine: advances the first CRC over the second block using GF(2) matrices.</summary>
public static class Crc32Combine
{
    private const uint Polynomial = 0xEDB88320;

    public static uint Combine(uint first, uint second, long secondLength)
    {
        if (secondLength <= 0)
        {
            return first;
        }

        Span<uint> even = stackalloc uint[32];
        Span<uint> odd = stackalloc uint[32];

        // Operator for one zero bit.
        odd[0] = Polynomial;
        for (var n = 1; n < 32; n++)
        {
            odd[n] = 1u << (n - 1);
        }

        Square(even, odd); // two zero bits
        Square(odd, even); // four zero bits

        // Apply secondLength zero bytes to the first CRC; the first squaring yields the operator for one byte.
        do
        {
            Square(even, odd);
            if ((secondLength & 1) != 0)
            {
                first = Times(even, first);
            }

            secondLength >>= 1;
            if (secondLength == 0)
            {
                break;
            }

            Square(odd, even);
            if ((secondLength & 1) != 0)
            {
                first = Times(odd, first);
            }

            secondLength >>= 1;
        }
        while (secondLength != 0);

        return first ^ second;
    }

    private static uint Times(ReadOnlySpan<uint> matrix, uint vector)
    {
        uint sum = 0;
        for (var i = 0; vector != 0; i++, vector >>= 1)
        {
            if ((vector & 1) != 0)
            {
                sum ^= matrix[i];
            }
        }

        return sum;
    }

    private static void Square(Span<uint> square, ReadOnlySpan<uint> matrix)
    {
        for (var n = 0; n < 32; n++)
        {
            square[n] = Times(matrix, matrix[n]);
        }
    }
}
