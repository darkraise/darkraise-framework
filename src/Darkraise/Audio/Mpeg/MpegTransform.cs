namespace Darkraise.Audio.Mpeg;

/// <summary>Makes of the 576 frequencies of a channel 18 samples for each of 32 bands, as minimp3 does.</summary>
internal sealed class MpegTransform
{
    private const int Bands = 32;
    private const int Length = 18;

    private static ReadOnlySpan<float> AliasUp =>
        [0.85749293f, 0.88174200f, 0.94962865f, 0.98331459f, 0.99551782f, 0.99916056f, 0.99989920f, 0.99999316f];

    private static ReadOnlySpan<float> AliasDown =>
        [0.51449576f, 0.47173197f, 0.31337745f, 0.18191320f, 0.09457419f, 0.04096558f, 0.01419856f, 0.00369997f];

    private static ReadOnlySpan<float> LongTwiddles =>
        [
            0.73727734f,
            0.79335334f,
            0.84339145f,
            0.88701083f,
            0.92387953f,
            0.95371695f,
            0.97629601f,
            0.99144486f,
            0.99904822f,
            0.67559021f,
            0.60876143f,
            0.53729961f,
            0.46174861f,
            0.38268343f,
            0.30070580f,
            0.21643961f,
            0.13052619f,
            0.04361938f,
        ];

    private static ReadOnlySpan<float> ShortTwiddles =>
        [0.79335334f, 0.92387953f, 0.99144486f, 0.60876143f, 0.38268343f, 0.13052619f];

    private static ReadOnlySpan<float> LongWindow =>
        [
            0.99904822f,
            0.99144486f,
            0.97629601f,
            0.95371695f,
            0.92387953f,
            0.88701083f,
            0.84339145f,
            0.79335334f,
            0.73727734f,
            0.04361938f,
            0.13052619f,
            0.21643961f,
            0.30070580f,
            0.38268343f,
            0.46174861f,
            0.53729961f,
            0.60876143f,
            0.67559021f,
        ];

    private static ReadOnlySpan<float> StopWindow =>
        [1, 1, 1, 1, 1, 1, 0.99144486f, 0.92387953f, 0.79335334f, 0, 0, 0, 0, 0, 0, 0.13052619f, 0.38268343f, 0.60876143f];

    private readonly float[] _overlap = new float[9 * Bands];

    internal void Reset() => Array.Clear(_overlap);

    /// <summary>Takes out of neighbouring bands what they have of each other.</summary>
    internal static void RemoveAliases(Span<float> samples, int bands)
    {
        for (int band = 0; band < bands; band++)
        {
            Span<float> own = samples.Slice(band * Length, 2 * Length);
            for (int i = 0; i < AliasUp.Length; i++)
            {
                float up = own[18 + i],
                    down = own[17 - i];
                own[18 + i] = up * AliasUp[i] - down * AliasDown[i];
                own[17 - i] = up * AliasDown[i] + down * AliasUp[i];
            }
        }
    }

    internal void ToBands(Span<float> samples, int blockType, int longBands)
    {
        ToLong(samples[..(longBands * Length)], _overlap, LongWindow);
        Span<float> rest = samples[(longBands * Length)..],
            overlap = _overlap.AsSpan(9 * longBands);
        if (blockType == MpegGranule.ShortBlocks)
            ToShort(rest, overlap);
        else
            ToLong(rest, overlap, blockType == MpegGranule.StopBlocks ? StopWindow : LongWindow);
        for (int band = 1; band < Bands; band += 2)
        {
            Span<float> own = samples.Slice(band * Length, Length);
            for (int i = 1; i < own.Length; i += 2)
                own[i] = -own[i];
        }
    }

