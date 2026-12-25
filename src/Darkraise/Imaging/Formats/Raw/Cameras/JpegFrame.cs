// Origin: https://dechifro.org/dcraw/dcraw.c (ljpeg_start, parse_tiff_ifd)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>What the frame header of a JPEG stream says, for the directories of a TIFF that leave it to the stream.</summary>
/// <param name="IsLossless">Whether the stream is lossless, as sensors' samples are, and not a picture to show.</param>
/// <param name="Width">The samples of a stored row.</param>
/// <param name="Height">The stored rows.</param>
/// <param name="Bits">The bits of a sample.</param>
/// <param name="Samples">The samples of a unit: the components, and what the first one has beyond one.</param>
internal readonly record struct JpegFrame(bool IsLossless, int Width, int Height, int Bits, int Samples)
{
    private const int MaxSegments = 64;
    private const int StartOfScan = 0xDA;

    /// <summary>Reads the header segments up to the frame's; null when the range starts no JPEG stream or none is among them.</summary>
    public static JpegFrame? Read(IByteSource source, long offset, long length)
    {
        Span<byte> header = stackalloc byte[12];
        if (offset < 0 || offset >= source.Length)
            return null;

        long end = offset + Math.Min(length, source.Length - offset);
        if (end - offset < 2 || source.ReadAt(offset, header[..2]) < 2 || header[0] != 0xFF || header[1] != 0xD8)
            return null;

        long at = offset + 2;
        for (int segment = 0; segment < MaxSegments && end - at >= header.Length; segment++)
        {
            if (source.ReadAt(at, header) < header.Length || header[0] != 0xFF || header[1] == StartOfScan)
                return null;
            if (IsFrame(header[1]))
                return Of(header);

            at += 2 + BinaryPrimitives.ReadUInt16BigEndian(header[2..]);
        }

        return null;
    }

    // SOF0 to SOF15 without DHT, JPG and DAC, which lie among them.
    private static bool IsFrame(byte marker) => marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC);

    private static JpegFrame? Of(ReadOnlySpan<byte> header)
    {
        const byte Lossless = 0xC3;
        bool isLossless = header[1] == Lossless;
        int height = BinaryPrimitives.ReadUInt16BigEndian(header[5..]);
        int width = BinaryPrimitives.ReadUInt16BigEndian(header[7..]);
        int extra = isLossless ? (header[11] >> 4) * (header[11] & 15) - 1 & 3 : 0;
        int samples = header[9] + extra;
        if (width == 0 || height == 0 || samples == 0)
            return null;

        if (extra == 0 && samples % 2 == 0)
            width *= samples;
        if (width > 4 * height && samples % 2 == 0)
        {
            width /= 2;
            height *= 2;
        }

        return new JpegFrame(isLossless, width, height, header[4], samples);
    }
}
