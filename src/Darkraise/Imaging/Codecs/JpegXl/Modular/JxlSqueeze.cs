// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/transform/squeeze.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Modular;

// The squeeze transform (squeeze.h and squeeze.cc): each step halves channels horizontally or vertically into averages
// and residuals; the inverse rebuilds each pair of samples from an average, a residual and the smooth tendency of the
// neighbouring averages. libjxl's vector track (FastUnsqueeze) gives the scalar track's results; only the scalar one
// is ported.
internal static class JxlSqueeze
{
    private const int MaxFirstPreviewSize = 8;

    // MetaSqueeze. Returns the samples undoing the steps writes.
    public static long MetaSqueeze(JxlModularImage image, List<JxlSqueezeParams> parameters, JxlDecodeBudget budget)
    {
        if (parameters.Count == 0)
        {
            DefaultParameters(parameters, image);
        }

        long samples = 0;
        var channels = image.Channels;
        foreach (var parameter in parameters)
        {
            CheckParameters(parameter, channels.Count);
            int beginC = parameter.BeginC;
            int endC = beginC + parameter.NumC - 1;
            if (beginC < image.MetaChannels)
            {
                if (endC >= image.MetaChannels)
                {
                    throw new MalformedFileException("A JPEG XL squeeze mixes meta and image channels.");
                }

                if (!parameter.InPlace)
                {
                    throw new MalformedFileException("A JPEG XL squeeze of meta channels keeps its residuals apart.");
                }

                image.MetaChannels += parameter.NumC;
            }

            int offset = parameter.InPlace ? endC + 1 : channels.Count;
            for (int c = beginC; c <= endC; c++)
            {
                var channel = channels[c];
                if (channel.HShift > 30 || channel.VShift > 30)
                {
                    throw new MalformedFileException("A JPEG XL image is squeezed more than 30 times.");
                }

                int w = channel.Width;
                int h = channel.Height;
                if (w == 0 || h == 0)
                {
                    throw new MalformedFileException("A JPEG XL squeeze names an empty channel.");
                }

                samples += (long)w * h;

                if (parameter.Horizontal)
                {
                    channel.Resize((w + 1) / 2, h, budget);
                    if (channel.HShift >= 0)
                    {
                        channel.HShift++;
                    }

                    w -= (w + 1) / 2;
                }
                else
                {
                    channel.Resize(w, (h + 1) / 2, budget);
                    if (channel.VShift >= 0)
                    {
                        channel.VShift++;
                    }

                    h -= (h + 1) / 2;
                }

                channels.Insert(offset + (c - beginC), JxlChannel.Placeholder(w, h, channel.HShift, channel.VShift));
            }
        }

        return samples;
    }

    // InvSqueeze: the steps undone last to first.
    public static void InvSqueeze(
        JxlModularImage image,
        List<JxlSqueezeParams> parameters,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        var channels = image.Channels;
        for (int i = parameters.Count - 1; i >= 0; i--)
        {
            var parameter = parameters[i];
            CheckParameters(parameter, channels.Count);
            int beginC = parameter.BeginC;
            int endC = beginC + parameter.NumC - 1;
            int offset = parameter.InPlace ? endC + 1 : channels.Count + beginC - endC - 1;
            if (beginC < image.MetaChannels)
            {
                if (image.MetaChannels <= parameter.NumC)
                {
                    throw new MalformedFileException("A JPEG XL squeeze of meta channels leaves none.");
                }

                image.MetaChannels -= parameter.NumC;
            }

            for (int c = beginC; c <= endC; c++)
            {
                long rc = (long)offset + c - beginC;
                if (rc >= channels.Count)
                {
                    throw new MalformedFileException("A JPEG XL squeeze has no residual channel.");
                }

                if (channels[c].Width < channels[(int)rc].Width || channels[c].Height < channels[(int)rc].Height)
                {
                    throw new MalformedFileException("A JPEG XL squeeze's residuals outsize its averages.");
                }

                if (parameter.Horizontal)
                {
                    InvHSqueeze(image, c, (int)rc, budget, cancellationToken);
                }
                else
                {
                    InvVSqueeze(image, c, (int)rc, budget, cancellationToken);
                }
            }

            image.RemoveChannels(offset, endC - beginC + 1, budget);
        }
    }

    // SmoothTendency.
    private static long SmoothTendency(long b, long a, long n)
    {
        long diff = 0;
        if (b >= a && a >= n)
        {
            diff = ((4 * b) - (3 * n) - a + 6) / 12;
            if (diff - (diff & 1) > 2 * (b - a))
            {
                diff = (2 * (b - a)) + 1;
            }

            if (diff + (diff & 1) > 2 * (a - n))
            {
                diff = 2 * (a - n);
            }
        }
        else if (b <= a && a <= n)
        {
            diff = ((4 * b) - (3 * n) - a - 6) / 12;
            if (diff + (diff & 1) < 2 * (b - a))
            {
                diff = (2 * (b - a)) - 1;
            }

            if (diff - (diff & 1) < 2 * (a - n))
            {
                diff = 2 * (a - n);
            }
        }

        return diff;
    }

