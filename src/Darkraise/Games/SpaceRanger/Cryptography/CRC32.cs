namespace Darkraise.Games.SpaceRanger.Cryptography;

/// <summary>
/// CRC-32 checksum calculator for Space Rangers data validation.
/// </summary>
public static class CRC32
{
    private const uint Polynomial = 0xEDB88320;
    private const int GF2Dim = 32;
    private static readonly uint[] Crc32Table = new uint[256];

    static CRC32()
    {
        for (uint i = 0; i < 256; i++)
        {
            var crc = i;
            for (var j = 0; j < 8; j++)
            {
                crc = (crc & 1) == 1 ? (crc >> 1) ^ Polynomial : crc >> 1;
            }
            Crc32Table[i] = crc;
        }
    }

    /// <summary>
    /// Computes the CRC-32 checksum for a byte array.
    /// </summary>
    public static uint Calculate(byte[] data)
    {
        var crc = 0xFFFFFFFF;
        foreach (var b in data)
        {
            crc = (crc >> 8) ^ Crc32Table[(crc ^ b) & 0xFF];
        }
        return crc ^ 0xFFFFFFFF;
    }

    /// <summary>
    /// Combines two CRC-32 values.
    /// </summary>
    public static uint Combine(uint crc1, uint crc2, long len2)
    {
        if (len2 == 0)
            return crc1;

        var odd = new uint[GF2Dim];
        var even = new uint[GF2Dim];

        odd[0] = Polynomial;
        uint row = 1;
        for (var n = 1; n < GF2Dim; n++)
        {
            odd[n] = row;
            row <<= 1;
        }

        // Two zero bits, then four, so the first square in the loop is the operator for one zero byte (zlib crc32_combine).
        GF2MatrixSquare(even, odd);
        GF2MatrixSquare(odd, even);

        do
        {
            GF2MatrixSquare(even, odd);
            if ((len2 & 1) == 1)
                crc1 = GF2MatrixTimes(even, crc1);
            len2 >>= 1;

            if (len2 == 0)
                break;

            GF2MatrixSquare(odd, even);
            if ((len2 & 1) == 1)
                crc1 = GF2MatrixTimes(odd, crc1);
            len2 >>= 1;
        } while (len2 != 0);

        return crc1 ^ crc2;
    }

    private static uint GF2MatrixTimes(uint[] mat, uint vec)
    {
        uint sum = 0;
        var idx = 0;
        while (vec != 0)
        {
            if ((vec & 1) == 1)
                sum ^= mat[idx];
            vec >>= 1;
            idx++;
        }
        return sum;
    }

    private static void GF2MatrixSquare(uint[] square, uint[] mat)
    {
        for (var n = 0; n < GF2Dim; n++)
        {
            square[n] = GF2MatrixTimes(mat, mat[n]);
        }
    }
}
