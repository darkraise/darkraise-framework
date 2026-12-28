using Darkraise.Audio.Mpeg;

namespace Darkraise.Audio.Aac;

/// <summary>
/// Makes two channels of the frequencies of one: mixes them, as the frame tells, with a copy that is blurred in time so that it is unlike
/// the first.
/// </summary>
internal sealed class StereoMaker
{
    private const int Steps = SbrChannel.Steps,
        KnownSteps = SbrChannel.KnownSteps,
        All = SbrFilters.AllBands,
        Bands = StereoFrame.Bands,
        // The three lowest frequencies are split into ten parts; the others follow.
        SplitBands = 3,
        SplitParts = 10,
        Parts = SplitParts + All - SplitBands,
        // The parts that are blurred by filters, and those that are later by 14 steps, not one.
        BlurredParts = 30,
        LateParts = 42,
        Late = 14,
        Reach = 6,
        Links = 3;

    private static readonly byte[] s_bands = BandsOfParts();
    private static readonly float[] s_eight =
    [
        0.00746082949812f,
        0.02270420949825f,
        0.04546865930473f,
        0.07266113929591f,
        0.09885108575264f,
        0.11793710567217f,
        0.125f,
    ];
    private static readonly float[] s_two = [0, 0.01899487526049f, 0, -0.07293139167538f, 0, 0.30596630545168f, 0.5f];
    private static readonly int[] s_delays = [3, 4, 5];
    private static readonly double[] s_fractions = [0.43, 0.75, 0.347];
    private static readonly double[] s_strengths = [0.65143905753106, 0.56471812200776, 0.48954165955695];

    // By part: a wave for each of the links, and before them that of the input.
    private static readonly float[] s_turnReal = Turns(Math.Cos);
    private static readonly float[] s_turnImaginary = Turns(Math.Sin);

    private readonly StereoFrame _frame = new();

    // The lowest frequencies, by step, from the last six of the frame before.
    private readonly float[] _lowReal = new float[SplitBands * (Reach + KnownSteps)];
    private readonly float[] _lowImaginary = new float[SplitBands * (Reach + KnownSteps)];

    // The parts, by step, from the last 14 of the frame before.
    private readonly float[] _real = new float[(Late + Steps) * Parts];
    private readonly float[] _imaginary = new float[(Late + Steps) * Parts];
    private readonly float[] _firstReal = new float[Steps * Parts];
    private readonly float[] _firstImaginary = new float[Steps * Parts];
    private readonly float[] _blurredReal = new float[Steps * Parts];
    private readonly float[] _blurredImaginary = new float[Steps * Parts];

    // What each link of the filters keeps, by the place in a ring of eight steps.
    private readonly float[] _linkReal = new float[Links * 8 * BlurredParts];
    private readonly float[] _linkImaginary = new float[Links * 8 * BlurredParts];
    private int _ring;

    private readonly float[] _peaks = new float[Bands];
    private readonly float[] _powers = new float[Bands];
    private readonly float[] _drops = new float[Bands];

    // By band: how much of the sound goes to the left and to the right, and then of the blurred one.
    private readonly float[] _mix = new float[4 * Bands];
    private readonly float[] _mixStep = new float[4 * Bands];
    private bool _hasMix;

    /// <summary>The frequencies of the second channel.</summary>
    internal float[] Real { get; } = new float[Steps * All];

    /// <summary>The same, a quarter of a wave later.</summary>
    internal float[] Imaginary { get; } = new float[Steps * All];

    internal bool TryRead(ref MpegBits bits) => _frame.TryRead(ref bits);