    private static void ToLong(Span<float> samples, Span<float> overlaps, ReadOnlySpan<float> window)
    {
        Span<float> cosines = stackalloc float[9],
            sines = stackalloc float[9];
        for (int at = 0; at < samples.Length; at += Length)
        {
            Span<float> own = samples.Slice(at, Length),
                overlap = overlaps.Slice(at / 2, 9);
            cosines[0] = -own[0];
            sines[0] = own[17];
            for (int i = 0; i < 4; i++)
            {
                sines[8 - 2 * i] = own[4 * i + 1] - own[4 * i + 2];
                cosines[1 + 2 * i] = own[4 * i + 1] + own[4 * i + 2];
                sines[7 - 2 * i] = own[4 * i + 4] - own[4 * i + 3];
                cosines[2 + 2 * i] = -(own[4 * i + 3] + own[4 * i + 4]);
            }

            Transform9(cosines);
            Transform9(sines);
            sines[1] = -sines[1];
            sines[3] = -sines[3];
            sines[5] = -sines[5];
            sines[7] = -sines[7];
            for (int i = 0; i < 9; i++)
            {
                float before = overlap[i],
                    sum = cosines[i] * LongTwiddles[9 + i] + sines[i] * LongTwiddles[i];
                overlap[i] = cosines[i] * LongTwiddles[i] - sines[i] * LongTwiddles[9 + i];
                own[i] = before * window[i] - sum * window[9 + i];
                own[17 - i] = before * window[9 + i] + sum * window[i];
            }
        }
    }

    private static void Transform9(Span<float> y)
    {
        float s0 = y[0],
            s2 = y[2],
            s4 = y[4],
            s6 = y[6],
            s8 = y[8],
            t0 = s0 + s6 * 0.5f;
        s0 -= s6;
        float t4 = (s4 + s2) * 0.93969262f,
            t2 = (s8 + s2) * 0.76604444f;
        s6 = (s4 - s8) * 0.17364818f;
        s4 += s8 - s2;
        s2 = s0 - s4 * 0.5f;
        y[4] = s4 + s0;
        s8 = t0 - t2 + s6;
        s0 = t0 - t4 + t2;
        s4 = t0 + t4 - s6;

        float s1 = y[1],
            s3 = y[3] * 0.86602540f,
            s5 = y[5],
            s7 = y[7];
        t0 = (s5 + s1) * 0.98480775f;
        t4 = (s5 - s7) * 0.34202014f;
        t2 = (s1 + s7) * 0.64278761f;
        s1 = (s1 - s5 - s7) * 0.86602540f;
        s5 = t0 - s3 - t2;
        s7 = t4 - s3 - t0;
        s3 = t4 + s3 - t2;

        y[0] = s4 - s7;
        y[1] = s2 + s1;
        y[2] = s0 - s3;
        y[3] = s8 + s5;
        y[5] = s8 - s5;
        y[6] = s0 + s3;
        y[7] = s2 - s1;
        y[8] = s4 + s7;
    }

    private static void ToShort(Span<float> samples, Span<float> overlaps)
    {
        Span<float> before = stackalloc float[Length];
        for (int at = 0; at < samples.Length; at += Length)
        {
            Span<float> own = samples.Slice(at, Length),
                overlap = overlaps.Slice(at / 2, 9);
            own.CopyTo(before);
            overlap[..6].CopyTo(own);
            Transform12(before, own[6..], overlap[6..]);
            Transform12(before[1..], own[12..], overlap[6..]);
            Transform12(before[2..], overlap, overlap[6..]);
        }
    }

    private static void Transform12(ReadOnlySpan<float> x, Span<float> target, Span<float> overlap)
    {
        Span<float> cosines = stackalloc float[3],
            sines = stackalloc float[3];
        Transform3(-x[0], x[6] + x[3], x[12] + x[9], cosines);
        Transform3(x[15], x[12] - x[9], x[6] - x[3], sines);
        sines[1] = -sines[1];
        for (int i = 0; i < 3; i++)
        {
            float before = overlap[i],
                sum = cosines[i] * ShortTwiddles[3 + i] + sines[i] * ShortTwiddles[i];
            overlap[i] = cosines[i] * ShortTwiddles[i] - sines[i] * ShortTwiddles[3 + i];
            target[i] = before * ShortTwiddles[2 - i] - sum * ShortTwiddles[5 - i];
            target[5 - i] = before * ShortTwiddles[5 - i] + sum * ShortTwiddles[2 - i];
        }
    }

    private static void Transform3(float x0, float x1, float x2, Span<float> target)
    {
        float middle = x1 * 0.86602540f,
            edge = x0 - x2 * 0.5f;
        target[1] = x0 + x2;
        target[0] = edge + middle;
        target[2] = edge - middle;
    }
}
