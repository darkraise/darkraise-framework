// Origin: https://dechifro.org/dcraw/dcraw.c (kodak_dc120_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Legacy;

/// <summary>The samples of Kodak's DC120: bytes, each row turned by a number of places that depends on it.</summary>
internal static class KodakDc120Decoder
{
    /// <summary>The columns and rows of its sensor, which the file does not state.</summary>
    public const int Width = 848;
    public const int Height = 976;

    private static ReadOnlySpan<int> Factors => [162, 192, 187, 92];

    private static ReadOnlySpan<int> Starts => [0, 636, 424, 212];

    /// <summary>Fills every row of <paramref name="frame"/>, which is <see cref="Width"/> columns wide.</summary>
    /// <exception cref="MalformedFileException">The file ends before the last row does.</exception>
    /// <exception cref="ImageLimitExceededException">The samples take more than MaxInputBytes.</exception>
    public static void Decode(IByteSource source, long offset, RawFrame frame, RawDecodeContext context)
    {
        long bytes = (long)Width * frame.Height;
        if (bytes > context.Limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The DC120's samples take {bytes} bytes; a decode may read {context.Limits.MaxInputBytes}."
            );
        }

        byte[] rented = CodecBuffers.Rent(Width);
        try
        {
            Span<byte> stored = rented.AsSpan(0, Width);
            for (int y = 0; y < frame.Height; y++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (source.ReadAt(offset + (long)y * Width, stored) != Width)
                    throw new MalformedFileException($"The DC120's samples end inside row {y} of {frame.Height}.");

                Span<ushort> row = frame.Row(y);
                int start = (y * Factors[y & 3] + Starts[y & 3]) % Width;
                for (int x = 0; x < row.Length; x++)
                    row[x] = stored[(x + start) % Width];
            }
        }
        finally
        {
            CodecBuffers.Return(rented);
        }
    }
}
