using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Games.SpaceRanger.Res.Compression;

/// <summary>
/// Decodes single-stream "ZL01" compressed payloads used by GAI per-frame compression
/// and some standalone files. Layout: 4 bytes magic "ZL01", 4 bytes uncompressed size,
/// then a standard RFC 1950 zlib stream.
/// </summary>
public static class Zl01Stream
{
    internal const uint Magic = 0x31304C5Au; // "ZL01"
    internal const int HeaderSize = 8;

    private const string FormatName = "zl01";

    /// <summary>
    /// Inflates a ZL01 payload under <see cref="DecodeLimits.Default"/>.
    /// </summary>
    /// <param name="input">The packed bytes: the magic "ZL01", the unpacked size and a zlib stream.</param>
    /// <returns>The unpacked bytes.</returns>
    /// <exception cref="ResFormatException">
    /// The header is cut short, the magic is not "ZL01", the header declares more bytes than one array holds, or the
    /// stream is corrupt or does not inflate to exactly the declared size.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">
    /// The declared size passes <see cref="DecodeLimits.MaxDecompressedBytes"/>.
    /// </exception>
    public static byte[] Decompress(ReadOnlySpan<byte> input) => Decompress(input, DecodeLimits.Default, CancellationToken.None);

    /// <summary>
    /// Inflates a ZL01 payload. The size the header declares is checked against
    /// <see cref="DecodeLimits.MaxDecompressedBytes"/> before anything is allocated for it, and the stream must
    /// inflate to exactly that size.
    /// </summary>
    /// <param name="input">The packed bytes: the magic "ZL01", the unpacked size and a zlib stream.</param>
    /// <param name="limits">The limits of the call; only <see cref="DecodeLimits.MaxDecompressedBytes"/> is read.</param>
    /// <param name="cancellationToken">Checked before anything is allocated and as the stream is read.</param>
    /// <returns>The unpacked bytes.</returns>
    /// <exception cref="ResFormatException">
    /// The header is cut short, the magic is not "ZL01", the header declares more bytes than one array holds, or the
    /// stream is corrupt or does not inflate to exactly the declared size.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">
    /// The declared size passes <see cref="DecodeLimits.MaxDecompressedBytes"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static byte[] Decompress(ReadOnlySpan<byte> input, DecodeLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();

        if (input.Length < HeaderSize)
            throw new ResFormatException(FormatName, 0, $"The zl01 header is cut short: {input.Length} of 8 bytes.");
        var magic = BinaryPrimitives.ReadUInt32LittleEndian(input);
        if (magic != Magic)
            throw new ResFormatException(FormatName, 0, $"The zl01 magic does not match: got {magic:X8}.");

        var declared = BinaryPrimitives.ReadUInt32LittleEndian(input[4..]);
        return TokenCheckedStream.InflateDeclared(
            input[HeaderSize..].ToArray(),
            0,
            declared,
            FormatName,
            limits,
            cancellationToken
        );
    }

    public static byte[] Compress(ReadOnlySpan<byte> input)
    {
        byte[] payload;
        using (var ms = new MemoryStream())
        {
            using (var zl = new ZLibStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                zl.Write(input);
            }
            payload = ms.ToArray();
        }

        byte[] result = new byte[HeaderSize + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(0, 4), Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4, 4), (uint)input.Length);
        payload.CopyTo(result, HeaderSize);
        return result;
    }
}
