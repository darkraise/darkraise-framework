using Darkraise.Media;

namespace Darkraise.Audio.Encoders;

/// <summary>
/// Encodes sound to the packets of one track, for a <see cref="MediaWriter"/>. Samples are given to <see cref="Write"/>, in pieces of
/// any length; after each one, and after <see cref="Finish"/>, <see cref="TryTake"/> gives the packets that are done. One caller at a
/// time uses it.
/// </summary>
public abstract class AudioPacketEncoder
{
    private readonly Queue<MediaPacket> _packets = new();
    private readonly AudioResampler? _resampler;
    private readonly float[] _resampled = [];
    private readonly float[] _block;
    private int _filled;
    private bool _isFinished;

    /// <param name="track">The track. Where it has another rate, the samples are converted to it.</param>
    /// <param name="sampleRate">The rate of the samples that are written.</param>
    /// <param name="blockFrames">How many frames <see cref="Encode"/> takes at once.</param>
    private protected AudioPacketEncoder(MediaTrack track, int sampleRate, int blockFrames)
    {
        (Track, SampleRate) = (track with { HasExactTimes = true }, sampleRate);
        _block = new float[blockFrames * track.Channels];
        if (track.SampleRate == sampleRate)
            return;
        if (sampleRate / AudioResampler.MostRatio > track.SampleRate || track.SampleRate / AudioResampler.MostRatio > sampleRate)
            throw new ArgumentOutOfRangeException(
                nameof(sampleRate),
                sampleRate,
                $"The codec has {track.SampleRate} samples a second, and the sound can have at most {AudioResampler.MostRatio} times fewer or more."
            );
        _resampler = new AudioResampler(sampleRate, track.SampleRate, track.Channels);
        _resampled = new float[_block.Length];
    }

    /// <summary>How many frames there have been, at the rate of the track.</summary>
    private protected long Frames { get; private set; }

    /// <summary>
    /// The track, as a <see cref="MediaWriter"/> takes it. After <see cref="Finish"/> its codec data also has what is known only then.
    /// </summary>
    public MediaTrack Track { get; private protected set; }

    /// <summary>Frames per second of the samples that are written. The track can have another rate, as Opus always has 48,000.</summary>
    public int SampleRate { get; }

    /// <summary>Samples per frame.</summary>
    public int Channels => Track.Channels;

    /// <summary>Makes an encoder.</summary>
    /// <param name="options">The codec and how it encodes.</param>
    /// <param name="sampleRate">Frames per second.</param>
    /// <param name="channels">Samples per frame, in the order of WAVE files.</param>
    /// <exception cref="ArgumentException">The codec does not have such a rate or so many channels.</exception>
    public static AudioPacketEncoder Create(AudioEncoderOptions options, int sampleRate, int channels)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        return options.Create(sampleRate, channels);
    }

    /// <summary>Encodes the next frames.</summary>
    /// <param name="samples">Their samples, interleaved, nominally from -1 to 1. What is no number is taken as silence.</param>
    /// <exception cref="ArgumentException">The last frame lacks samples.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Finish"/> has been called.</exception>
    public void Write(ReadOnlySpan<float> samples)
    {
        if (_isFinished)
            throw new InvalidOperationException("The sound has been finished.");
        if (samples.Length % Channels != 0)
            throw new ArgumentException("The samples are not whole frames.", nameof(samples));
        if (_resampler is null)
        {
            Take(samples);
            return;
        }

        const int FramesAtOnce = 1 << 14;
        Span<float> clean = new float[Math.Min(samples.Length, FramesAtOnce * Channels)];
        while (!samples.IsEmpty)
        {
            int count = Math.Min(samples.Length, clean.Length);
            Clean(samples[..count], clean);
            _resampler.Write(clean[..count]);
            Drain();
            samples = samples[count..];
        }
    }

    private void Drain()
    {
        while (_resampler?.Read(_resampled) is int count and > 0)
            Take(_resampled.AsSpan(0, count * Channels));
    }

    private void Take(ReadOnlySpan<float> samples)
    {
        Frames += samples.Length / Channels;
        while (!samples.IsEmpty)
        {
            int count = Math.Min(samples.Length, _block.Length - _filled);
            Clean(samples[..count], _block.AsSpan(_filled));
            _filled += count;
            samples = samples[count..];
            if (_filled == _block.Length)
            {
                Encode(_block);
                _filled = 0;
            }
        }
    }

    private static void Clean(ReadOnlySpan<float> samples, Span<float> clean)
    {
        for (int i = 0; i < samples.Length; i++)
            clean[i] = float.IsFinite(samples[i]) ? samples[i] : 0;
    }

    /// <summary>Encodes what is left. Calling it again does nothing.</summary>
    public void Finish()
    {
        if (_isFinished)
            return;
        _isFinished = true;
        _resampler?.Finish();
        Drain();
        EncodeLast(_block.AsSpan(0, _filled));
    }

    /// <summary>Takes the next packet that is done.</summary>
    /// <param name="packet">The packet, with the time in <see cref="MediaTrack.TimeBase"/> and the track 0.</param>
    /// <returns>False when there is none until more is written.</returns>
    public bool TryTake(out MediaPacket packet) => _packets.TryDequeue(out packet);

    /// <summary>Encodes a whole block of frames.</summary>
    private protected abstract void Encode(ReadOnlySpan<float> block);

    /// <summary>Encodes the frames at the end, which are fewer than a block and can be none, and whatever is still held back.</summary>
    private protected abstract void EncodeLast(ReadOnlySpan<float> block);

    private protected void Add(byte[] data, long time, long duration) =>
        _packets.Enqueue(new MediaPacket(0, time, time, duration, true, data));
}
