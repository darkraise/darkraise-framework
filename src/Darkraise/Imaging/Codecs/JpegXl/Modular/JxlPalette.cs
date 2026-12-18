// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/transform/palette.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Modular;

// The palette transform (palette.h and palette.cc): channels replaced by one index channel and a meta channel holding
// NbDeltas delta entries and NbColors colours, one row per channel; indices past the palette name the implicit colour
// cubes, negative ones the fixed delta palette, and indices below NbDeltas add the predictor's guess.
internal static class JxlPalette
{
    private const int RgbChannels = 3;
    private const int LargeCube = 5;
    private const int SmallCube = 4;
    private const int SmallCubeBits = 2;
    private const int LargeCubeOffset = SmallCube * SmallCube * SmallCube;

    // kDeltaPalette: 72 entries of three channels.
    private static readonly int[] DeltaPalette =
    [
        0,
        0,
        0,
        4,
        4,
        4,
        11,
        0,
        0,
        0,
        0,
        -13,
        0,
        -12,
        0,
        -10,
        -10,
        -10,
        -18,
        -18,
        -18,
        -27,
        -27,
        -27,
        -18,
        -18,
        0,
        0,
        0,
        -32,
        -32,
        0,
        0,
        -37,
        -37,
        -37,
        0,
        -32,
        -32,
        24,
        24,
        45,
        50,
        50,
        50,
        -45,
        -24,
        -24,
        -24,
        -45,
        -45,
        0,
        -24,
        -24,
        -34,
        -34,
        0,
        -24,
        0,
        -24,
        -45,
        -45,
        -24,
        64,
        64,
        64,
        -32,
        0,
        -32,
        0,
        -32,
        0,
        -32,
        0,
        32,
        -24,
        -45,
        -24,
        45,
        24,
        45,
        24,
        -24,
        -45,
        -45,
        -24,
        24,
        80,
        80,
        80,
        64,
        0,
        0,
        0,
        0,
        -64,
        0,
        -64,
        -64,
        -24,
        -24,
        45,
        96,
        96,
        96,
        64,
        64,
        0,
        45,
        -24,
        -24,
        34,
        -34,
        0,
        112,
        112,
        112,
        24,
        -45,
        -45,
        45,
        45,
        -24,
        0,
        -32,
        32,
        24,
        -24,
        45,
        0,
        96,
        96,
        45,
        -24,
        24,
        24,
        -45,
        -24,
        -24,
        -45,
        24,
        0,
        -64,
        0,
        96,
        0,
        0,
        128,
        128,
        128,
        64,
        0,
        64,
        144,
        144,
        144,
        96,
        96,
        0,
        -36,
        -36,
        36,
        45,
        -24,
        -45,
        45,
        -45,
        -24,
        0,
        0,
        -96,
        0,
        128,
        128,
        0,
        96,
        0,
        45,
        24,
        -45,
        -128,
        0,
        0,
        24,
        -45,
        24,
        -45,
        24,
        -45,
        64,
        0,
        -64,
        64,
        -64,
        -64,
        96,
        0,
        96,
        45,
        -45,
        24,
        24,
        45,
        -45,
        64,
        64,
        -64,
        128,
        128,
        0,
        0,
        0,
        -128,
        -24,
        45,
        -45,
    ];

    private const int DeltaEntries = 72;

    // MetaPalette.
    public static void MetaPalette(
        JxlModularImage image,
        int beginC,
        long endC,
        int nbColors,
        int nbDeltas,
        JxlDecodeBudget budget
    )
    {
        JxlTransform.CheckEqualChannels(image, beginC, endC);
        int nb = (int)(endC - beginC + 1);
        if (beginC >= image.MetaChannels)
        {
            image.MetaChannels++;
        }
        else
        {
            if (endC >= image.MetaChannels)
            {
                throw new MalformedFileException("A JPEG XL palette transform mixes meta and image channels.");
            }

            image.MetaChannels += 2 - nb;
        }

        image.RemoveChannels(beginC + 1, nb - 1, budget);
        image.Channels.Insert(0, JxlChannel.Placeholder(nbColors + nbDeltas, nb, -1, -1));
    }

    // InvPalette.
    public static void InvPalette(
        JxlModularImage image,
        int beginC,
        int nbDeltas,
        JxlPredictor predictor,
        JxlWpHeader wpHeader,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        var channels = image.Channels;
        if (image.MetaChannels < 1)
        {
            throw new MalformedFileException("A JPEG XL palette transform has no palette.");
        }

        int nb = channels[0].Height;
        long c0 = (long)beginC + 1;
        if (c0 >= channels.Count)
        {
            throw new MalformedFileException("A JPEG XL palette transform names a channel out of range.");
        }

        var indexChannel = channels[(int)c0];
        int w = indexChannel.Width;
        int h = indexChannel.Height;
        if (nb < 1)
        {
            throw new MalformedFileException("A JPEG XL palette has no channel.");
        }

        for (int i = 1; i < nb; i++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.Palette, i, cancellationToken);
            channels.Insert((int)c0 + 1, JxlChannel.Create(w, h, indexChannel.HShift, indexChannel.VShift, budget));
        }

