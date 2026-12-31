// Origin: https://www.libraw.org LibRaw/src/decoders/decoders_libraw.cpp (panasonicC6_load_raw, panasonicC7_load_raw)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Demosaic;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

/// <summary>Rows that stand alone, a few at a time on each worker.</summary>
internal static class BufferedRows
{
    /// <summary>The most rows a worker takes at once.</summary>
    public const int RowsPerBand = 16;

    /// <summary>
    /// Calls <paramref name="decode"/> with a buffer, a first row and the row after the last one until every row of the frame was
    /// in one call, on as many of the context's workers as the limit feeds, each with a buffer of its own. The token is checked
    /// before each call.
    /// </summary>
    public static void Run(RawFrame frame, int bufferBytes, RawDecodeContext context, Action<byte[], int, int> decode)
    {
        int rows = frame.Height;
        int bands = (rows + RowsPerBand - 1) / RowsPerBand;
        byte[][] buffers = new byte[context.WorkersBeside(frame, 0, bufferBytes, bands)][];
        int ready = 0;
        try
        {
            for (; ready < buffers.Length; ready++)
                buffers[ready] = CodecBuffers.Rent(bufferBytes);

            new BandRunner(bands, context.CancellationToken).Run(
                buffers,
                (buffer, band) =>
                {
                    decode(buffer, band * RowsPerBand, Math.Min((band + 1) * RowsPerBand, rows));
                    return true;
                },
                (_, _) => { }
            );
        }
        finally
        {
            for (int i = 0; i < ready; i++)
                CodecBuffers.Return(buffers[i]);
        }
    }
}