    private static void InvHSqueeze(
        JxlModularImage image,
        int c,
        int rc,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        var input = image.Channels[c];
        var residual = image.Channels[rc];
        if (input.Width != (input.Width + residual.Width + 1) / 2 || input.Height != residual.Height)
        {
            throw new MalformedFileException("A JPEG XL horizontal squeeze has channels of the wrong sizes.");
        }

        if (residual.Width == 0)
        {
            input.HShift--;
            return;
        }

        var output = JxlChannel.Create(input.Width + residual.Width, input.Height, input.HShift - 1, input.VShift, budget);
        if (residual.Height != 0)
        {
            int[] r = residual.Pixels;
            int[] avg = input.Pixels;
            int[] o = output.Pixels;
            int inWidth = input.Width;
            int outWidth = output.Width;
            for (int y = 0; y < input.Height; y++)
            {
                JxlCheckpoints.Check(JxlCheckpoint.Squeeze, y, cancellationToken);
                int rowR = y * residual.Width;
                int rowIn = y * inWidth;
                int rowOut = y * outWidth;
                for (int x = 0; x < residual.Width; x++)
                {
                    long diffMinusTendency = r[rowR + x];
                    long average = avg[rowIn + x];
                    long nextAverage = x + 1 < inWidth ? avg[rowIn + x + 1] : average;
                    long left = x != 0 ? o[rowOut + (x << 1) - 1] : average;
                    long diff = diffMinusTendency + SmoothTendency(left, average, nextAverage);
                    long a = average + (diff / 2);
                    o[rowOut + (x << 1)] = unchecked((int)a);
                    o[rowOut + (x << 1) + 1] = unchecked((int)(a - diff));
                }

                if ((outWidth & 1) != 0)
                {
                    o[rowOut + outWidth - 1] = avg[rowIn + inWidth - 1];
                }
            }
        }

        input.Release(budget);
        image.Channels[c] = output;
    }

    private static void InvVSqueeze(
        JxlModularImage image,
        int c,
        int rc,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        var input = image.Channels[c];
        var residual = image.Channels[rc];
        if (input.Height != (input.Height + residual.Height + 1) / 2 || input.Width != residual.Width)
        {
            throw new MalformedFileException("A JPEG XL vertical squeeze has channels of the wrong sizes.");
        }

        if (residual.Height == 0)
        {
            input.VShift--;
            return;
        }

        var output = JxlChannel.Create(input.Width, input.Height + residual.Height, input.HShift, input.VShift - 1, budget);
        int width = input.Width;
        if (width != 0)
        {
            int[] r = residual.Pixels;
            int[] avg = input.Pixels;
            int[] o = output.Pixels;
            for (int y = 0; y < residual.Height; y++)
            {
                JxlCheckpoints.Check(JxlCheckpoint.Squeeze, y, cancellationToken);
                int rowAvg = y * width;
                int rowNext = (y + 1 < input.Height ? y + 1 : y) * width;
                int rowOut = (y << 1) * width;
                int rowNextOut = rowOut + width;
                for (int x = 0; x < width; x++)
                {
                    long average = avg[rowAvg + x];
                    long nextAverage = avg[rowNext + x];
                    long top = y > 0 ? o[rowOut - width + x] : average;
                    long diff = r[rowAvg + x] + SmoothTendency(top, average, nextAverage);
                    long value = average + (diff / 2);
                    o[rowOut + x] = unchecked((int)value);
                    o[rowNextOut + x] = unchecked((int)(value - diff));
                }
            }

            if ((output.Height & 1) != 0)
            {
                int y = input.Height - 1;
                Array.Copy(avg, y * width, o, (y << 1) * width, width);
            }
        }

        input.Release(budget);
        image.Channels[c] = output;
    }

    // DefaultSqueezeParameters.
    private static void DefaultParameters(List<JxlSqueezeParams> parameters, JxlModularImage image)
    {
        var channels = image.Channels;
        int meta = image.MetaChannels;
        int count = channels.Count - meta;
        if (count <= 0)
        {
            throw new MalformedFileException("A JPEG XL squeeze has no image channel to squeeze.");
        }

        long w = channels[meta].Width;
        long h = channels[meta].Height;
        bool wide = w > h;
        if (count > 2 && channels[meta + 1].Width == w && channels[meta + 1].Height == h)
        {
            parameters.Add(new JxlSqueezeParams(true, false, meta + 1, 2));
            parameters.Add(new JxlSqueezeParams(false, false, meta + 1, 2));
        }

        if (!wide && h > MaxFirstPreviewSize)
        {
            parameters.Add(new JxlSqueezeParams(false, true, meta, count));
            h = (h + 1) / 2;
        }

        while (w > MaxFirstPreviewSize || h > MaxFirstPreviewSize)
        {
            if (w > MaxFirstPreviewSize)
            {
                parameters.Add(new JxlSqueezeParams(true, true, meta, count));
                w = (w + 1) / 2;
            }

            if (h > MaxFirstPreviewSize)
            {
                parameters.Add(new JxlSqueezeParams(false, true, meta, count));
                h = (h + 1) / 2;
            }
        }
    }

    // CheckMetaSqueezeParams.
    private static void CheckParameters(JxlSqueezeParams parameter, int count)
    {
        long c1 = parameter.BeginC;
        long c2 = (long)parameter.BeginC + parameter.NumC - 1;
        if (c1 >= count || c2 >= count || c2 < c1)
        {
            throw new MalformedFileException("A JPEG XL squeeze names channels out of range.");
        }
    }
}
