// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dsp/lossless.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.WebP;

internal enum Vp8LTransformType
{
    Predictor = 0,
    CrossColor = 1,
    SubtractGreen = 2,
    ColorIndexing = 3,
}

// One transform of a VP8L image: XSize is the width it works on (the packed width for colour indexing's input is
// derived from it), Data the sub-image of predictor modes or colour multipliers, or the expanded colour map.
internal sealed class Vp8LTransform(Vp8LTransformType type, int xSize, int ySize, int bits, uint[]? data)
{
    public readonly Vp8LTransformType Type = type;
    public readonly int XSize = xSize;
    public readonly int YSize = ySize;
    public readonly int Bits = bits;
    public readonly uint[]? Data = data;
}

// The inverse transforms of dsp/lossless.c. Buffers are arrays with offsets so that a predictor can read the
// row above its output (out - width), which for the first row of a batch is the scratch row before the batch.
internal static partial class Vp8LTransforms
{
    private const uint ArgbBlack = 0xff000000;

    // VP8LInverseTransform for rows [rowStart, rowEnd): input at inOffset, output at outOffset; the two may be the
    // same buffer and offset.
    public static void Inverse(
        Vp8LTransform transform,
        int rowStart,
        int rowEnd,
        uint[] input,
        int inOffset,
        uint[] output,
        int outOffset
    )
    {
        int width = transform.XSize;
        switch (transform.Type)
        {
            case Vp8LTransformType.SubtractGreen:
                AddGreenToBlueAndRed(input, inOffset, (rowEnd - rowStart) * width, output, outOffset);
                break;
            case Vp8LTransformType.Predictor:
                PredictorInverse(transform, rowStart, rowEnd, input, inOffset, output, outOffset);
                if (rowEnd != transform.YSize)
                {
                    // The last predicted row is the top row of the next batch's first row.
                    Array.Copy(output, outOffset + (rowEnd - rowStart - 1) * width, output, outOffset - width, width);
                }
                break;
            case Vp8LTransformType.CrossColor:
                ColorSpaceInverse(transform, rowStart, rowEnd, input, inOffset, output, outOffset);
                break;
            default:
                if (ReferenceEquals(input, output) && inOffset == outOffset && transform.Bits > 0)
                {
                    // Move the packed pixels to the end of the unpacked region, so that unpacking runs forward.
                    int outStride = (rowEnd - rowStart) * width;
                    int inStride = (rowEnd - rowStart) * SubSampleSize(width, transform.Bits);
                    int source = outOffset + outStride - inStride;
                    Array.Copy(output, outOffset, output, source, inStride);
                    ColorIndexInverse(transform, rowStart, rowEnd, output, source, output, outOffset);
                }
                else
                {
                    ColorIndexInverse(transform, rowStart, rowEnd, input, inOffset, output, outOffset);
                }
                break;
        }
    }

    public static int SubSampleSize(int size, int bits) => (size + (1 << bits) - 1) >> bits;

    private static uint AddPixels(uint a, uint b)
    {
        uint alphaAndGreen = (a & 0xff00ff00u) + (b & 0xff00ff00u);
        uint redAndBlue = (a & 0x00ff00ffu) + (b & 0x00ff00ffu);
        return (alphaAndGreen & 0xff00ff00u) | (redAndBlue & 0x00ff00ffu);
    }

    private static uint Average2(uint a0, uint a1) => (((a0 ^ a1) & 0xfefefefeu) >> 1) + (a0 & a1);

    private static uint Clip255(uint a) => a < 256 ? a : ~a >> 24;

    private static uint AddSubtractComponentFull(int a, int b, int c) => Clip255((uint)(a + b - c));

