namespace Darkraise.Audio.Opus.Celt;

/// <summary>A filter that changes how strong a pitch is.</summary>
/// <param name="Period">After how many samples the sound repeats itself.</param>
/// <param name="Gain">How much of it is added.</param>
/// <param name="Kind">How soft the filter is, 0 to 2.</param>
internal readonly record struct CeltComb(int Period, float Gain, int Kind)
{
    /// <summary>Makes the pitch stronger, or weaker with gains below 0; the filter before fades into the next.</summary>
    internal static void Run(
        ReadOnlySpan<float> samples,
        int start,
        Span<float> target,
        CeltComb before,
        CeltComb next,
        bool isSmooth
    )
    {
        ReadOnlySpan<float> taps =
        [
            0.3066406250f,
            0.2170410156f,
            0.1296386719f,
            0.4638671875f,
            0.2680664062f,
            0,
            0.7998046875f,
            0.1000976562f,
            0,
        ];
        ReadOnlySpan<float> window = CeltTables.Window;
        if (before.Gain == 0 && next.Gain == 0)
        {
            samples.Slice(start, target.Length).CopyTo(target);
            return;
        }

        int first = Math.Max(before.Period, CeltPitch.LeastPeriod),
            second = Math.Max(next.Period, CeltPitch.LeastPeriod),
            i = 0;
        ReadOnlySpan<float> firstTaps = taps.Slice(3 * before.Kind, 3),
            secondTaps = taps.Slice(3 * next.Kind, 3);
        float a = before.Gain * firstTaps[0],
            b = before.Gain * firstTaps[1],
            c = before.Gain * firstTaps[2],
            d = next.Gain * secondTaps[0],
            e = next.Gain * secondTaps[1],
            f = next.Gain * secondTaps[2];
        if (isSmooth && !(before.Gain == next.Gain && first == second && before.Kind == next.Kind))
        {
            for (; i < CeltTransform.Overlap; i++)
            {
                float share = window[i] * window[i];
                int one = start + i - first,
                    other = start + i - second;
                target[i] =
                    samples[start + i]
                    + (1 - share) * a * samples[one]
                    + (1 - share) * b * (samples[one + 1] + samples[one - 1])
                    + (1 - share) * c * (samples[one + 2] + samples[one - 2])
                    + share * d * samples[other]
                    + share * e * (samples[other + 1] + samples[other - 1])
                    + share * f * (samples[other + 2] + samples[other - 2]);
            }
        }

        if (next.Gain == 0)
        {
            samples[(start + i)..(start + target.Length)].CopyTo(target[i..]);
            return;
        }

        for (; i < target.Length; i++)
        {
            int other = start + i - second;
            target[i] =
                samples[start + i]
                + d * samples[other]
                + e * (samples[other + 1] + samples[other - 1])
                + f * (samples[other + 2] + samples[other - 2]);
        }
    }
}
