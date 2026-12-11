using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Games.SpaceRanger.Res.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Games.SpaceRanger.Cryptography;

/// <summary>
/// Zlib compression/decompression for Space Rangers data files.
/// </summary>
public static class Zlib
{
    public const uint ZL01Signature = 0x31304c5a;
    public const uint ZL02Signature = 0x32304c5a;

    /// <summary>
    /// Unpacks ZL01/ZL02 compressed data under <see cref="DecodeLimits.Default"/>.
    /// </summary>
    /// <param name="src">The packed bytes: a four-byte signature, the unpacked size and a zlib stream.</param>
    /// <returns>The unpacked bytes, or null when <paramref name="src"/> does not start with a ZL01 or ZL02 signature.</returns>
    /// <exception cref="ResFormatException">
    /// The header is cut short, declares more bytes than one array holds, or the stream is corrupt or does not inflate
    /// to exactly the declared size.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">
    /// The declared size passes <see cref="DecodeLimits.MaxDecompressedBytes"/>.
    /// </exception>
    public static byte[]? UnpackZL(byte[] src) => UnpackZL(src, DecodeLimits.Default, CancellationToken.None);

    /// <summary>
    /// Unpacks ZL01/ZL02 compressed data. The size the header declares is checked against
    /// <see cref="DecodeLimits.MaxDecompressedBytes"/> before anything is allocated for it, and the stream must
    /// inflate to exactly that size.
    /// </summary>
    /// <param name="src">The packed bytes: a four-byte signature, the unpacked size and a zlib stream.</param>
    /// <param name="limits">The limits of the call; only <see cref="DecodeLimits.MaxDecompressedBytes"/> is read.</param>
    /// <param name="cancellationToken">Checked before anything is allocated and as the stream is read.</param>
    /// <returns>The unpacked bytes, or null when <paramref name="src"/> does not start with a ZL01 or ZL02 signature.</returns>
    /// <exception cref="ResFormatException">
    /// The header is cut short, declares more bytes than one array holds, or the stream is corrupt or does not inflate
    /// to exactly the declared size.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">
    /// The declared size passes <see cref="DecodeLimits.MaxDecompressedBytes"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static byte[]? UnpackZL(byte[] src, DecodeLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();

        if (src.Length < 4)
            return null;
        var signature = BinaryPrimitives.ReadUInt32LittleEndian(src);
        if (signature != ZL02Signature && signature != ZL01Signature)
            return null;

        var zl02 = signature == ZL02Signature;
        var formatName = zl02 ? "zl02" : "zl01";
        if (src.Length < 8)
            throw new ResFormatException(formatName, 4, $"The {formatName} header is cut short: {src.Length} of 8 bytes.");

        var size = src.AsSpan(4, 4);
        var declared = zl02 ? BinaryPrimitives.ReadUInt32BigEndian(size) : BinaryPrimitives.ReadUInt32LittleEndian(size);
        return TokenCheckedStream.InflateDeclared(src, 8, declared, formatName, limits, cancellationToken);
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