    private static uint ClampedAddSubtractFull(uint c0, uint c1, uint c2)
    {
        uint a = AddSubtractComponentFull((int)(c0 >> 24), (int)(c1 >> 24), (int)(c2 >> 24));
        uint r = AddSubtractComponentFull((int)((c0 >> 16) & 0xff), (int)((c1 >> 16) & 0xff), (int)((c2 >> 16) & 0xff));
        uint g = AddSubtractComponentFull((int)((c0 >> 8) & 0xff), (int)((c1 >> 8) & 0xff), (int)((c2 >> 8) & 0xff));
        uint b = AddSubtractComponentFull((int)(c0 & 0xff), (int)(c1 & 0xff), (int)(c2 & 0xff));
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    private static uint AddSubtractComponentHalf(int a, int b) => Clip255((uint)(a + (a - b) / 2));

    private static uint ClampedAddSubtractHalf(uint c0, uint c1, uint c2)
    {
        uint ave = Average2(c0, c1);
        uint a = AddSubtractComponentHalf((int)(ave >> 24), (int)(c2 >> 24));
        uint r = AddSubtractComponentHalf((int)((ave >> 16) & 0xff), (int)((c2 >> 16) & 0xff));
        uint g = AddSubtractComponentHalf((int)((ave >> 8) & 0xff), (int)((c2 >> 8) & 0xff));
        uint b = AddSubtractComponentHalf((int)(ave & 0xff), (int)(c2 & 0xff));
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    private static int Sub3(int a, int b, int c) => Math.Abs(b - c) - Math.Abs(a - c);

    private static uint Select(uint a, uint b, uint c)
    {
        int paMinusPb =
            Sub3((int)(a >> 24), (int)(b >> 24), (int)(c >> 24))
            + Sub3((int)((a >> 16) & 0xff), (int)((b >> 16) & 0xff), (int)((c >> 16) & 0xff))
            + Sub3((int)((a >> 8) & 0xff), (int)((b >> 8) & 0xff), (int)((c >> 8) & 0xff))
            + Sub3((int)(a & 0xff), (int)(b & 0xff), (int)(c & 0xff));
        return paMinusPb <= 0 ? a : b;
    }

    // VP8LPredictor<mode>_C: left is out[x - 1], top is out[x - width] and its neighbours. Modes 14 and 15 are the
    // padding sentinels of COPY_PREDICTOR_ARRAY, which predict black as mode 0 does.
    private static uint Predict(int mode, uint[] o, int left, int top) =>
        mode switch
        {
            1 => o[left],
            2 => o[top],
            3 => o[top + 1],
            4 => o[top - 1],
            5 => Average2(Average2(o[left], o[top + 1]), o[top]),
            6 => Average2(o[left], o[top - 1]),
            7 => Average2(o[left], o[top]),
            8 => Average2(o[top - 1], o[top]),
            9 => Average2(o[top], o[top + 1]),
            10 => Average2(Average2(o[left], o[top - 1]), Average2(o[top], o[top + 1])),
            11 => Select(o[top], o[left], o[top - 1]),
            12 => ClampedAddSubtractFull(o[left], o[top], o[top - 1]),
            13 => ClampedAddSubtractHalf(o[left], o[top], o[top - 1]),
            _ => ArgbBlack,
        };

    // One mode over pixels of a row, the first of which has a left neighbour.
    internal static void PredictRun(int mode, uint[] input, int at, uint[] output, int o, int width, int count)
    {
        if (Vp8Dsp.Vectors)
            PredictRunV128(mode, input, at, output, o, width, count);
        else
            PredictRunScalar(mode, input, at, output, o, width, count);
    }

    internal static void PredictRunScalar(int mode, uint[] input, int at, uint[] output, int o, int width, int count)
    {
        for (int end = o + count; o < end; o++, at++)
            output[o] = AddPixels(input[at], Predict(mode, output, o - 1, o - width));
    }

    // PredictorInverseTransform_C: the first row follows mode 1 after a black first pixel, the first column mode 2,
    // and every other pixel its tile's mode, read from the green of the mode sub-image.
    private static void PredictorInverse(
        Vp8LTransform transform,
        int yStart,
        int yEnd,
        uint[] input,
        int inOffset,
        uint[] output,
        int outOffset
    )
    {
        int width = transform.XSize;
        uint[] modes = transform.Data!;
        if (yStart == 0)
        {
            output[outOffset] = AddPixels(input[inOffset], ArgbBlack);
            for (int x = 1; x < width; x++)
                output[outOffset + x] = AddPixels(input[inOffset + x], output[outOffset + x - 1]);
            inOffset += width;
            outOffset += width;
            yStart++;
        }

        int tileWidth = 1 << transform.Bits;
        int mask = tileWidth - 1;
        int tilesPerRow = SubSampleSize(width, transform.Bits);
        int modeBase = (yStart >> transform.Bits) * tilesPerRow;
        for (int y = yStart; y < yEnd; )
        {
            int modeIndex = modeBase;
            output[outOffset] = AddPixels(input[inOffset], output[outOffset - width]);
            int x = 1;
            while (x < width)
            {
                int mode = (int)((modes[modeIndex++] >> 8) & 0xf);
                int xEnd = Math.Min((x & ~mask) + tileWidth, width);
                PredictRun(mode, input, inOffset + x, output, outOffset + x, width, xEnd - x);
                x = xEnd;
            }
            inOffset += width;
            outOffset += width;
            y++;
            if ((y & mask) == 0)
                modeBase += tilesPerRow;
        }
    }

    // VP8LAddGreenToBlueAndRed_C.
    internal static void AddGreenToBlueAndRed(uint[] input, int inOffset, int pixels, uint[] output, int outOffset)
    {
        if (Vp8Dsp.Vectors)
            AddGreenToBlueAndRedV128(input, inOffset, pixels, output, outOffset);
        else
            AddGreenToBlueAndRedScalar(input, inOffset, pixels, output, outOffset);
    }

    internal static void AddGreenToBlueAndRedScalar(uint[] input, int inOffset, int pixels, uint[] output, int outOffset)
    {
        for (int i = 0; i < pixels; i++)
        {
            uint argb = input[inOffset + i];
            uint green = (argb >> 8) & 0xff;
            uint redBlue = argb & 0x00ff00ffu;
            redBlue += (green << 16) | green;
            redBlue &= 0x00ff00ffu;
            output[outOffset + i] = (argb & 0xff00ff00u) | redBlue;
        }
    }

    private static int ColorTransformDelta(sbyte colorPred, sbyte color) => (colorPred * color) >> 5;

    // VP8LTransformColorInverse_C over one row of a tile.
    internal static void ColorRun(uint code, uint[] input, int at, uint[] output, int o, int count)
    {
        if (Vp8Dsp.Vectors)
            ColorRunV128(code, input, at, output, o, count);
        else
            ColorRunScalar(code, input, at, output, o, count);
    }

    internal static void ColorRunScalar(uint code, uint[] input, int at, uint[] output, int o, int count)
    {
        var greenToRed = (sbyte)(code & 0xff);
        var greenToBlue = (sbyte)((code >> 8) & 0xff);
        var redToBlue = (sbyte)((code >> 16) & 0xff);
        for (int x = 0; x < count; x++)
        {
            uint argb = input[at + x];
            var green = (sbyte)(argb >> 8);
            int newRed = (int)((argb >> 16) & 0xff);
            int newBlue = (int)(argb & 0xff);
            newRed += ColorTransformDelta(greenToRed, green);
            newRed &= 0xff;
            newBlue += ColorTransformDelta(greenToBlue, green);
            newBlue += ColorTransformDelta(redToBlue, (sbyte)newRed);
            newBlue &= 0xff;
            output[o + x] = (argb & 0xff00ff00u) | ((uint)newRed << 16) | (uint)newBlue;
        }
    }

    // ColorSpaceInverseTransform_C with VP8LTransformColorInverse_C: each tile's green-to-red, green-to-blue and
    // red-to-blue multipliers are the low three bytes of its sub-image pixel.
    private static void ColorSpaceInverse(
        Vp8LTransform transform,
        int yStart,
        int yEnd,
        uint[] input,
        int inOffset,
        uint[] output,
        int outOffset
    )
    {
        int width = transform.XSize;
        int tileWidth = 1 << transform.Bits;
        int mask = tileWidth - 1;
        int tilesPerRow = SubSampleSize(width, transform.Bits);
        uint[] codes = transform.Data!;
        int predRow = (yStart >> transform.Bits) * tilesPerRow;
        for (int y = yStart; y < yEnd; )
        {
            for (int x = 0; x < width; x += tileWidth)
            {
                uint code = codes[predRow + (x >> transform.Bits)];
                ColorRun(code, input, inOffset + x, output, outOffset + x, Math.Min(tileWidth, width - x));
            }
            inOffset += width;
            outOffset += width;
            y++;
            if ((y & mask) == 0)
                predRow += tilesPerRow;
        }
    }

    // ColorIndexInverseTransform_C (MapARGB_C when nothing is bundled): the index is a pixel's green, and with
    // bundling 2, 4 or 8 indices share one input pixel, lowest bits first.
    private static void ColorIndexInverse(
        Vp8LTransform transform,
        int yStart,
        int yEnd,
        uint[] input,
        int inOffset,
        uint[] output,
        int outOffset
    )
    {
        int bitsPerPixel = 8 >> transform.Bits;
        int width = transform.XSize;
        uint[] colorMap = transform.Data!;
        int src = inOffset;
        int dst = outOffset;
        if (bitsPerPixel < 8)
        {
            int countMask = (1 << transform.Bits) - 1;
            uint bitMask = (1u << bitsPerPixel) - 1;
            for (int y = yStart; y < yEnd; y++)
            {
                uint packed = 0;
                for (int x = 0; x < width; x++)
                {
                    if ((x & countMask) == 0)
                        packed = (input[src++] >> 8) & 0xff;
                    output[dst++] = colorMap[packed & bitMask];
                    packed >>= bitsPerPixel;
                }
            }
        }
        else
        {
            for (int i = (yEnd - yStart) * width; i > 0; i--)
                output[dst++] = colorMap[(input[src++] >> 8) & 0xff];
        }
    }
}