    /// <summary>Makes the second channel, and changes the first.</summary>
    /// <param name="real">The frequencies of the one channel, and then of the first.</param>
    /// <param name="imaginary">The same, a quarter of a wave later.</param>
    /// <param name="isRead">Whether the frame has values.</param>
    internal void Run(float[] real, float[] imaginary, bool isRead)
    {
        Split(real, _lowReal, _real);
        Split(imaginary, _lowImaginary, _imaginary);
        SplitLow();
        Blur();
        if (!_frame.IsReady)
        {
            _hasMix = false;
            real.AsSpan(0, Real.Length).CopyTo(Real);
            imaginary.AsSpan(0, Imaginary.Length).CopyTo(Imaginary);
            return;
        }

        int start = 0;
        for (int i = 0; isRead && i < _frame.TimeCount; i++)
        {
            FindMix(i, _frame.Ends[i] + 1 - start);
            for (; start <= _frame.Ends[i]; start++)
                Mix(start, true);
        }

        if (!_hasMix)
        {
            // As long as nothing was told, both channels are the same.
            for (int b = 0; b < Bands; b++)
                (_mix[4 * b], _mix[4 * b + 1], _mix[4 * b + 2], _mix[4 * b + 3]) = (1, 1, 0, 0);
        }

        for (; start < Steps; start++)
            Mix(start, false);
        Unite(_firstReal, real);
        Unite(_firstImaginary, imaginary);
        Unite(_blurredReal, Real);
        Unite(_blurredImaginary, Imaginary);
    }

    internal void Forget()
    {
        foreach (
            float[] values in (float[][])
                [_lowReal, _lowImaginary, _real, _imaginary, _linkReal, _linkImaginary, _peaks, _powers, _drops]
        )
            Array.Clear(values);
        _hasMix = false;
        _frame.Forget();
    }

    private static void Split(float[] all, float[] low, float[] parts)
    {
        Array.Copy(low, Steps * SplitBands, low, 0, Reach * SplitBands);
        for (int i = 0; i < KnownSteps; i++)
            all.AsSpan(i * All, SplitBands).CopyTo(low.AsSpan((Reach + i) * SplitBands));
        Array.Copy(parts, Steps * Parts, parts, 0, Late * Parts);
        for (int i = 0; i < Steps; i++)
            all.AsSpan(i * All + SplitBands, All - SplitBands).CopyTo(parts.AsSpan((Late + i) * Parts + SplitParts));
    }

    private void SplitLow()
    {
        Span<float> real = stackalloc float[8],
            imaginary = stackalloc float[8];
        for (int i = 0; i < Steps; i++)
        {
            int middle = (Reach + i) * SplitBands;
            Span<float> toReal = _real.AsSpan((Late + i) * Parts, SplitParts),
                toImaginary = _imaginary.AsSpan((Late + i) * Parts, SplitParts);
            for (int q = 0; q < 8; q++)
            {
                (real[q], imaginary[q]) = (_lowReal[middle] * s_eight[Reach], _lowImaginary[middle] * s_eight[Reach]);
                for (int m = 1; m <= Reach; m++)
                {
                    (float sin, float cos) = MathF.SinCos(MathF.PI / 4 * (q + 0.5f) * m);
                    int past = middle - m * SplitBands,
                        next = middle + m * SplitBands;
                    float sumReal = (_lowReal[past] + _lowReal[next]) * cos,
                        sumImaginary = (_lowImaginary[past] + _lowImaginary[next]) * cos;
                    sumReal -= (_lowImaginary[past] - _lowImaginary[next]) * sin;
                    sumImaginary += (_lowReal[past] - _lowReal[next]) * sin;
                    real[q] += sumReal * s_eight[Reach - m];
                    imaginary[q] += sumImaginary * s_eight[Reach - m];
                }
            }

            Arrange(real, toReal);
            Arrange(imaginary, toImaginary);
            Halve(_lowReal, middle, toReal);
            Halve(_lowImaginary, middle, toImaginary);
        }

        static void Arrange(ReadOnlySpan<float> from, Span<float> to) =>
            (to[0], to[1], to[2], to[3], to[4], to[5]) = (
                from[6],
                from[7],
                from[0],
                from[1],
                from[2] + from[5],
                from[3] + from[4]
            );

        static void Halve(float[] low, int middle, Span<float> to)
        {
            for (int k = 1; k < SplitBands; k++)
            {
                float even = low[middle + k] * s_two[Reach],
                    odd = 0;
                for (int m = 1; m <= Reach; m += 2)
                    odd += (low[middle + k - m * SplitBands] + low[middle + k + m * SplitBands]) * s_two[Reach - m];
                // The second frequency runs backwards.
                (to[4 + 2 * k], to[5 + 2 * k]) = k == 1 ? (even - odd, even + odd) : (even + odd, even - odd);
            }
        }
    }

