// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxcodec/jbig2/jbig2_pdd_proc.cpp, jbig2_htrd_proc.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.Jbig2;

// The pattern dictionary (6.7) and halftone region (6.6) decoding procedures, with the gray-scale image of Annex C.
internal static class Jbig2HalftoneDecoder
{
    // One pattern needs no bit planes, which hold the width of a grid with more to the limits.
    private const int CellsBetweenChecks = 1 << 16;

    public static IReadOnlyList<Jbig2Bitmap> Patterns(
        Jbig2PatternParameters parameters,
        ReadOnlyMemory<byte> data,
        Jbig2Work work
    )
    {
        work.ChargeSteps(parameters.Count);
        Jbig2Bitmap all = Jbig2GenericDecoder.WhiteCollective(parameters.Count * parameters.Width, parameters.Height, work);
        if (parameters.Mmr)
        {
            Jbig2GenericDecoder.DecodeMmr(data, all, work);
        }
        else
        {
            // Table 27.
            Jbig2GenericDecoder.Adaptive[] adaptive = Jbig2GenericDecoder.Nominal(parameters.Template);
            adaptive[0] = new Jbig2GenericDecoder.Adaptive(-parameters.Width, 0);
            var decoder = new Jbig2ArithmeticDecoder(data.Span);
            Jbig2GenericDecoder.Decode(
                ref decoder,
                Jbig2ArithmeticDecoder.NewContexts(Jbig2GenericDecoder.ContextCount(parameters.Template), work),
                new Jbig2GenericDecoder.Region(all.Width, all.Height, parameters.Template, adaptive),
                all,
                work
            );
        }

        List<Jbig2Bitmap> patterns = [];
        for (int i = 0; i < parameters.Count; i++)
        {
            // A pattern is a symbol to the checkpoints.
            work.Check(Jbig2Checkpoint.Symbol, i);
            work.ChargeBitmap(parameters.Width, parameters.Height);
            patterns.Add(all.Columns(i * parameters.Width, parameters.Width));
        }

        return patterns;
    }

    public static Jbig2Bitmap Halftone(Jbig2HalftoneParameters parameters, ReadOnlyMemory<byte> data, Jbig2Work work)
    {
        Jbig2Bitmap region = Jbig2GenericDecoder.White(parameters.Width, parameters.Height, work);
        if (parameters.Black)
        {
            region.Fill(black: true);
        }

        if (parameters.GridWidth == 0 || parameters.GridHeight == 0)
        {
            return region;
        }

        int gridWidth = Dimension(parameters.GridWidth);
        int gridHeight = Dimension(parameters.GridHeight);
        work.ChargeSteps((long)gridWidth * gridHeight);
        Jbig2Bitmap[] planes = parameters.Mmr
            ? MmrPlanes(parameters, gridWidth, gridHeight, data, work)
            : ArithmeticPlanes(parameters, gridWidth, gridHeight, data, work);
        for (int row = 0; row < gridHeight; row++)
        {
            for (int column = 0; column < gridWidth; column++)
            {
                if (column % CellsBetweenChecks == 0)
                {
                    work.Check(Jbig2Checkpoint.GridRow, row);
                }

                if (!TryPlace(parameters, row, column, out int x, out int y))
                {
                    continue;
                }

                uint gray = 0;
                foreach (Jbig2Bitmap plane in planes)
                {
                    gray = (gray << 1) | (((uint)plane.Data[(row * plane.Stride) + (column >> 3)] >> (7 - (column & 7))) & 1);
                }

                Jbig2Bitmap pattern = parameters.Patterns[(int)Math.Min(gray, (uint)parameters.Patterns.Count - 1)];
                work.Charge(region.CoveredBytes(pattern, x, y));
                region.Compose(pattern, x, y, parameters.Operator);
            }
        }

        return region;
    }

