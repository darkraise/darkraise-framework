// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_noise.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// ConvolveNoiseStage then AddNoiseStage: the three random planes high-passed (border 2, mirrored), then added to the X,
// Y and B planes with a strength the noise LUT gives for each pixel's red and green intensity (the caller skips a LUT
// without noise, as AddNoiseStage does). Highway's MulAdd is fused, as in JxlDct.
internal static class JxlNoiseStage
{
    public static void Apply(
        JxlNoise noise,
        float ytox,
        float ytob,
        float[][] color,
        float[][] random,
        int width,
        int height,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        for (int c = 0; c < 3; c++)
        {
            Convolve(random[c], width, height, budget, cancellationToken);
        }

        const float Half = 0.5f;
        const float NormConst = 0.22f;
        const float RgCorr = 0.9921875f;
        const float RgnCorr = 0.0078125f;
        float[] lut = noise.Lut;
        long count = (long)width * height;
        for (long i = 0; i < count; i++)
        {
            if ((i & 0xFFFF) == 0)
            {
                JxlCheckpoints.Check(JxlCheckpoint.Noise, i, cancellationToken);
            }

            float vx = color[0][i];
            float vy = color[1][i];
            float vb = color[2][i];
            float strengthG = Strength(lut, (vy - vx) * Half);
            float strengthR = Strength(lut, (vy + vx) * Half);
            float rndR = random[0][i] * NormConst;
            float rndG = random[1][i] * NormConst;
            float rndCor = random[2][i] * NormConst;
            float redNoise = strengthR * MathF.FusedMultiplyAdd(RgnCorr, rndR, RgCorr * rndCor);
            float greenNoise = strengthG * MathF.FusedMultiplyAdd(RgnCorr, rndG, RgCorr * rndCor);
            float rgNoise = redNoise + greenNoise;
            color[0][i] = MathF.FusedMultiplyAdd(ytox, rgNoise, redNoise - greenNoise) + vx;
            color[1][i] = vy + rgNoise;
            color[2][i] = MathF.FusedMultiplyAdd(ytob, rgNoise, vb);
        }
    }

    // ConvolveNoiseStage: 4 x (1 - the 5x5 box kernel), the sum of the 24 neighbours in the stage's order.
    private static void Convolve(
        float[] plane,
        int width,
        int height,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        float[] input = JxlStageBorders.Padded(plane, width, height, 2, budget);
        int stride = width + 4;
        for (int y = 0; y < height; y++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.NoiseRow, y, cancellationToken);
            int r0 = (y * stride) + 2;
            int r1 = r0 + stride;
            int r2 = r1 + stride;
            int r3 = r2 + stride;
            int r4 = r3 + stride;
            for (int x = 0; x < width; x++)
            {
                float others = 0;
                for (int i = -2; i <= 2; i++)
                {
                    others += input[r0 + x + i];
                    others += input[r1 + x + i];
                    others += input[r3 + x + i];
                    others += input[r4 + x + i];
                }

                others += input[r2 + x - 2];
                others += input[r2 + x - 1];
                others += input[r2 + x + 1];
                others += input[r2 + x + 2];
                plane[(y * width) + x] = MathF.FusedMultiplyAdd(others, 0.16f, input[r2 + x] * -3.84f);
            }
        }

        budget.Release(input);
    }

    // NoiseStrength over StrengthEvalLut: the LUT interpolated at x x 6, clamped to [0, 1]. A NaN intensity reads the
    // first entry, where libjxl's lookup is undefined.
    private static float Strength(float[] lut, float x)
    {
        const int Scale = JxlNoise.NumPoints - 2;
        float scaled = x * Scale > 0 ? x * Scale : 0;
        float floor = MathF.Floor(scaled);
        float frac = scaled - floor;
        if (scaled >= Scale + 1)
        {
            floor = Scale;
            frac = 1;
        }

        int index = (int)floor;
        float low = lut[index];
        float high = lut[index + 1];
        float value = MathF.FusedMultiplyAdd(high - low, frac, low);
        float clamped = MathF.Min(value, 1.0f);
        return clamped > 0 ? clamped : 0;
    }
}
