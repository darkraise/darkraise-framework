using System.IO.Compression;

namespace Darkraise.Games.SpaceRanger.Cryptography;

/// <summary>
/// Zlib compression/decompression for Space Rangers data files.
/// </summary>
public static class Zlib
{
    public const uint ZL01Signature = 0x31304c5a;
    public const uint ZL02Signature = 0x32304c5a;

    /// <summary>
    /// Unpacks ZL01/ZL02 compressed data.
    /// </summary>
    public static byte[]? UnpackZL(byte[] src)
    {
        var sig = BitConverter.ToUInt32(src, 0);
        if (sig != ZL02Signature && sig != ZL01Signature)
            return null;

        using var compressedStream = new MemoryStream(src, 8, src.Length - 8);
        using var decompressedStream = new MemoryStream();
        using (var zlibStream = new ZLibStream(compressedStream, CompressionMode.Decompress))
        {
            zlibStream.CopyTo(decompressedStream);
        }
        return decompressedStream.ToArray();
    }

    /// <summary>
    /// Packs data using ZL01 format.
    /// </summary>
    public static byte[] PackZL01(byte[] src)
    {
        using var sourceStream = new MemoryStream(src);
        using var compressedStream = new MemoryStream();
        using var zlibStream = new ZLibStream(compressedStream, CompressionLevel.SmallestSize);

        sourceStream.CopyTo(zlibStream);
        zlibStream.Close();
        var output = compressedStream.ToArray();

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        writer.Write(BitConverter.GetBytes(ZL01Signature));
        writer.Write((uint)src.Length);
        writer.Write(output);
        return ms.ToArray();
    }

    /// <summary>
    /// Packs data using ZL02 format.
    /// </summary>
    public static byte[] PackZL02(byte[] src)
    {
        using var compressedStream = new MemoryStream();
        using (var zlibStream = new ZLibStream(compressedStream, CompressionLevel.Optimal, true))
        {
            zlibStream.Write(src, 0, src.Length);
        }

        var compressed = compressedStream.ToArray();
        var sigArr = BitConverter.GetBytes(ZL02Signature);
        var sizeArr = BitConverter.GetBytes((uint)src.Length);
        Array.Reverse(sizeArr);

        var result = new byte[sigArr.Length + sizeArr.Length + compressed.Length];
        Array.Copy(sigArr, 0, result, 0, sigArr.Length);
        Array.Copy(sizeArr, 0, result, sigArr.Length, sizeArr.Length);
        Array.Copy(compressed, 0, result, sigArr.Length + sizeArr.Length, compressed.Length);
        return result;
    }
}