    // 6.6.5.2, step i): the place of a cell's pattern, in 64 bits, or false where it lies wholly outside the region.
    private static bool TryPlace(Jbig2HalftoneParameters parameters, int row, int column, out int x, out int y)
    {
        long left = (parameters.X + ((long)row * parameters.VectorY) + ((long)column * parameters.VectorX)) >> 8;
        long top = (parameters.Y + ((long)row * parameters.VectorX) - ((long)column * parameters.VectorY)) >> 8;
        Jbig2Bitmap pattern = parameters.Patterns[0];
        bool inside = left + pattern.Width > 0 && left < parameters.Width && top + pattern.Height > 0 && top < parameters.Height;
        x = inside ? (int)left : 0;
        y = inside ? (int)top : 0;
        return inside;
    }

    // The bit planes of Annex C, the highest first, each but the first coded as its difference from the one above it.
    private static Jbig2Bitmap[] ArithmeticPlanes(
        Jbig2HalftoneParameters parameters,
        int width,
        int height,
        ReadOnlyMemory<byte> data,
        Jbig2Work work
    )
    {
        var region = new Jbig2GenericDecoder.Region(
            width,
            height,
            parameters.Template,
            Jbig2GenericDecoder.Nominal(parameters.Template),
            Skip: parameters.Skip ? Skipped(parameters, width, height, work) : null
        );
        byte[] contexts = Jbig2ArithmeticDecoder.NewContexts(Jbig2GenericDecoder.ContextCount(parameters.Template), work);
        var decoder = new Jbig2ArithmeticDecoder(data.Span);
        var planes = new Jbig2Bitmap[PlaneCount(parameters)];
        for (int i = 0; i < planes.Length; i++)
        {
            planes[i] = Jbig2GenericDecoder.Decode(ref decoder, contexts, in region, work);
            AddPlaneAbove(planes, i);
        }

        return planes;
    }

    // Each plane ends with an end of block and at a byte boundary (6.2.6).
    private static Jbig2Bitmap[] MmrPlanes(
        Jbig2HalftoneParameters parameters,
        int width,
        int height,
        ReadOnlyMemory<byte> data,
        Jbig2Work work
    )
    {
        CcittFaxDecoder decoder = Jbig2GenericDecoder.NewMmrDecoder(data, width, work);
        var planes = new Jbig2Bitmap[PlaneCount(parameters)];
        for (int i = 0; i < planes.Length; i++)
        {
            planes[i] = Jbig2GenericDecoder.DecodeMmr(decoder, Jbig2GenericDecoder.White(width, height, work), work);
            AddPlaneAbove(planes, i);
            data = data[decoder.FinishBlock()..];
            decoder.Restart(data);
        }

        return planes;
    }

    private static void AddPlaneAbove(Jbig2Bitmap[] planes, int i)
    {
        if (i > 0)
        {
            planes[i].Compose(planes[i - 1], 0, 0, Jbig2Operator.Xor);
        }
    }

    // 6.6.5, step 3. One pattern needs no plane; the origin decodes one and then draws the last pattern whatever it holds.
    private static int PlaneCount(Jbig2HalftoneParameters parameters) =>
        Jbig2SymbolCoder.IdentifierBits(parameters.Patterns.Count);

    // 6.6.5.1.
    private static Jbig2Bitmap Skipped(Jbig2HalftoneParameters parameters, int width, int height, Jbig2Work work)
    {
        Jbig2Bitmap skip = Jbig2GenericDecoder.White(width, height, work);
        for (int row = 0; row < height; row++)
        {
            work.Check(Jbig2Checkpoint.GridRow, row);
            Span<byte> pixels = skip.Row(row);
            for (int column = 0; column < width; column++)
            {
                if (!TryPlace(parameters, row, column, out _, out _))
                {
                    pixels[column >> 3] |= (byte)(0x80 >> (column & 7));
                }
            }
        }

        return skip;
    }

    private static int Dimension(long size) =>
        size <= int.MaxValue
            ? (int)size
            : throw new ImageLimitExceededException($"A JBIG2 bitmap is {size} pixels in one direction.");
}
