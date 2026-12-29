using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Inter;

// The samples of a prediction block, 8.5.3.3: from one or two pictures, between their samples, and weighted. An instance
// serves one thread.
internal sealed class HevcInterPredictor(HevcSps sps)
{
    // Rows of the numbers with 14 bits that stand between a reference and the picture. A kernel may write a vector too many.
    private const int RowOfNumbers = 64 + 16;
    private const int MostTaps = 8;

    private readonly short[] _first = new short[64 * RowOfNumbers];
    private readonly short[] _second = new short[64 * RowOfNumbers];
    private readonly short[] _between = new short[(64 + MostTaps) * RowOfNumbers];
    private readonly ushort[] _outside = new ushort[(64 + MostTaps) * (RowOfNumbers + MostTaps)];
    private HevcPicture _picture = null!;
    private HevcWeights? _weights;
    private HevcPicture[][] _references = [];

    // Makes ready for a slice of picture.
    internal void Begin(HevcPicture picture, HevcInterHeader inter, HevcSliceReferences references) =>
        (_picture, _weights, _references) = (picture, inter.Weights, references.Pictures);

    // Writes the block to the picture.
    internal void Predict(int x, int y, int width, int height, in HevcMotion motion)
    {
        for (int c = 0; c < (sps.ChromaFormatIdc == 0 ? 1 : 3); c++)
        {
            int shift = c == 0 ? 0 : 1;
            int blockWidth = width >> shift;
            int blockHeight = height >> shift;
            int bitDepth = c == 0 ? sps.BitDepthLuma : sps.BitDepthChroma;
            int stride = c == 0 ? _picture.Width : _picture.ChromaWidth;
            Span<ushort> target = _picture.Plane(c).AsSpan(((y >> shift) * stride) + (x >> shift));

            int list = motion.Index0 >= 0 ? 0 : 1;
            Interpolate(c, x >> shift, y >> shift, blockWidth, blockHeight, bitDepth, motion, list, _first);
            if (motion.IsBi)
                Interpolate(c, x >> shift, y >> shift, blockWidth, blockHeight, bitDepth, motion, 1, _second);

            if (_weights is not { } weights)
            {
                if (motion.IsBi)
                    HevcMotionSimd.Average(_first, _second, RowOfNumbers, target, stride, blockWidth, blockHeight, bitDepth);
                else
                    HevcMotionSimd.Store(_first, RowOfNumbers, target, stride, blockWidth, blockHeight, bitDepth);
                continue;
            }

            // 8.5.3.3.4.3, with offsets at 8 bits.
            int log2Weight = (c == 0 ? weights.LumaDenominator : weights.ChromaDenominator) + 14 - bitDepth;
            (int weight0, int offset0) = weights.Factor(list, motion.Index(list), c);
            offset0 <<= bitDepth - 8;
            if (motion.IsBi)
            {
                (int weight1, int offset1) = weights.Factor(1, motion.Index1, c);
                offset1 <<= bitDepth - 8;
                int round = (offset0 + offset1 + 1) << log2Weight;
                var weighting = new HevcWeighting(weight0, weight1, round, log2Weight + 1, 0, bitDepth);
                HevcMotionSimd.Weigh(_first, _second, RowOfNumbers, target, stride, blockWidth, blockHeight, weighting);
            }
            else
            {
                // 14 bits are more than any depth has, so the shift is at least 1.
                var weighting = new HevcWeighting(weight0, 0, 1 << (log2Weight - 1), log2Weight, offset0, bitDepth);
                HevcMotionSimd.Weigh(_first, _first, RowOfNumbers, target, stride, blockWidth, blockHeight, weighting);
            }
        }
    }

