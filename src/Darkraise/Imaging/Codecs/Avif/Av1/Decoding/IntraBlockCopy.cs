// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/reconinter_template.inc, av1/common/reconinter.h, av1/common/convolve.c, av1/decoder/decodeframe.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// build_inter_predictors_8x8_and_bigger for an intra block copy block (dec_calc_subpel_params unscaled,
// clamp_mv_to_umv_border_sb, no border extension) with av1_highbd_convolve_2d_facade's intrabc filters: the plane
// block copied from the frame being decoded, a half-sample chroma position averaged by the 2-tap bilinear filter. One
// port on ushort samples follows libaom's high-bit-depth path, which at 8 bits equals its low-bit-depth one.
internal static class IntraBlockCopy
{
    // FILTER_BITS, ROUND0_BITS, SUBPEL_BITS, SUBPEL_MASK and AOM_INTERP_EXTEND.
    private const int FilterBits = 7;
    private const int Round0Bits = 3;
    private const int SubpelBits = 4;
    private const int SubpelMask = (1 << SubpelBits) - 1;
    private const int InterpExtend = 4;

    // The plane block of width x height at (x, y) of samples (a plane of stride x rows) predicted from the vector
    // (dvRow, dvCol) in 1/8 luma samples. The block's distances to the frame's edges (xd->mb_to_*_edge, 1/8 luma
    // samples) bound the vector. A source sample past the plane's buffer repeats its last row or column.
    internal static void Predict(
        ushort[] samples,
        int stride,
        int rows,
        int x,
        int y,
        int width,
        int height,
        int dvRow,
        int dvCol,
        in BlockEdges edges,
        int subX,
        int subY,
        int bitDepth
    )
    {
        // clamp_mv_to_umv_border_sb: the vector in 1/16 samples of the plane.
        int spelLeft = (InterpExtend + width) << SubpelBits;
        int spelRight = spelLeft - (1 << SubpelBits);
        int spelTop = (InterpExtend + height) << SubpelBits;
        int spelBottom = spelTop - (1 << SubpelBits);
        int row = (short)(dvRow * (1 << (1 - subY)));
        int col = (short)(dvCol * (1 << (1 - subX)));
        col = Math.Clamp(col, edges.Left * (1 << (1 - subX)) - spelLeft, edges.Right * (1 << (1 - subX)) + spelRight);
        row = Math.Clamp(row, edges.Top * (1 << (1 - subY)) - spelTop, edges.Bottom * (1 << (1 - subY)) + spelBottom);

        int positionX = (x << SubpelBits) + col;
        int positionY = (y << SubpelBits) + row;
        int x0 = positionX >> SubpelBits;
        int y0 = positionY >> SubpelBits;
        int subpelX = col & SubpelMask;
        int subpelY = row & SubpelMask;
        var source = new Source(samples, stride, rows, x0, y0);
        Span<ushort> dst = samples.AsSpan(y * stride + x);
        if (subpelX != 0 && subpelY != 0)
            Convolve2D(source, dst, stride, width, height, bitDepth);
        else if (subpelX != 0)
            ConvolveX(source, dst, stride, width, height, bitDepth);
        else if (subpelY != 0)
            ConvolveY(source, dst, stride, width, height, bitDepth);
        else
        {
            for (int r = 0; r < height; r++)
            {
                for (int c = 0; c < width; c++)
                    dst[r * stride + c] = source.At(r, c);
            }
        }
    }

    // get_conv_params_no_round's round_0 for a single prediction: ROUND0_BITS, raised so the intermediate fits 16 bits.
    private static int Round0(int bitDepth)
    {
        int range = bitDepth + FilterBits - Round0Bits + 2;
        return range > 16 ? Round0Bits + range - 16 : Round0Bits;
    }

    // av1_highbd_convolve_2d_sr_intrabc_c: both directions at half a sample.
    private static void Convolve2D(in Source source, Span<ushort> dst, int stride, int width, int height, int bitDepth)
    {
        int round0 = Round0(bitDepth);
        int round1 = 2 * FilterBits - round0;
        int bits = 2 * FilterBits - round0 - round1;
        int max = (1 << bitDepth) - 1;
        Span<int> intermediate = stackalloc int[(height + 1) * width];
        for (int r = 0; r <= height; r++)
        {
            for (int c = 0; c < width; c++)
            {
                int sum = (1 << (bitDepth + FilterBits - 1)) + 64 * (source.At(r, c) + source.At(r, c + 1));
                intermediate[r * width + c] = RoundShift(sum, round0);
            }
        }

        int offsetBits = bitDepth + 2 * FilterBits - round0;
        int offset = (1 << (offsetBits - round1)) + (1 << (offsetBits - round1 - 1));
        for (int r = 0; r < height; r++)
        {
            for (int c = 0; c < width; c++)
            {
                int sum = (1 << offsetBits) + 64 * (intermediate[r * width + c] + intermediate[(r + 1) * width + c]);
                int value = RoundShift(sum, round1) - offset;
                dst[r * stride + c] = (ushort)Math.Clamp(RoundShift(value, bits), 0, max);
            }
        }
    }

    // av1_highbd_convolve_x_sr_intrabc_c.
    private static void ConvolveX(in Source source, Span<ushort> dst, int stride, int width, int height, int bitDepth)
    {
        int round0 = Round0(bitDepth);
        int bits = FilterBits - round0;
        int max = (1 << bitDepth) - 1;
        for (int r = 0; r < height; r++)
        {
            for (int c = 0; c < width; c++)
            {
                int value = RoundShift(64 * (source.At(r, c) + source.At(r, c + 1)), round0);
                dst[r * stride + c] = (ushort)Math.Clamp(RoundShift(value, bits), 0, max);
            }
        }
    }

    // av1_highbd_convolve_y_sr_intrabc_c.
    private static void ConvolveY(in Source source, Span<ushort> dst, int stride, int width, int height, int bitDepth)
    {
        int max = (1 << bitDepth) - 1;
        for (int r = 0; r < height; r++)
        {
            for (int c = 0; c < width; c++)
                dst[r * stride + c] = (ushort)Math.Clamp(RoundShift(source.At(r, c) + source.At(r + 1, c), 1), 0, max);
        }
    }

    // ROUND_POWER_OF_TWO.
    private static int RoundShift(int value, int n) => (value + ((1 << n) >> 1)) >> n;

    // The source block's samples, its rows and columns clamped to the plane's buffer.
    private readonly struct Source(ushort[] samples, int stride, int rows, int x0, int y0)
    {
        internal ushort At(int r, int c) => samples[Math.Clamp(y0 + r, 0, rows - 1) * stride + Math.Clamp(x0 + c, 0, stride - 1)];
    }
}

// xd->mb_to_left_edge, mb_to_right_edge, mb_to_top_edge and mb_to_bottom_edge: a block's distances to the frame's edges
// in 1/8 luma samples, negative past them.
internal readonly record struct BlockEdges(int Left, int Right, int Top, int Bottom);