    private void Blur()
    {
        Span<float> powers = stackalloc float[Bands],
            gains = stackalloc float[Bands];
        for (int i = 0; i < Steps; i++)
        {
            int at = (Late + i) * Parts;
            powers.Clear();
            for (int k = 0; k < Parts; k++)
                powers[s_bands[k]] += _real[at + k] * _real[at + k] + _imaginary[at + k] * _imaginary[at + k];
            for (int b = 0; b < Bands; b++)
            {
                // A sudden sound is not to be heard again.
                _peaks[b] = Math.Max(0.76592833836465f * _peaks[b], powers[b]);
                _powers[b] += 0.25f * (powers[b] - _powers[b]);
                _drops[b] += 0.25f * (_peaks[b] - powers[b] - _drops[b]);
                float drop = 1.5f * _drops[b];
                gains[b] = drop > _powers[b] ? _powers[b] / drop : 1;
            }

            for (int k = 0; k < BlurredParts; k++)
                Blur(i, k, gains[s_bands[k]]);
            for (int k = BlurredParts; k < Parts; k++)
            {
                int from = at + k - (k < LateParts ? Late : 1) * Parts;
                float gain = gains[s_bands[k]];
                (_blurredReal[i * Parts + k], _blurredImaginary[i * Parts + k]) = (_real[from] * gain, _imaginary[from] * gain);
            }

            _ring = (_ring + 1) & 7;
        }
    }

    private void Blur(int step, int part, float gain)
    {
        const int Later = 2;
        int from = (Late + step - Later) * Parts + part,
            turn = part * (Links + 1);
        float fade = Math.Clamp(1 - 0.05f * (part - SplitParts), 0, 1);
        (float real, float imaginary) = Turn(_real[from], _imaginary[from], turn);
        for (int link = 0; link < Links; link++)
        {
            int row = link * 8 * BlurredParts + part;
            int past = row + ((_ring - s_delays[link]) & 7) * BlurredParts,
                now = row + _ring * BlurredParts;
            (float pastReal, float pastImaginary) = Turn(_linkReal[past], _linkImaginary[past], turn + 1 + link);
            float strength = (float)s_strengths[link] * fade;
            real += strength * pastReal;
            imaginary += strength * pastImaginary;
            (_linkReal[now], _linkImaginary[now]) = (real, imaginary);
            (real, imaginary) = (pastReal - strength * real, pastImaginary - strength * imaginary);
        }

        (_blurredReal[step * Parts + part], _blurredImaginary[step * Parts + part]) = (real * gain, imaginary * gain);
    }

    private static (float, float) Turn(float real, float imaginary, int turn)
    {
        (float cos, float sin) = (s_turnReal[turn], s_turnImaginary[turn]);
        return (real * cos - imaginary * sin, real * sin + imaginary * cos);
    }

    // Finds the shares at the end of a time, and how they go there.
    private void FindMix(int time, int steps)
    {
        ReadOnlySpan<byte> coarse = [0, 2, 4, 7, 10, 14, 18, 25],
            fine = [0, 2, 4, 6, 8, 10, 13, 16, 19, 22, 25, 30, 35, 40, 45, 50];
        ReadOnlySpan<double> likenesses = [1, 0.937, 0.84118, 0.60092, 0.36764, 0, -0.589, -1];
        for (int b = 0; b < Bands; b++)
        {
            int pan = _frame.Pans[time][b];
            double ratio = Math.Pow(10, Math.Sign(pan) * (_frame.IsFine ? fine : coarse)[Math.Abs(pan)] / 20.0),
                likeness = likenesses[_frame.Likenesses[time][b]];
            double[] mix = _frame.IsOtherMix ? OtherMix(ratio, Math.Max(likeness, 0.05)) : MixOf(ratio, likeness);
            for (int i = 0; i < 4; i++)
            {
                if (!_hasMix)
                    _mix[4 * b + i] = (float)mix[i];
                _mixStep[4 * b + i] = ((float)mix[i] - _mix[4 * b + i]) / steps;
            }
        }

        _hasMix = true;
    }