    // 8.5.3.3.3: a block of a reference picture at a quarter of a luma or an eighth of a chroma sample, with 14 bits.
    private void Interpolate(
        int component,
        int x,
        int y,
        int width,
        int height,
        int bitDepth,
        in HevcMotion motion,
        int list,
        short[] target
    )
    {
        HevcPicture reference = _references[list][motion.Index(list)];
        HevcVector vector = motion.Vector(list);
        bool isLuma = component == 0;
        int parts = isLuma ? 2 : 3;
        int mask = (1 << parts) - 1;
        x += vector.X >> parts;
        y += vector.Y >> parts;
        ReadOnlySpan<short> across = isLuma ? LumaTaps(vector.X & mask) : ChromaTaps(vector.X & mask);
        ReadOnlySpan<short> down = isLuma ? LumaTaps(vector.Y & mask) : ChromaTaps(vector.Y & mask);
        int before = isLuma ? 3 : 1;
        int taps = isLuma ? 8 : 4;

        ushort[] plane = reference.Plane(component);
        int planeWidth = isLuma ? reference.Width : reference.ChromaWidth;
        int planeHeight = isLuma ? reference.Height : reference.ChromaHeight;
        ReadOnlySpan<ushort> source;
        int stride;
        if (x < before || y < before || x + width + taps - before > planeWidth || y + height + taps - before > planeHeight)
        {
            stride = RowOfNumbers + MostTaps;
            CopyWithin(plane, planeWidth, planeHeight, x - before, y - before, width + taps, height + taps, stride);
            source = _outside;
        }
        else
        {
            stride = planeWidth;
            source = plane.AsSpan(((y - before) * planeWidth) + x - before);
        }

        // shift1 to shift3 of 8.5.3.3.3.1.
        int toRow = before * stride;
        bool isBetweenColumns = (vector.X & mask) != 0;
        bool isBetweenRows = (vector.Y & mask) != 0;
        if (!isBetweenColumns && !isBetweenRows)
            HevcMotionSimd.Widen(source[(toRow + before)..], stride, target, RowOfNumbers, width, height, 14 - bitDepth);
        else if (!isBetweenRows)
            HevcMotionSimd.Filter(source[toRow..], stride, 1, target, RowOfNumbers, width, height, across, bitDepth - 8);
        else if (!isBetweenColumns)
            HevcMotionSimd.Filter(source[before..], stride, stride, target, RowOfNumbers, width, height, down, bitDepth - 8);
        else
        {
            HevcMotionSimd.Filter(source, stride, 1, _between, RowOfNumbers, width, height + taps - 1, across, bitDepth - 8);
            HevcMotionSimd.Filter(_between, RowOfNumbers, target, RowOfNumbers, width, height, down);
        }
    }

    // Outside a picture its nearest sample stands for all.
    private void CopyWithin(ushort[] plane, int planeWidth, int planeHeight, int x, int y, int width, int height, int stride)
    {
        int before = Math.Clamp(-x, 0, width);
        int within = Math.Clamp(planeWidth - x, before, width);
        for (int row = 0; row < height; row++)
        {
            ReadOnlySpan<ushort> source = plane.AsSpan(Math.Clamp(y + row, 0, planeHeight - 1) * planeWidth, planeWidth);
            Span<ushort> target = _outside.AsSpan(row * stride, width);
            target[..before].Fill(source[0]);
            if (within > before)
                source.Slice(x + before, within - before).CopyTo(target[before..]);
            target[within..].Fill(source[^1]);
        }
    }

    // Tables 8-11 and 8-12.
    // csharpier-ignore
    internal static ReadOnlySpan<short> LumaTaps(int part)
    {
        ReadOnlySpan<short> taps =
        [
            0, 0, 0, 64, 0, 0, 0, 0,
            -1, 4, -10, 58, 17, -5, 1, 0,
            -1, 4, -11, 40, 40, -11, 4, -1,
            0, 1, -5, 17, 58, -10, 4, -1,
        ];
        return taps.Slice(part * 8, 8);
    }

    // csharpier-ignore
    private static ReadOnlySpan<short> ChromaTaps(int part)
    {
        ReadOnlySpan<short> taps =
        [
            0, 64, 0, 0,
            -2, 58, 10, -2,
            -4, 54, 16, -2,
            -6, 46, 28, -4,
            -4, 36, 36, -4,
            -4, 28, 46, -6,
            -2, 16, 54, -4,
            -2, 10, 58, -2,
        ];
        return taps.Slice(part * 4, 4);
    }
}
