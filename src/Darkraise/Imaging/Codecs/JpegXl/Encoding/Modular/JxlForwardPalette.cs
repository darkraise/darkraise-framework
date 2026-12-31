// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/transform/enc_palette.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

// FwdPalette without its lossy half: channels whose samples take few values become one channel of indexes, and a palette
// goes in front as a meta channel, one row per channel it replaces. The samples have at most 16 bits and no sign.
internal static class JxlForwardPalette
{
    private const int SampleBits = 16;
    private const int MaxChannels = 64 / SampleBits;

    // The colours every decoder knows, indexed after the palette's own: a cube of 4 steps, then one of 5.
    private const int SmallCube = 4;
    private const int SmallCubeColors = SmallCube * SmallCube * SmallCube;
    private const int LargeCube = 5;
    private const int ImplicitColors = SmallCubeColors + (LargeCube * LargeCube * LargeCube);
    private const int RgbChannels = 3;

    // An implicit colour used more often than this is put into the palette all the same, for its smaller index.
    private const int RareImplicitColor = 10;

    // Colours used more often than this come before the others.
    private const int RareColor = 4;

    // Replaces one channel, whose samples run from min to max, by indexes into its ascending distinct values. False, and
    // nothing changed, when there are more than maxColors.
    public static bool ApplyToChannel(
        JxlEncodeImage image,
        int index,
        int min,
        int max,
        int maxColors,
        CancellationToken cancellationToken
    )
    {
        if (maxColors < 2)
        {
            return false;
        }

        JxlEncodeChannel channel = image.Channels[index];
        int range = max - min + 1;
        Debug.Assert(range <= 1 << SampleBits, "Samples have at most 16 bits.");
        int[] rented = ArrayPool<int>.Shared.Rent(range);
        try
        {
            Span<int> lookup = rented.AsSpan(0, range);
            lookup.Clear();
            int colors = 0;
            for (int y = 0; y < channel.Height; y++)
            {
                CheckRow(y, cancellationToken);
                foreach (int sample in channel.Row(y))
                {
                    ref int seen = ref lookup[sample - min];
                    if (seen == 0)
                    {
                        seen = 1;
                        if (++colors > maxColors)
                        {
                            return false;
                        }
                    }
                }
            }

            int[] palette = new int[colors];
            int next = 0;
            for (int i = 0; i < lookup.Length; i++)
            {
                if (lookup[i] != 0)
                {
                    palette[next] = i + min;
                    lookup[i] = next++;
                }
            }

            for (int y = 0; y < channel.Height; y++)
            {
                CheckRow(y, cancellationToken);
                foreach (ref int sample in channel.Row(y))
                {
                    sample = lookup[sample - min];
                }
            }

            Replace(image, index, 1, new JxlEncodeChannel(colors, 1, -1, -1, palette));
            return true;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(rented);
        }
    }

