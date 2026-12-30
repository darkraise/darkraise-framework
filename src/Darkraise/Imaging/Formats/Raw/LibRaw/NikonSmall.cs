// Origin: https://www.libraw.org LibRaw/src/decoders/decoders_libraw.cpp (nikon_load_sraw) and utils/open.cpp (open_datastream)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

/// <summary>
/// Nikon's small raw: luma of 12 bits for each pixel and two chromas for each pair, developed by the camera, which come back
/// as red, green and blue with the camera's tone curve undone.
/// </summary>
internal static class NikonSmall
{
    private const int Channels = 3;
    private const int CurveSteps = 3072;

    private static readonly ushort[] s_curve = CreateCurve();

    /// <summary>Fills the frame, its rows on the context's workers.</summary>
    /// <exception cref="MalformedFileException">The rows are not whole pairs, or the stream is too short.</exception>
    /// <exception cref="ImageLimitExceededException">The samples take more than MaxInputBytes.</exception>
    public static void Decode(IByteSource source, RawStream stream, RawFrame frame, RawDecodeContext context)
    {
        if (frame.Channels != Channels || frame.Width % 2 != 0)
            throw new MalformedFileException($"A Nikon small raw {frame.Width} pixels wide is not whole pairs of pixels.");

        int rowBytes = frame.Width * Channels;
        long stored = (long)rowBytes * frame.Height;
        if (stored > stream.Length)
        {
            throw new MalformedFileException(
                $"The Nikon small raw {frame.Width}x{frame.Height} has {stream.Length} bytes of the {stored} of its samples."
            );
        }

        if (stored > context.Limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The raw samples take {stored} bytes; a decode may read {context.Limits.MaxInputBytes}."
            );
        }

        BufferedRows.Run(
            frame,
            rowBytes * BufferedRows.RowsPerBand,
            context,
            (buffer, first, end) =>
            {
                Span<byte> bytes = buffer.AsSpan(0, rowBytes * (end - first));
                if (source.ReadAt(stream.Offset + (long)rowBytes * first, bytes) != bytes.Length)
                    throw new MalformedFileException("The Nikon file ends before its samples do.");
                for (int y = first; y < end; y++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    DecodeRow(bytes.Slice((y - first) * rowBytes, rowBytes), frame.Row(y));
                }
            }
        );
    }

    // The second pixel of a pair has the mean of its neighbours' chromas, at the right end those of its own pair.
    private static void DecodeRow(ReadOnlySpan<byte> bytes, Span<ushort> row)
    {
        const int PairBytes = 6;
        (int blueness, int redness) = Chroma(bytes);
        for (int at = 0; at < bytes.Length; at += PairBytes)
        {
            int next = at + PairBytes < bytes.Length ? at + PairBytes : at;
            (int nextBlueness, int nextRedness) = Chroma(bytes[next..]);
            int first = bytes[at] | (bytes[at + 1] & 0xF) << 8;
            int second = bytes[at + 1] >> 4 | bytes[at + 2] << 4;
            Develop(first, blueness, redness, row.Slice(at, Channels));
            Develop(second, (blueness + nextBlueness) / 2, (redness + nextRedness) / 2, row.Slice(at + Channels, Channels));
            (blueness, redness) = (nextBlueness, nextRedness);
        }
    }

    private static (int Blueness, int Redness) Chroma(ReadOnlySpan<byte> pair) =>
        (pair[3] | (pair[4] & 0xF) << 8, pair[4] >> 4 | pair[5] << 4);

    private static void Develop(int stored, int blueness, int redness, Span<ushort> pixel)
    {
        const float White = 2549;
        const float Neutral = 0.5f;
        float luma = Math.Min(stored / White, 1);
        float blue = Chroma(blueness);
        float red = Chroma(redness);

        // The brightest pixels have no colour.
        if (luma > 0.803f)
            blue = red = Neutral;
        pixel[0] = Sample(luma + 1.40200f * (red - Neutral));
        pixel[1] = Sample(luma - 0.34414f * (blue - Neutral) - 0.71414f * (red - Neutral));
        pixel[2] = Sample(luma + 1.77200f * (blue - Neutral));

        static float Chroma(int stored) => (stored - 1280) / 1536f;

        static ushort Sample(float value) => s_curve[(int)(Math.Clamp(value, 0, 1) * CurveSteps)];
    }

    private static ushort[] CreateCurve()
    {
        const double White = 16383;
        ushort[] curve = new ushort[CurveSteps + 1];
        for (int i = 0; i < curve.Length; i++)
        {
            double x = i / (double)CurveSteps;
            double exponent =
                5.79342238397656E-02 * x
                - 3.28163551282665 * x * x
                + 8.43136004842678 * x * x * x
                - 1.03533181861023E+01 * x * x * x * x;
            curve[i] = (ushort)(Math.Max(1 - Math.Exp(exponent), 0) * White);
        }

        return curve;
    }
}
