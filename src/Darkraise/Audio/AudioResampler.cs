using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Audio;

/// <summary>
/// Converts sound to another sample rate, without shifting it. What the lower of the two rates cannot hold is taken out first. Frames are
/// given to <see cref="Write"/>, and <see cref="Read"/> gives those that are done. One caller at a time uses it.
/// </summary>
public sealed class AudioResampler
{
    // How many zeros of the ideal filter are on each side of its middle, and how steep the filter falls to silence.
    private const int Crossings = 64;
    private const double Steepness = 9;

    // How much of the lower rate is kept: about 20 kHz of 44.1.
    private const double Kept = .955;
    private const int MostPhases = 1024;

    /// <summary>How many times one rate can be the other.</summary>
    internal const int MostRatio = 256;

    private readonly int _channels;
    private readonly long _up;
    private readonly long _down;
    private readonly int _reach;
    private readonly int _phases;
    private readonly float[] _taps;
    private readonly float[] _mixed;
    private readonly bool _isMixed;
    private float[][] _samples;
    private int _filled;

    // Frames in front of those that are held.
    private long _dropped;
    private long _written;
    private long _given;
    private bool _isFinished;

    /// <summary>Makes a converter.</summary>
    /// <param name="sourceRate">Frames per second of what is written.</param>
    /// <param name="targetRate">Frames per second of what is read.</param>
    /// <param name="channels">Samples per frame.</param>
    /// <exception cref="ArgumentOutOfRangeException">A number is not above 0, or one rate is more than 256 times the other.</exception>
    public AudioResampler(int sourceRate, int targetRate, int channels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sourceRate / MostRatio, targetRate, nameof(sourceRate));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(targetRate / MostRatio, sourceRate, nameof(targetRate));
        int common = (int)BigInteger.GreatestCommonDivisor(sourceRate, targetRate);
        (_channels, _up, _down) = (channels, targetRate / common, sourceRate / common);
        double band = Math.Min(1, (double)_up / _down) * Kept;
        // The products are added eight at a time.
        _reach = ((int)Math.Ceiling(Crossings / band) + 3) & ~3;
        _isMixed = _up > MostPhases;
        _phases = _isMixed ? MostPhases : (int)_up;
        _taps = MakeTaps(band);
        _mixed = new float[2 * _reach];
        _samples = new float[channels][];
        for (int c = 0; c < channels; c++)
            _samples[c] = new float[4 * _reach];
        // Silence in front of the first frame.
        (_filled, _dropped) = (_reach, -_reach);
    }

    // For each place between two frames the filter, and one more place to mix the last with.
    private float[] MakeTaps(double band)
    {
        int length = 2 * _reach;
        float[] taps = new float[(_phases + 1) * length];
        double top = Bessel(Steepness);
        for (int p = 0; p <= _phases; p++)
        {
            Span<float> own = taps.AsSpan(p * length, length);
            double sum = 0;
            for (int i = 0; i < length; i++)
            {
                double at = i - (_reach - 1) - (double)p / _phases,
                    part = at / _reach,
                    turn = Math.PI * at * band,
                    value = Math.Abs(part) >= 1
                        ? 0
                        : (turn == 0 ? 1 : Math.Sin(turn) / turn) * Bessel(Steepness * Math.Sqrt(1 - part * part)) / top;
                own[i] = (float)value;
                sum += value;
            }

            foreach (ref float tap in own)
                tap = (float)(tap / sum);
        }

        return taps;
    }

    // The modified Bessel function of order 0, which the window of Kaiser is made of.
    private static double Bessel(double value)
    {
        double sum = 1,
            term = 1;
        for (int i = 1; term > sum * 1e-12; i++)
        {
            term *= value / (2 * i) * (value / (2 * i));
            sum += term;
        }

        return sum;
    }

    /// <summary>Takes the next frames.</summary>
    /// <param name="samples">Their samples, interleaved.</param>
    /// <exception cref="ArgumentException">The last frame lacks samples.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Finish"/> has been called.</exception>
    public void Write(ReadOnlySpan<float> samples)
    {
        if (_isFinished)
            throw new InvalidOperationException("The sound has been finished.");
        if (samples.Length % _channels != 0)
            throw new ArgumentException("The samples are not whole frames.", nameof(samples));
        int count = samples.Length / _channels;
        MakeRoom(count);
        for (int c = 0; c < _channels; c++)
        {
            Span<float> own = _samples[c].AsSpan(_filled, count);
            for (int i = 0; i < own.Length; i++)
                own[i] = samples[i * _channels + c];
        }

        _filled += count;
        _written += count;
    }

    /// <summary>Tells that no more comes, so that the end can be read. Calling it again does nothing.</summary>
    public void Finish()
    {
        if (_isFinished)
            return;
        _isFinished = true;
        MakeRoom(_reach);
        foreach (float[] samples in _samples)
            samples.AsSpan(_filled, _reach).Clear();
        _filled += _reach;
    }

    /// <summary>Gives the next frames that are done.</summary>
    /// <param name="samples">Gets their samples, interleaved.</param>
    /// <returns>How many frames; 0 when there are none until more is written, or at the end.</returns>
    public int Read(Span<float> samples)
    {
        int most = samples.Length / _channels,
            count = 0,
            length = 2 * _reach;
        // As long as the source, rounded up to a whole frame.
        long end = _isFinished ? Scale(_written, _up, _down) : long.MaxValue;
        for (; count < most && _given < end; count++, _given++)
        {
            Int128 place = _given * (Int128)_down;
            long at = (long)(place / _up),
                rest = (long)(place % _up);
            int start = (int)(at - (_reach - 1) - _dropped);
            if (start + length > _filled)
                break;
            ReadOnlySpan<float> taps = TapsAt(rest);
            for (int c = 0; c < _channels; c++)
                samples[count * _channels + c] = Sum(taps, _samples[c].AsSpan(start, length));
        }

        return count;
    }

    private static long Scale(long value, long up, long down) => (long)((value * (Int128)up + down - 1) / down);

    private ReadOnlySpan<float> TapsAt(long rest)
    {
        int length = 2 * _reach;
        if (!_isMixed)
            return _taps.AsSpan((int)rest * length, length);
        double place = (double)rest / _up * _phases;
        int phase = (int)place;
        float share = (float)(place - phase);
        ReadOnlySpan<float> first = _taps.AsSpan(phase * length, length),
            second = _taps.AsSpan((phase + 1) * length, length);
        for (int i = 0; i < _mixed.Length; i++)
            _mixed[i] = first[i] + share * (second[i] - first[i]);
        return _mixed;
    }

    /// <summary>Adds the products of two rows of one length, which is a multiple of eight, the same way on every processor.</summary>
    internal static float Sum(ReadOnlySpan<float> taps, ReadOnlySpan<float> samples)
    {
        ReadOnlySpan<Vector128<float>> first = MemoryMarshal.Cast<float, Vector128<float>>(taps),
            second = MemoryMarshal.Cast<float, Vector128<float>>(samples)[..first.Length];
        Vector128<float> even = Vector128<float>.Zero,
            odd = Vector128<float>.Zero;
        for (int i = 0; i + 1 < first.Length; i += 2)
        {
            even += first[i] * second[i];
            odd += first[i + 1] * second[i + 1];
        }

        even += odd;
        return even[0] + even[1] + (even[2] + even[3]);
    }

    // Drops the frames that no filter reaches any more.
    private void MakeRoom(int count)
    {
        long first = (long)(_given * (Int128)_down / _up) - (_reach - 1);
        int unused = (int)Math.Clamp(first - _dropped, 0, _filled);
        if (_filled + count <= _samples[0].Length)
            return;
        int size = Math.Max(_samples[0].Length, 2 * checked(_filled - unused + count));
        for (int c = 0; c < _channels; c++)
        {
            float[] next = size == _samples[c].Length ? _samples[c] : new float[size];
            _samples[c].AsSpan(unused, _filled - unused).CopyTo(next);
            _samples[c] = next;
        }

        _filled -= unused;
        _dropped += unused;
    }
}
