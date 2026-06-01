using System.Security.Cryptography;
using System.Text;
using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Helpers;

namespace Darkraise.Games.SpaceRanger.Cryptography;

/// <summary>
/// Encryption and decryption for Space Rangers DAT files.
/// </summary>
public static class DatCryptor
{
    public const uint SignKey1 = 0xC83FCBF3;
    public const uint SignKey2 = 0x7DB6C99D;

    public static readonly SupportedFormats[] AllFormats =
    [
        SupportedFormats.HDMain,
        SupportedFormats.HDCache,
        SupportedFormats.ReloadMain,
        SupportedFormats.ReloadCache,
        SupportedFormats.SR1,
    ];

    public static readonly SupportedFormats[] CacheFormats = [SupportedFormats.HDCache, SupportedFormats.ReloadCache];

    /// <summary>
    /// Generates a random encryption key.
    /// </summary>
    public static int GenKey() => RandomNumberGenerator.GetInt32(int.MaxValue);

    /// <summary>
    /// Computes the next key in the encryption sequence.
    /// </summary>
    public static int GetNextKey(int key)
    {
        var k = key % 0x1F31D * 0x41A7 - key / 0x1F31D * 0xB14;
        if (k < 1)
            k += 0x7FFFFFFF;
        return k;
    }

    /// <summary>
    /// Gets the signature bytes for data.
    /// </summary>
    public static byte[] GetSign(byte[] data)
    {
        uint d0_3 = (uint)data.Length ^ SignKey1 ^ SignKey2;
        var tmp = BitEndianConverter.GetBytes(CRC32.Calculate(data) ^ SignKey2, true);
        var newData = ByteArrayHelpers.Concat(tmp, data);
        var d4_7 = CRC32.Calculate(newData) ^ SignKey1;
        return [.. BitEndianConverter.GetBytes(d0_3, true), .. BitEndianConverter.GetBytes(d4_7, true)];
    }

    /// <summary>
    /// Checks if data is signed.
    /// </summary>
    public static bool IsSigned(byte[] data)
    {
        if (data.Length < 8)
            return false;
        var check = ByteArrayHelpers.TakeLeft(data, 8);
        var sign = GetSign(ByteArrayHelpers.SkipLeft(data, 8));
        return check.SequenceEqual(sign);
    }

    /// <summary>
    /// Signs data if not already signed.
    /// </summary>
    public static byte[] SignData(byte[] data)
    {
        if (!IsSigned(data))
            return ByteArrayHelpers.Concat(GetSign(data), data);
        return data;
    }

    /// <summary>
    /// Removes signature from data.
    /// </summary>
    public static byte[] UnsignData(byte[] data)
    {
        if (IsSigned(data))
            return ByteArrayHelpers.SkipLeft(data, 8);
        return data;
    }

    /// <summary>
    /// Decrypts data in place.
    /// </summary>
    public static void Decrypt(ref byte[] rawBufferWithoutHeader, int seed, int encryptKey)
    {
        var k = seed ^ encryptKey;
        for (var i = 0; i < rawBufferWithoutHeader.Length; i++)
        {
            k = GetNextKey(k);
            rawBufferWithoutHeader[i] = (byte)(rawBufferWithoutHeader[i] ^ ((k - 1) & 0xFF));
        }
    }

    /// <summary>
    /// Decrypts data with format-specific key.
    /// </summary>
    public static void Decrypt(ref byte[] rawBufferWithoutHeader, int seed, SupportedFormats format) =>
        Decrypt(ref rawBufferWithoutHeader, seed, (int)format);

    /// <summary>
    /// Attempts to decrypt data by trying all known formats.
    /// </summary>
    public static SupportedFormats? TryDecrypt(byte[] rawBuffer, out byte[] result)
    {
        result = [];
        if (rawBuffer.Length < 16)
            return null;

        using var ms = new MemoryStream(rawBuffer);
        using var reader = new BinaryReader(ms);

        if (IsSigned(rawBuffer))
            reader.ReadBytes(8);

        var crc = reader.ReadUInt32();
        var seed = reader.ReadInt32();
        var zl01Buffer = reader.ReadBytes(4);

        foreach (var format in AllFormats)
        {
            var keyValue = (int)format;
            if (!IsZl01(zl01Buffer, seed, keyValue))
                continue;

            ms.Seek(-4, SeekOrigin.Current);
            result = reader.ReadBytes((int)(ms.Length - ms.Position));
            Decrypt(ref result, seed, keyValue);

            var computedCrc = CRC32.Calculate(result);
            if (crc != computedCrc)
                continue;

            return format;
        }
        return null;
    }

    /// <summary>
    /// Guesses the format of encrypted data without fully decrypting.
    /// </summary>
    public static SupportedFormats? GuessFormat(byte[] rawBuffer)
    {
        if (rawBuffer.Length < 16)
            return null;

        using var ms = new MemoryStream(rawBuffer);
        using var reader = new BinaryReader(ms);

        if (IsSigned(rawBuffer))
            reader.ReadBytes(8);

        reader.ReadUInt32(); // crc
        var seed = reader.ReadInt32();
        var zl01Buffer = reader.ReadBytes(4);

        foreach (var format in AllFormats)
        {
            if (IsZl01(zl01Buffer, seed, (int)format))
                return format;
        }
        return null;
    }

    /// <summary>
    /// Checks if decrypted buffer starts with ZL01 signature.
    /// </summary>
    public static bool IsZl01(byte[] data, int key, int encryptKey)
    {
        var k = key ^ encryptKey;
        var zlBuffer = data.Select(b =>
            {
                k = GetNextKey(k);
                return (byte)(b ^ ((k - 1) & 0xFF));
            })
            .ToArray();
        return BitConverter.ToUInt32(zlBuffer, 0) == Zlib.ZL01Signature;
    }

    /// <summary>
    /// Encrypts data with seed and key.
    /// </summary>
    public static byte[] Encrypt(byte[] data, int seed, int key)
    {
        var crc = CRC32.Calculate(data);
        var ciphered = seed ^ key;
        var k = seed;
        var result = new byte[data.Length];

        for (var i = 0; i < data.Length; i++)
        {
            k = GetNextKey(k);
            result[i] = (byte)(data[i] ^ ((k - 1) & 0xFF));
        }

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        writer.Write(crc);
        writer.Write(ciphered);
        writer.Write(result);
        return ms.ToArray();
    }

    /// <summary>
    /// Encrypts data for a specific format.
    /// </summary>
    public static byte[] Encrypt(byte[] data, SupportedFormats format)
    {
        var seed = format switch
        {
            SupportedFormats.SR1 => (int)DefaultSeeds.SR1,
            SupportedFormats.ReloadMain => (int)DefaultSeeds.ReloadMain,
            SupportedFormats.ReloadCache => (int)DefaultSeeds.ReloadCache,
            SupportedFormats.HDMain => (int)DefaultSeeds.HDMain,
            SupportedFormats.HDCache => (int)DefaultSeeds.HDCache,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
        };
        return Encrypt(data, seed, (int)format);
    }
}
