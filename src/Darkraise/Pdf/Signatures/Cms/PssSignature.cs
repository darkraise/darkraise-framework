using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Darkraise.Pdf.Signatures.Cms;

/// <summary>Checks RSA-PSS signatures whose salt is not as long as the digest, which .NET does not (RFC 8017, 9.1.2).</summary>
internal static class PssSignature
{
    private const int MostModulusBytes = 2048,
        MostExponentBytes = 8;

    internal static bool Verify(
        RSAParameters key,
        ReadOnlySpan<byte> digest,
        HashAlgorithmName name,
        int saltLength,
        ReadOnlySpan<byte> signature
    )
    {
        var modulus = new BigInteger(key.Modulus, isUnsigned: true, isBigEndian: true);
        var value = new BigInteger(signature, isUnsigned: true, isBigEndian: true);
        // Longer ones only take time.
        if (
            key.Modulus!.Length > MostModulusBytes
            || key.Exponent!.Length > MostExponentBytes
            || value >= modulus
            || modulus.IsZero
        )
            return false;
        int bits = (int)modulus.GetBitLength() - 1,
            length = (bits + 7) / 8;
        if (saltLength > length - digest.Length - 2)
            return false;
        BigInteger opened = BigInteger.ModPow(value, new BigInteger(key.Exponent, isUnsigned: true, isBigEndian: true), modulus);
        byte[] written = opened.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (written.Length > length)
            return false;
        byte[] message = new byte[length];
        written.CopyTo(message, length - written.Length);

        int size = length - digest.Length - 1,
            unused = (8 * length) - bits;
        Span<byte> data = message.AsSpan(0, size);
        ReadOnlySpan<byte> hash = message.AsSpan(size, digest.Length);
        if (message[^1] != 0xBC || (data[0] & ~(0xFF >> unused)) != 0)
            return false;
        Unmask(data, hash, name);
        data[0] &= (byte)(0xFF >> unused);
        int start = size - saltLength - 1;
        if (data[..start].ContainsAnyExcept((byte)0) || data[start] != 1)
            return false;
        byte[] expected = CryptographicOperations.HashData(name, (byte[])[.. new byte[8], .. digest, .. data[(start + 1)..]]);
        return CryptographicOperations.FixedTimeEquals(expected, hash);
    }

    private static void Unmask(Span<byte> data, ReadOnlySpan<byte> seed, HashAlgorithmName name)
    {
        byte[] block = [.. seed, 0, 0, 0, 0];
        for (int at = 0, count = 0; at < data.Length; count++)
        {
            BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(seed.Length), count);
            foreach (byte one in CryptographicOperations.HashData(name, block))
            {
                if (at == data.Length)
                    break;
                data[at++] ^= one;
            }
        }
    }
}
