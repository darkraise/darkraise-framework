using Darkraise.Audio.Vorbis;

namespace Darkraise.Audio.Encoders;

/// <summary>How a frame is cut into windows. The values are those of AAC.</summary>
internal enum FrameWindows
{
    /// <summary>One long window.</summary>
    Long = 0,

    /// <summary>One that ends steeply, before short ones.</summary>
    Start = 1,

    /// <summary>Eight short windows.</summary>
    Short = 2,

    /// <summary>One that begins steeply, after short ones.</summary>
    Stop = 3,
}

/// <summary>
/// Cuts the sound of channels into frames that overlap by half, and turns them into frequencies. Where a sound begins suddenly, a frame
/// has eight short windows.
/// </summary>
internal sealed class SoundFrames
{
    /// <summary>How many samples each frame is behind the one before, and how many frequencies it has.</summary>
    internal const int Length = 1024;

    /// <summary>How many frequencies a short window has.</summary>
    internal const int ShortLength = 128;

    /// <summary>How many short windows a frame has.</summary>
    internal const int ShortCount = 8;

    // Where the short windows begin.
    private const int Flat = (Length - ShortLength) / 2;

    // Halves of a block.
    private const int FirstHalf = 0x0F,
        SecondHalf = 0xF0;

    private readonly int[] _places;
    private readonly float[] _rise;
    private readonly float[] _shortRise;
    private readonly bool _isAlwaysLong;
    private readonly SoundAttacks[] _attacks;

    // The block before, this one and the next one.
    private readonly float[][] _sound;
    private readonly Mdct _longTransform = new(2 * Length);
    private readonly Mdct _shortTransform = new(2 * ShortLength);
    private readonly float[] _windowed = new float[2 * Length];
    private int _marksBefore;
    private int _marks;

    /// <param name="places">For each channel its place in the interleaved samples.</param>
    /// <param name="rise">The first half of a long window.</param>
    /// <param name="shortRise">The first half of a short one.</param>
    /// <param name="isAlwaysLong">Whether there are no short windows.</param>
    internal SoundFrames(int[] places, float[] rise, float[] shortRise, bool isAlwaysLong)
    {
        (_places, _rise, _shortRise, _isAlwaysLong) = (places, rise, shortRise, isAlwaysLong);
        _attacks = [.. places.Select(_ => new SoundAttacks())];
        _sound = [.. places.Select(_ => new float[3 * Length])];
    }

    internal FrameWindows Windows { get; private set; }

    internal bool IsShort => Windows == FrameWindows.Short;

    /// <summary>Takes the block behind the next one, and chooses the windows of the frame that ends where the next one does.</summary>
    /// <param name="samples">The interleaved block.</param>
    /// <param name="channels">How many channels it has.</param>
    /// <param name="isFirst">Whether the frame is the first one, which has a long window.</param>
    internal void Advance(ReadOnlySpan<float> samples, int channels, bool isFirst = false)
    {
        int marks = 0;
        for (int c = 0; c < _places.Length; c++)
        {
            float[] sound = _sound[c];
            sound.AsSpan(Length).CopyTo(sound);
            Span<float> next = sound.AsSpan(2 * Length);
            for (int i = 0; i < Length; i++)
                next[i] = samples[i * channels + _places[c]];
            marks |= _attacks[c].Find(next);
        }

        // An attack is in the short windows of the frame around its place.
        bool isShort = !_isAlwaysLong && !isFirst && ((_marks & FirstHalf) | (_marksBefore & SecondHalf)) != 0,
            isNextShort = !_isAlwaysLong && ((marks & FirstHalf) | (_marks & SecondHalf)) != 0,
            wasShort = !isFirst && Windows is (FrameWindows.Short or FrameWindows.Start);
        (_marksBefore, _marks) = (_marks, marks);
        Windows =
            isShort || wasShort && isNextShort ? FrameWindows.Short
            : isNextShort ? FrameWindows.Start
            : wasShort ? FrameWindows.Stop
            : FrameWindows.Long;
    }

    /// <summary>Gives the frequencies of a channel; short windows are behind each other.</summary>
    internal void Transform(int channel, Span<float> spectrum, float scale, float shortScale)
    {
        ReadOnlySpan<float> sound = _sound[channel];
        if (IsShort)
        {
            Span<float> part = _windowed.AsSpan(0, 2 * ShortLength);
            for (int i = 0; i < ShortCount; i++)
            {
                sound.Slice(Flat + i * ShortLength, 2 * ShortLength).CopyTo(part);
                Fade(part[..ShortLength], part[ShortLength..], _shortRise, _shortRise);
                _shortTransform.Forward(part, spectrum.Slice(i * ShortLength, ShortLength), shortScale);
            }

            return;
        }

        Span<float> all = _windowed;
        sound[..(2 * Length)].CopyTo(all);
        Span<float> rise = all[..Length],
            fall = all[Length..];
        bool isStart = Windows == FrameWindows.Start,
            isStop = Windows == FrameWindows.Stop;
        if (isStop)
        {
            rise[..Flat].Clear();
            rise = rise.Slice(Flat, ShortLength);
        }

        if (isStart)
        {
            fall[(Flat + ShortLength)..].Clear();
            fall = fall.Slice(Flat, ShortLength);
        }

        Fade(rise, fall, isStop ? _shortRise : _rise, isStart ? _shortRise : _rise);
        _longTransform.Forward(all, spectrum, scale);
    }

    private static void Fade(Span<float> rise, Span<float> fall, float[] rising, float[] falling)
    {
        for (int i = 0; i < rise.Length; i++)
            rise[i] *= rising[i];
        for (int i = 0; i < fall.Length; i++)
            fall[i] *= falling[^(i + 1)];
    }
}