    // Replaces count channels, together, by one of indexes into their colours. False, and nothing changed, when there are
    // more than maxColors that are not implicit, or only one.
    public static bool ApplyToColors(
        JxlEncodeImage image,
        int beginC,
        int count,
        int maxColors,
        CancellationToken cancellationToken
    )
    {
        Debug.Assert(count is > 1 and <= MaxChannels, "A colour is packed into 64 bits.");
        ulong[] implicitColors = BuildImplicitColors(image.BitDepth, count);
        var implicitSet = implicitColors.ToHashSet();
        int implicitUsed = 0;
        var uses = new Dictionary<ulong, int>();
        var palette = new List<ulong>();
        ReadOnlySpan<JxlEncodeChannel> channels = CollectionsMarshal.AsSpan(image.Channels).Slice(beginC, count);
        ulong[] row = new ulong[channels[0].Width];
        ulong previous = 0;
        ref int previousUses = ref Unsafe.NullRef<int>();
        for (int y = 0; y < channels[0].Height; y++)
        {
            CheckRow(y, cancellationToken);
            Pack(channels, y, row);
            foreach (ulong color in row)
            {
                if (color != previous || Unsafe.IsNullRef(ref previousUses))
                {
                    previous = color;
                    previousUses = ref CollectionsMarshal.GetValueRefOrAddDefault(uses, color, out bool known);
                    if (!known && implicitSet.Contains(color))
                    {
                        implicitUsed++;
                    }
                    else if (!known)
                    {
                        palette.Add(color);
                        if (palette.Count > maxColors)
                        {
                            return false;
                        }
                    }
                }

                previousUses++;
            }
        }

        if (palette.Count + implicitUsed == 1)
        {
            return false;
        }

        // Two implicit colours are the same where the cube's third channel is not there: libjxl adds both.
        palette.AddRange(implicitColors.Where(color => uses.GetValueOrDefault(color) > RareImplicitColor));

        // libjxl sorts with std::sort, which leaves open the order of colours of equal rank; here it is their first use.
        ulong[] ordered = count >= RgbChannels ? [.. palette.OrderBy(color => Rank(color, count, uses[color]))] : [.. palette];
        var indexes = new Dictionary<ulong, int>(ImplicitColors + ordered.Length);
        for (int i = 0; i < implicitColors.Length; i++)
        {
            indexes[implicitColors[i]] = ordered.Length + i;
        }

        int[] samples = new int[ordered.Length * count];
        for (int i = 0; i < ordered.Length; i++)
        {
            indexes[ordered[i]] = i;
            for (int c = 0; c < count; c++)
            {
                samples[(c * ordered.Length) + i] = Sample(ordered[i], c);
            }
        }

        int index = -1;
        for (int y = 0; y < channels[0].Height; y++)
        {
            CheckRow(y, cancellationToken);
            Pack(channels, y, row);
            Span<int> target = channels[0].Row(y);
            for (int x = 0; x < row.Length; x++)
            {
                if (row[x] != previous || index < 0)
                {
                    previous = row[x];
                    index = indexes[previous];
                }

                target[x] = index;
            }
        }

        Replace(image, beginC, count, new JxlEncodeChannel(ordered.Length, count, -1, -1, samples));
        return true;
    }

    private static void Replace(JxlEncodeImage image, int beginC, int count, JxlEncodeChannel palette)
    {
        image.Channels.RemoveRange(beginC + 1, count - 1);
        image.Channels.Insert(0, palette);
        image.MetaChannels++;
        image.Transforms.Add(new JxlEncodeTransform(JxlTransformId.Palette, beginC, NumC: count, NbColors: palette.Width));
    }

    // Channel c of a colour is its bits 16c to 16c + 15.
    private static void Pack(ReadOnlySpan<JxlEncodeChannel> channels, int y, Span<ulong> colors)
    {
        colors.Clear();
        for (int c = 0; c < channels.Length; c++)
        {
            Span<int> samples = channels[c].Row(y);
            for (int x = 0; x < colors.Length; x++)
            {
                Debug.Assert((uint)samples[x] < 1 << SampleBits, "Samples have at most 16 bits and no sign.");
                colors[x] |= (ulong)(uint)samples[x] << (SampleBits * c);
            }
        }
    }

    private static int Sample(ulong color, int c) => (int)(color >> (SampleBits * c)) & ((1 << SampleBits) - 1);

    // Common colours first, by falling luma times alpha, then rare ones, by rising.
    private static float Rank(ulong color, int count, int uses)
    {
        float luma = (0.299f * Sample(color, 0)) + (0.587f * Sample(color, 1)) + (0.114f * Sample(color, 2)) + 0.1f;
        if (count > RgbChannels)
        {
            luma *= 1f + Sample(color, RgbChannels);
        }

        return uses > RareColor ? -luma : luma;
    }

    // GetPaletteValue for the indexes from the palette's end on: the channels after the third are 0.
    private static ulong[] BuildImplicitColors(int bitDepth, int count)
    {
        ulong[] colors = new ulong[ImplicitColors];
        int max = (1 << bitDepth) - 1;
        for (int i = 0; i < colors.Length; i++)
        {
            bool small = i < SmallCubeColors;
            int steps = small ? SmallCube : LargeCube;
            int digits = small ? i : i - SmallCubeColors;
            for (int c = 0; c < Math.Min(count, RgbChannels); c++, digits /= steps)
            {
                int value = ((digits % steps * max) >> 2) + (small ? 1 << Math.Max(0, bitDepth - 3) : 0);
                colors[i] |= (ulong)(uint)value << (SampleBits * c);
            }
        }

        return colors;
    }

    private static void CheckRow(int y, CancellationToken cancellationToken)
    {
        if (y % JxlForwardRct.RowsPerCheck == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
