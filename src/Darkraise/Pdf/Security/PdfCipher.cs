using System.Security.Cryptography;

namespace Darkraise.Pdf.Security;

internal enum PdfCipherKind
{
    None,
    Rc4,
    Aes,
}

/// <summary>Decrypts and encrypts the strings or the data of one object; without a key it asks for the password.</summary>
internal sealed class PdfCipher(PdfCipherKind kind, byte[]? key)
{
    private const int BlockSize = 16;

    internal byte[] Encrypt(ReadOnlySpan<byte> data)
    {
        if (key is null)
            throw new PdfPasswordException(false);
        if (kind == PdfCipherKind.Rc4)
        {
            byte[] changed = data.ToArray();
            Rc4.Apply(key, changed);
            return changed;
        }

        using Aes aes = Aes.Create();
        aes.Key = key;
        byte[] first = RandomNumberGenerator.GetBytes(BlockSize);
        return [.. first, .. aes.EncryptCbc(data, first)];
    }

    internal byte[] Decrypt(byte[] data)
    {
        if (key is null)
            throw new PdfPasswordException(false);
        if (kind == PdfCipherKind.Rc4)
        {
            Rc4.Apply(key, data);
            return data;
        }

        // A block to begin with, then the data, the last block filled up with the number of bytes that fill it.
        int length = data.Length / BlockSize * BlockSize;
        if (length < 2 * BlockSize)
            return [];
        using Aes aes = Aes.Create();
        aes.Key = key;
        byte[] plain = aes.DecryptCbc(data.AsSpan(BlockSize, length - BlockSize), data.AsSpan(0, BlockSize), PaddingMode.None);
        int filling = plain[^1];
        return filling is > 0 and <= BlockSize ? plain[..^filling] : plain;
    }
}
