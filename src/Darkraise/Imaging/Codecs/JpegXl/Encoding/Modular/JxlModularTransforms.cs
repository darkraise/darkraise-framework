// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_modular.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

// Chooses and applies the forward transforms of modular samples: a lossless frame's, or a lossy frame's alpha. The kind,
// the effort and the channels decide which are tried, and both methods check that themselves, so the caller calls them for
// every frame that has samples. Every transform applied is recorded in the image's Transforms, and undoing them with
// JxlTransform.Inverse gives the samples back.
internal static class JxlModularTransforms
{
    private const int MaxPaletteColors = 1024;

    // A channel gets a palette of its own when it uses at most this share of the values between its lowest and highest.
    private const float FrameChannelPercent = 95;
    private const float GroupChannelPercent = 80;

    // The efforts from which a colour transform is searched for, and the cost of the image rather than an average one
    // bounds a palette.
    private const int SearchEffort = 5;
    private const int MeasuredPaletteEffort = 7;

    // The colour transforms in the order they are tried. libjxl counts the identity as its first try, but never measures
    // it, so a group always gets one of these.
    private static ReadOnlySpan<byte> RctTypes => [6, 5, 10, 26, 40, 12];

    // The transforms of the whole frame, before it is cut into groups: palettes unless the frame has local trees, then
    // YCoCg for a lossless frame of three colour channels at efforts 3 and 4.
    public static void ApplyGlobal(
        JxlEncodeImage image,
        JxlEncoderParameters parameters,
        bool localTrees,
        CancellationToken cancellationToken
    )
    {
        if (!localTrees)
        {
            TryPalettes(image, parameters, FrameChannelPercent, cancellationToken);
        }

        if (parameters.Kind == JxlFrameKind.Lossless && parameters.Effort < SearchEffort && HasColor(image))
        {
            JxlForwardRct.Apply(image, image.MetaChannels, JxlForwardRct.YCoCg, cancellationToken);
        }
    }

    // The transforms of one group of a lossless frame from effort 5: palettes, then the colour transform of the lowest
    // estimated cost. A frame of one group passes its whole image after ApplyGlobal, with wholeFrame true, and gets no
    // second search for palettes. A lossy frame's alpha is left as it is.
    public static void ApplyGroup(
        JxlEncodeImage group,
        JxlEncoderParameters parameters,
        bool wholeFrame,
        CancellationToken cancellationToken
    )
    {
        if (parameters.Kind != JxlFrameKind.Lossless || parameters.Effort < SearchEffort)
        {
            return;
        }

        if (!wholeFrame)
        {
            TryPalettes(group, parameters, GroupChannelPercent, cancellationToken);
        }

        if (HasColor(group))
        {
            int type = FindRct(group, parameters.Effort, cancellationToken);
            JxlForwardRct.Apply(group, group.MetaChannels, type, cancellationToken);
        }
    }

    private static bool HasColor(JxlEncodeImage image) => image.Channels.Count - image.MetaChannels >= 3;

    // try_palettes: one palette for all channels, or for all but the last, then one for each channel left.
    private static void TryPalettes(
        JxlEncodeImage image,
        JxlEncoderParameters parameters,
        float channelPercent,
        CancellationToken cancellationToken
    )
    {
        float pixels = (long)image.Channels[0].Width * image.Channels[0].Height;
        int channels = image.Channels.Count - image.MetaChannels;
        int indexChannels = 0;
        if (channels > 1)
        {
            float cost =
                parameters.Effort >= MeasuredPaletteEffort
                    ? JxlModularCost.Estimate(image, cancellationToken)
                    : pixels * (0.2f * image.BitDepth * channels);
            int maxColors = Math.Min((int)((cost * 0.0005f) + (pixels / 128) + 128), MaxPaletteColors);
            if (
                JxlForwardPalette.ApplyToColors(image, image.MetaChannels, channels, maxColors, cancellationToken)
                || (
                    channels > 3
                    && JxlForwardPalette.ApplyToColors(image, image.MetaChannels, channels - 1, maxColors, cancellationToken)
                )
            )
            {
                indexChannels = 1;
            }
        }

        // Each palette adds a meta channel, so the channel after it keeps its place behind them.
        int end = image.Channels.Count - image.MetaChannels;
        for (int i = indexChannels; i < end; i++)
        {
            int index = image.MetaChannels + i;
            (int min, int max) = Range(image.Channels[index], cancellationToken);
            long values = (long)max - min + 1;
            int maxColors = Math.Min((int)(pixels / 16), (int)(channelPercent / 100.0 * values));
            JxlForwardPalette.ApplyToChannel(image, index, min, max, maxColors, cancellationToken);
        }
    }

    // compute_minmax.
    private static (int Min, int Max) Range(JxlEncodeChannel channel, CancellationToken cancellationToken)
    {
        int min = int.MaxValue;
        int max = int.MinValue;
        for (int y = 0; y < channel.Height; y++)
        {
            if (y % JxlForwardRct.RowsPerCheck == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            foreach (int sample in channel.Row(y))
            {
                min = Math.Min(min, sample);
                max = Math.Max(max, sample);
            }
        }

        return (min, max);
    }

    // The type of the lowest cost, the first of equals. A candidate is transformed row by row into two rows of scratch,
    // which is all the estimate looks at.
    private static int FindRct(JxlEncodeImage group, int effort, CancellationToken cancellationToken)
    {
        int first = group.MetaChannels;
        JxlEncodeChannel channel0 = group.Channels[first];
        JxlEncodeChannel channel1 = group.Channels[first + 1];
        JxlEncodeChannel channel2 = group.Channels[first + 2];
        int width = channel0.Width;
        var costs = new JxlModularCost[group.Channels.Count];
        for (int c = 0; c < costs.Length; c++)
        {
            costs[c] =
                c >= first && c < first + 3 ? new JxlModularCost() : JxlModularCost.Of(group.Channels[c], cancellationToken);
        }

        int[] scratch = new int[checked(6 * width)];
        int tries = effort switch
        {
            5 => 3,
            6 => 4,
            _ => RctTypes.Length,
        };
        int bestType = 0;
        float bestCost = float.MaxValue;
        foreach (byte type in RctTypes[..tries])
        {
            Span<int> rows = scratch.AsSpan(0, 3 * width);
            Span<int> rowsAbove = scratch.AsSpan(3 * width);
            for (int c = 0; c < 3; c++)
            {
                costs[first + c].Clear();
            }

            for (int y = 0; y < channel0.Height; y++)
            {
                if (y % JxlForwardRct.RowsPerCheck == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                JxlForwardRct.TransformRow(
                    type,
                    channel0.Row(y),
                    channel1.Row(y),
                    channel2.Row(y),
                    rows[..width],
                    rows.Slice(width, width),
                    rows[(2 * width)..]
                );
                for (int c = 0; c < 3; c++)
                {
                    costs[first + c].AddRow(y == 0 ? [] : rowsAbove.Slice(c * width, width), rows.Slice(c * width, width));
                }

                Span<int> swap = rowsAbove;
                rowsAbove = rows;
                rows = swap;
            }

            float cost = JxlModularCost.Total(costs);
            if (cost < bestCost)
            {
                bestType = type;
                bestCost = cost;
            }
        }

        return bestType;
    }
}