    private static double[] MixOf(double ratio, double likeness)
    {
        double right = Math.Sqrt(2 / (1 + ratio * ratio)),
            left = ratio * right,
            angle = Math.Acos(likeness) / 2,
            turn = angle * (right - left) / Math.Sqrt(2);
        return
        [
            left * Math.Cos(turn + angle),
            right * Math.Cos(turn - angle),
            left * Math.Sin(turn + angle),
            right * Math.Sin(turn - angle),
        ];
    }

    private static double[] OtherMix(double ratio, double likeness)
    {
        double angle = Math.Atan2(2 * ratio * likeness, ratio * ratio - 1) / 2,
            sum = ratio + 1 / ratio,
            share = Math.Sqrt(1 + (4 * likeness * likeness - 4) / (sum * sum)),
            turn = Math.Atan(Math.Sqrt((1 - share) / (1 + share))),
            root = Math.Sqrt(2);
        if (angle < 0)
            angle += Math.PI / 2;
        return
        [
            root * Math.Cos(angle) * Math.Cos(turn),
            root * Math.Sin(angle) * Math.Cos(turn),
            -root * Math.Sin(angle) * Math.Sin(turn),
            root * Math.Cos(angle) * Math.Sin(turn),
        ];
    }

    private void Mix(int step, bool isMoving)
    {
        for (int i = 0; isMoving && i < _mix.Length; i++)
            _mix[i] += _mixStep[i];
        int from = (Late + step) * Parts,
            to = step * Parts;
        for (int k = 0; k < Parts; k++)
        {
            ReadOnlySpan<float> mix = _mix.AsSpan(4 * s_bands[k], 4);
            (_firstReal[to + k], _blurredReal[to + k]) = Mix(_real[from + k], _blurredReal[to + k], mix);
            (_firstImaginary[to + k], _blurredImaginary[to + k]) = Mix(_imaginary[from + k], _blurredImaginary[to + k], mix);
        }

        static (float, float) Mix(float sound, float blurred, ReadOnlySpan<float> mix) =>
            (sound * mix[0] + blurred * mix[2], sound * mix[1] + blurred * mix[3]);
    }

    private static void Unite(ReadOnlySpan<float> parts, Span<float> all)
    {
        for (int i = 0; i < Steps; i++)
        {
            ReadOnlySpan<float> from = parts.Slice(i * Parts, Parts);
            Span<float> to = all.Slice(i * All, All);
            to[0] = from[0] + from[1] + from[2] + from[3] + from[4] + from[5];
            to[1] = from[6] + from[7];
            to[2] = from[8] + from[9];
            from[SplitParts..].CopyTo(to[SplitBands..]);
        }
    }

    private static byte[] BandsOfParts()
    {
        byte[] bands = new byte[Parts];
        ReadOnlySpan<byte> low = [1, 0, 0, 1, 2, 3, 4, 5, 6, 7],
            ends = [4, 5, 6, 7, 8, 9, 11, 14, 18, 23, 35, 64];
        low.CopyTo(bands);
        for (int k = SplitBands, band = 0; k < All; k++)
        {
            if (k >= ends[band])
                band++;
            bands[k + SplitParts - SplitBands] = (byte)(8 + band);
        }

        return bands;
    }

    private static float[] Turns(Func<double, double> wave)
    {
        ReadOnlySpan<double> low = [-3, -1, 1, 3, 5, 7, 10, 14, 18, 22];
        float[] turns = new float[BlurredParts * (Links + 1)];
        for (int k = 0; k < BlurredParts; k++)
        {
            double middle = k < SplitParts ? low[k] / 8 : k - SplitParts + SplitBands + 0.5;
            for (int link = 0; link <= Links; link++)
                turns[k * (Links + 1) + link] = (float)wave(-Math.PI * middle * (link == 0 ? 0.39 : s_fractions[link - 1]));
        }

        return turns;
    }
}
