using Darkraise.Audio.Vorbis;

namespace Darkraise.Audio.Aac;

/// <summary>Makes sound of the frequencies of a channel, each frame of which overlaps with the one before.</summary>
internal sealed class AacFilterBank
{
    private const int Length = AacChannel.Length,
        ShortLength = 128,
        // Where the short windows begin.
        Flat = (Length - ShortLength) / 2;

    // By shape: the first half of a window.
    private static readonly float[][] s_long = [Sine(Length), Kaiser(Length, 4)];
    private static readonly float[][] s_short = [Sine(ShortLength), Kaiser(ShortLength, 6)];

    /// <summary>The first half of a long window that is a sine.</summary>
    internal static float[] LongSine => s_long[0];

    /// <summary>The first half of a short window that is a sine.</summary>
    internal static float[] ShortSine => s_short[0];

    private readonly Imdct _longTransform = new(2 * Length);
    private readonly Imdct _shortTransform = new(2 * ShortLength);
    private readonly float[] _block = new float[2 * Length];
    private readonly float[] _shortBlock = new float[2 * ShortLength];

    /// <summary>Adds a frame.</summary>
    /// <param name="spectrum">Its frequencies.</param>
    /// <param name="windows">Its windows.</param>
    /// <param name="past">What the frame before left over, and then what this one does.</param>
    /// <param name="pastShape">The shape of the windows before.</param>
    /// <param name="sound">The 1,024 samples.</param>
    internal void Run(ReadOnlySpan<float> spectrum, AacWindows windows, float[] past, int pastShape, Span<float> sound)
    {
        Span<float> block = _block;
        if (windows.IsShort)
        {
            block.Clear();
            for (int i = 0; i < 8; i++)
            {
                _shortTransform.Inverse(spectrum.Slice(i * ShortLength, ShortLength), _shortBlock);
                Rise(_shortBlock, s_short[i == 0 ? pastShape : windows.Shape]);
                Fall(_shortBlock.AsSpan(ShortLength), s_short[windows.Shape]);
                Span<float> place = block.Slice(Flat + i * ShortLength, 2 * ShortLength);
                for (int j = 0; j < place.Length; j++)
                    place[j] += _shortBlock[j];
            }

            Finish(1f / ShortLength, past, sound);
            return;
        }

        _longTransform.Inverse(spectrum, block);
        Span<float> second = block[Length..];
        if (windows.Sequence == AacWindows.Stop)
        {
            block[..Flat].Clear();
            Rise(block.Slice(Flat, ShortLength), s_short[pastShape]);
        }
        else
        {
            Rise(block[..Length], s_long[pastShape]);
        }

        if (windows.Sequence == AacWindows.Start)
        {
            Fall(second.Slice(Flat, ShortLength), s_short[windows.Shape]);
            second[(Flat + ShortLength)..].Clear();
        }
        else
        {
            Fall(second, s_long[windows.Shape]);
        }

        Finish(1f / Length, past, sound);
    }

    private void Finish(float scale, float[] past, Span<float> sound)
    {
        scale /= 32768;
        for (int i = 0; i < Length; i++)
        {
            sound[i] = past[i] + _block[i] * scale;
            past[i] = _block[Length + i] * scale;
        }
    }

    private static void Rise(Span<float> values, float[] window)
    {
        for (int i = 0; i < window.Length; i++)
            values[i] *= window[i];
    }

    private static void Fall(Span<float> values, float[] window)
    {
        for (int i = 0; i < window.Length; i++)
            values[i] *= window[window.Length - 1 - i];
    }

    private static float[] Sine(int length) =>
        [.. Enumerable.Range(0, length).Select(i => (float)Math.Sin(Math.PI / (2 * length) * (i + 0.5)))];

    private static float[] Kaiser(int length, double alpha)
    {
        double[] sums = new double[length + 1];
        double sum = 0;
        for (int i = 0; i <= length; i++)
        {
            double place = 2.0 * i / length - 1;
            sums[i] = sum += Bessel(Math.PI * alpha * Math.Sqrt(1 - place * place));
        }

        return [.. sums.Take(length).Select(part => (float)Math.Sqrt(part / sum))];
    }

    private static double Bessel(double x)
    {
        double sum = 1,
            part = 1;
        for (int i = 1; part > sum * 1e-17; i++)
        {
            part *= x / 2 / i * (x / 2 / i);
            sum += part;
        }

        return sum;
    }
}
