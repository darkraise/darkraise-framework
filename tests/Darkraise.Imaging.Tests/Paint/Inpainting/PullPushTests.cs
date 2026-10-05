using Darkraise.Imaging.Ops.Paint.Inpainting;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint.Inpainting;

public sealed class PullPushTests
{
    [Fact]
    public void AHoleInAFlatFieldFillsWithThatValue()
    {
        const int w = 16,
            h = 16;
        var values = new float[w * h];
        var weights = new float[w * h];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = 0.25f;
            weights[i] = 1f;
        }
        for (int y = 5; y < 11; y++)
        for (int x = 5; x < 11; x++)
        {
            values[y * w + x] = 0f;
            weights[y * w + x] = 0f;
        }

        PullPush.Fill(values, weights, w, h, channels: 1);

        foreach (var v in values)
            Assert.Equal(0.25f, v, 5);
    }

    [Fact]
    public void KnownPixelsAreNeverChanged()
    {
        const int w = 9,
            h = 7;
        var values = new float[w * h * 2];
        var weights = new float[w * h];
        for (int i = 0; i < w * h; i++)
        {
            values[i * 2] = i;
            values[i * 2 + 1] = -i;
            weights[i] = i % 3 == 0 ? 0f : 1f;
        }
        var before = (float[])values.Clone();

        PullPush.Fill(values, weights, w, h, channels: 2);

        for (int i = 0; i < w * h; i++)
            if (i % 3 != 0)
            {
                Assert.Equal(before[i * 2], values[i * 2]);
                Assert.Equal(before[i * 2 + 1], values[i * 2 + 1]);
            }
    }

    [Fact]
    public void AHoleInALinearRampLandsBetweenItsBorders()
    {
        const int w = 32,
            h = 8;
        var values = new float[w * h];
        var weights = new float[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            values[y * w + x] = x / (float)(w - 1);
            weights[y * w + x] = x is >= 12 and < 20 ? 0f : 1f;
        }

        PullPush.Fill(values, weights, w, h, channels: 1);

        float left = 11 / 31f,
            right = 20 / 31f;
        for (int y = 0; y < h; y++)
        for (int x = 12; x < 20; x++)
            Assert.InRange(values[y * w + x], left - 0.02f, right + 0.02f);
    }

    [Fact]
    public void TheHashIsAPureFunctionOfItsInputs()
    {
        Assert.Equal(InpaintHash.Mix(7, 1, 2, 3, 4, 5), InpaintHash.Mix(7, 1, 2, 3, 4, 5));
        Assert.NotEqual(InpaintHash.Mix(7, 1, 2, 3, 4, 5), InpaintHash.Mix(7, 1, 2, 3, 4, 6));
        for (int i = 0; i < 1000; i++)
            Assert.InRange(InpaintHash.Range(InpaintHash.Mix(1, i, 0, 0, 0, 0), -3, 3), -3, 3);
    }
}
