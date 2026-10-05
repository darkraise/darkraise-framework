using Darkraise.Imaging.Ops.Paint.Inpainting;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint.Inpainting;

public sealed class RingSmoothingTests
{
    // Content-aware fill's private smoothing as it stood before it moved, kept verbatim so the shared
    // helper can be held to it bit for bit.
    private static void Reference(float[] err, float[] weights, int w, int h)
    {
        const int radius = 4;
        var smoothed = new float[err.Length];
        Span<double> acc = stackalloc double[4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = y * w + x;
            if (weights[i] == 0)
                continue;
            acc.Clear();
            double wsum = 0;
            for (int yy = Math.Max(0, y - radius); yy <= Math.Min(h - 1, y + radius); yy++)
            for (int xx = Math.Max(0, x - radius); xx <= Math.Min(w - 1, x + radius); xx++)
            {
                int j = yy * w + xx;
                if (weights[j] == 0)
                    continue;
                wsum += weights[j];
                for (int c = 0; c < 4; c++)
                    acc[c] += err[j * 4 + c] * weights[j];
            }
            for (int c = 0; c < 4; c++)
                smoothed[i * 4 + c] = (float)(acc[c] / wsum);
        }
        Array.Copy(smoothed, err, err.Length);
    }

    [Fact]
    public void FourChannels_MatchContentAwareFillsOriginalSmoothing_BitForBit()
    {
        const int w = 37,
            h = 23;
        var random = new Random(1234);
        var values = new float[w * h * 4];
        var weights = new float[w * h];
        for (int i = 0; i < w * h; i++)
        {
            if (random.NextDouble() < 0.3)
            {
                weights[i] = 1f;
                for (int c = 0; c < 4; c++)
                    values[i * 4 + c] = (float)(random.NextDouble() * 2 - 1);
            }
        }
        var expected = (float[])values.Clone();
        Reference(expected, (float[])weights.Clone(), w, h);

        RingSmoothing.LowPass(values, weights, w, h, channels: 4, radius: 4);

        Assert.Equal(expected, values);
    }

    [Fact]
    public void ThreeChannels_AverageOnlyWeightedNeighbours_AndZeroTheRest()
    {
        const int w = 5,
            h = 1;
        var values = new float[w * h * 3];
        var weights = new float[w * h];
        // Pixels 0 and 1 are weighted; 2..4 are not.
        weights[0] = 1f;
        weights[1] = 1f;
        values[0] = 0.2f;
        values[1] = 0.4f;
        values[2] = -1f;
        values[3] = 0.6f;
        values[4] = 0.8f;
        values[5] = 1f;
        values[6] = 9f; // weight zero: must come out zero, never leak into a neighbour
        values[7] = 9f;
        values[8] = 9f;

        RingSmoothing.LowPass(values, weights, w, h, channels: 3, radius: 1);

        Assert.Equal(0.4f, values[0], 6); // (0.2 + 0.6) / 2
        Assert.Equal(0.6f, values[1], 6); // (0.4 + 0.8) / 2
        Assert.Equal(0f, values[2], 6); // (-1 + 1) / 2
        Assert.Equal(0.4f, values[3], 6);
        Assert.Equal(0.6f, values[4], 6);
        Assert.Equal(0f, values[5], 6);
        for (int i = 6; i < values.Length; i++)
            Assert.Equal(0f, values[i]);
    }
}
