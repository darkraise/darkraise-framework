// Origin: https://downloads.sourceforge.net/project/apngdis/2.9/apngdis-2.9-src.zip (apngdis.cpp, compose_frame)
// Version: 2.9, ported to C#.
// Licence: zlib License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Png;

// compose_frame's blend of one frame row onto the canvas row under it. apngdis works on 8-bit RGBA only; the same rule
// runs at the canvas's own depth (M = 255 or 65535) and channel count (gray-alpha blends its gray sample as a colour
// sample), in 64-bit integers so 16-bit products cannot overflow, with the same truncating divisions.
internal static class ApngCompositor
{
    // Rows hold `pixels` pixels of `channels` samples, alpha last; `wide` samples are 16-bit big-endian.
    public static void Blend(Span<byte> canvasRow, ReadOnlySpan<byte> frameRow, int pixels, int channels, bool wide, bool over)
    {
        int sampleBytes = wide ? 2 : 1;
        int pixelBytes = channels * sampleBytes;
        if (!over)
        {
            frameRow[..(pixels * pixelBytes)].CopyTo(canvasRow);
            return;
        }

        long max = wide ? 65535 : 255;
        int alpha = channels - 1;
        for (int at = 0, end = pixels * pixelBytes; at < end; at += pixelBytes)
        {
            long sa = Sample(frameRow, at, alpha, wide);
            if (sa == 0)
                continue;
            long da = Sample(canvasRow, at, alpha, wide);
            if (sa == max || da == 0)
            {
                frameRow.Slice(at, pixelBytes).CopyTo(canvasRow[at..]);
                continue;
            }
            long u = sa * max;
            long v = (max - sa) * da;
            long al = u + v;
            for (int c = 0; c < alpha; c++)
                Store(canvasRow, at, c, wide, ((Sample(frameRow, at, c, wide) * u) + (Sample(canvasRow, at, c, wide) * v)) / al);
            Store(canvasRow, at, alpha, wide, al / max);
        }
    }

    private static long Sample(ReadOnlySpan<byte> row, int pixel, int sample, bool wide) =>
        wide ? BinaryPrimitives.ReadUInt16BigEndian(row[(pixel + (2 * sample))..]) : row[pixel + sample];

    private static void Store(Span<byte> row, int pixel, int sample, bool wide, long value)
    {
        if (wide)
            BinaryPrimitives.WriteUInt16BigEndian(row[(pixel + (2 * sample))..], (ushort)value);
        else
            row[pixel + sample] = (byte)value;
    }
}