        var palette = channels[0];
        int[] values = palette.Pixels;
        int paletteSize = palette.Width;
        int bitDepth = Math.Min(image.BitDepth, 24);
        int first = (int)c0;
        if (w == 0) { }
        else if (nbDeltas == 0 && predictor == JxlPredictor.Zero)
        {
            if (nb == 1)
            {
                int[] p = indexChannel.Pixels;
                for (int y = 0; y < h; y++)
                {
                    JxlCheckpoints.Check(JxlCheckpoint.Palette, y, cancellationToken);
                    for (int i = y * w; i < (y + 1) * w; i++)
                    {
                        int index = Clamp1(p[i], 0, paletteSize - 1);
                        p[i] = Value(values, index, 0, paletteSize, bitDepth);
                    }
                }
            }
            else
            {
                int[] indices = indexChannel.Pixels;
                var outputs = new int[nb][];
                for (int c = 0; c < nb; c++)
                {
                    outputs[c] = channels[first + c].Pixels;
                }

                for (int y = 0; y < h; y++)
                {
                    JxlCheckpoints.Check(JxlCheckpoint.Palette, y, cancellationToken);
                    for (int i = y * w; i < (y + 1) * w; i++)
                    {
                        int index = indices[i];
                        for (int c = 0; c < nb; c++)
                        {
                            outputs[c][i] = Value(values, index, c, paletteSize, bitDepth);
                        }
                    }
                }
            }
        }
        else
        {
            // The indices move to a plane of their own, as the first channel receives colours.
            int[] indices = indexChannel.Pixels;
            var replacement = JxlChannel.Create(w, h, indexChannel.HShift, indexChannel.VShift, budget);
            channels[first] = replacement;
            for (int c = 0; c < nb; c++)
            {
                var channel = channels[first + c];
                int[] p = channel.Pixels;
                var wp = predictor == JxlPredictor.Weighted ? new JxlWeightedState(wpHeader, channel.Width) : null;
                for (int y = 0; y < channel.Height; y++)
                {
                    JxlCheckpoints.Check(JxlCheckpoint.Palette, y, cancellationToken);
                    int row = y * channel.Width;
                    for (int x = 0; x < channel.Width; x++)
                    {
                        int index = indices[row + x];
                        int entry = Value(values, index, c, paletteSize, bitDepth);
                        long value = entry;
                        if (index < nbDeltas)
                        {
                            value += Predict(p, channel.Width, x, y, predictor, wp);
                        }

                        p[row + x] = unchecked((int)value);
                        wp?.UpdateErrors(p[row + x], x, y, channel.Width);
                    }
                }
            }

            indexChannel.Release(budget);
        }

        if (c0 >= image.MetaChannels)
        {
            image.MetaChannels--;
        }
        else
        {
            if (image.MetaChannels < 2 - nb)
            {
                throw new MalformedFileException("A JPEG XL palette transform leaves too few meta channels.");
            }

            image.MetaChannels -= 2 - nb;
            if ((long)beginC + nb - 1 >= image.MetaChannels)
            {
                throw new MalformedFileException("A JPEG XL palette transform leaves too few meta channels.");
            }
        }

        image.RemoveChannels(0, 1, budget);
    }

    // PredictNoTreeNoWP and PredictNoTreeWP: the guess for (x, y) from the channel's earlier samples.
    private static long Predict(int[] p, int width, int x, int y, JxlPredictor predictor, JxlWeightedState? wp)
    {
        int at = (y * width) + x;
        long left =
            x != 0 ? p[at - 1]
            : y != 0 ? p[at - width]
            : 0;
        long top = y != 0 ? p[at - width] : left;
        long topLeft = x != 0 && y != 0 ? p[at - 1 - width] : left;
        long topRight = x + 1 < width && y != 0 ? p[at + 1 - width] : top;
        long leftLeft = x > 1 ? p[at - 2] : left;
        long topTop = y > 1 ? p[at - width - width] : top;
        long topRightRight = x + 2 < width && y != 0 ? p[at + 2 - width] : topRight;
        long weighted = wp?.Predict(x, y, width, top, left, topRight, topLeft, topTop, null, 0) ?? 0;
        return JxlModularDecoder.PredictOne(predictor, left, top, topTop, topLeft, topRight, leftLeft, topRightRight, weighted);
    }

    private static int Clamp1(int value, int low, int high) =>
        value < low ? low
        : value > high ? high
        : value;

    // GetPaletteValue.
    private static int Value(int[] palette, int index, int c, int paletteSize, int bitDepth)
    {
        if (index < 0)
        {
            if (c >= RgbChannels)
            {
                return 0;
            }

            index = -(index + 1);
            index %= 1 + (2 * (DeltaEntries - 1));
            int result = DeltaPalette[(((index + 1) >> 1) * 3) + c] * ((index & 1) != 0 ? 1 : -1);
            if (bitDepth > 8)
            {
                result *= 1 << (bitDepth - 8);
            }

            return result;
        }

        if (paletteSize <= index && index < paletteSize + LargeCubeOffset)
        {
            if (c >= RgbChannels)
            {
                return 0;
            }

            index -= paletteSize;
            index >>= c * SmallCubeBits;
            return Scale(index % SmallCube, bitDepth) + (1 << Math.Max(0, bitDepth - 3));
        }

        if (paletteSize + LargeCubeOffset <= index)
        {
            if (c >= RgbChannels)
            {
                return 0;
            }

            index -= paletteSize + LargeCubeOffset;
            index = c switch
            {
                1 => index / LargeCube,
                2 => index / (LargeCube * LargeCube),
                _ => index,
            };
            return Scale(index % LargeCube, bitDepth);
        }

        return palette[(c * paletteSize) + index];
    }

    // Scale<4>: value of 0-4 quarters of the depth's largest sample.
    private static int Scale(int value, int bitDepth) => (int)(((ulong)value * ((1UL << bitDepth) - 1)) >> 2);
}
