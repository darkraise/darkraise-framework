namespace Darkraise.Audio;

/// <summary>
/// A whole sound in memory: frames of interleaved 32-bit floats, nominally in [-1, 1]. A clip does not change once
/// made; the edits of <see cref="AudioEdits"/> return new clips, so a clip can be kept as an undo step.
/// </summary>
public sealed class AudioClip
{
    private readonly float[] _samples;

    /// <summary>Creates a clip over <paramref name="samples"/>, which the clip keeps and the caller no longer changes.</summary>
    /// <param name="sampleRate">Frames per second, 1 or more.</param>
    /// <param name="channels">Samples per frame, 1 or more.</param>
    /// <param name="samples">Interleaved samples; its length is a multiple of <paramref name="channels"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">A count is not positive, or the samples are not whole frames.</exception>
    public AudioClip(int sampleRate, int channels, float[] samples)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Length % channels != 0)
            throw new ArgumentOutOfRangeException(nameof(samples), "The samples are not whole frames.");
        _samples = samples;
        Channels = channels;
        SampleRate = sampleRate;
    }

    /// <summary>Samples per frame.</summary>
    public int Channels { get; }

    /// <summary>Frames per second.</summary>
    public int SampleRate { get; }

    /// <summary>The number of frames.</summary>
    public int FrameCount => _samples.Length / Channels;

    /// <summary>The length.</summary>
    public TimeSpan Duration => TimeSpan.FromSeconds((double)FrameCount / SampleRate);

    /// <summary>The interleaved samples.</summary>
    public ReadOnlySpan<float> Samples => _samples;

    /// <summary>The bytes the samples take, for a memory budget.</summary>
    public long SizeInBytes => (long)_samples.Length * sizeof(float);

    /// <summary>The frame nearest to <paramref name="time"/>, within the clip.</summary>
    /// <param name="time">A time from the start.</param>
    /// <returns>The frame.</returns>
    public int FrameAt(TimeSpan time) => (int)Math.Clamp(Math.Round(time.TotalSeconds * SampleRate), 0, FrameCount);

    /// <summary>Reads <paramref name="stream"/> from its position to its end.</summary>
    /// <param name="stream">The stream, read by this call alone until it returns.</param>
    /// <param name="maxFrames">The most frames kept; a longer stream throws, and so does one with more samples than an array holds.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The clip.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxFrames"/> is negative.</exception>
    /// <exception cref="AudioLimitExceededException">The stream holds more than <paramref name="maxFrames"/>, or than an array.</exception>
    /// <exception cref="Darkraise.Imaging.FileFormatException">The data is malformed.</exception>
    public static AudioClip Read(AudioStream stream, long maxFrames = 1L << 28, CancellationToken cancellationToken = default) =>
        Read(stream, maxFrames, Array.MaxLength, cancellationToken);

    internal static AudioClip Read(AudioStream stream, long maxFrames, int maxSamples, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegative(maxFrames);
        int channels = stream.Info.Channels;
        long most = Math.Min(maxFrames, maxSamples / channels);
        long? told = stream.Info.FrameCount is long count ? Math.Max(0, count - stream.Position) : null;
        if (told > most)
            throw new AudioLimitExceededException($"the stream holds {told} frames, over the cap of {most}.");
        // A file may tell of more than it has.
        const int MostAtFirst = 1 << 24;
        var samples = new float[Math.Min(Math.Clamp(told ?? 48_000, 1, Math.Max(MostAtFirst / channels, 1)), most) * channels];
        long frames = 0;
        while (true)
        {
            if (frames * channels >= samples.Length)
            {
                if (frames >= most)
                {
                    if (stream.Read(new float[channels], cancellationToken) > 0)
                        throw new AudioLimitExceededException($"the stream holds more than the cap of {most} frames.");
                    break;
                }

                Array.Resize(ref samples, (int)Math.Min(samples.Length * 2L, most * channels));
            }

            int read = stream.Read(samples.AsSpan((int)(frames * channels)), cancellationToken);
            if (read == 0)
                break;
            frames += read;
        }

        if (frames * channels != samples.Length)
            Array.Resize(ref samples, (int)(frames * channels));
        return new AudioClip(stream.Info.SampleRate, channels, samples);
    }

    /// <summary>Opens <paramref name="path"/> with <paramref name="decoders"/> and reads it whole.</summary>
    /// <param name="decoders">The decoders.</param>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The clip.</returns>
    public static AudioClip ReadFile(AudioDecoderRegistry decoders, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(decoders);
        using AudioStream stream = decoders.OpenFile(path, cancellationToken: cancellationToken);
        return Read(stream, cancellationToken: cancellationToken);
    }

    /// <summary>A stream of the clip's samples at frame 0, as a player or <see cref="WaveformPeaks"/> reads one.</summary>
    /// <param name="codec">The codec name the stream reports.</param>
    /// <returns>The stream; disposing it leaves the clip as it is.</returns>
    public AudioStream OpenStream(string codec = "PCM") => new ClipStream(this, codec);

    private sealed class ClipStream(AudioClip clip, string codec)
        : AudioStream(new AudioStreamInfo(codec, clip.SampleRate, clip.Channels, clip.FrameCount, null, null))
    {
        private int _frame;

        protected override int ReadFrames(Span<float> destination, CancellationToken cancellationToken)
        {
            int frames = Math.Min(destination.Length / clip.Channels, clip.FrameCount - _frame);
            if (frames <= 0)
                return 0;
            clip._samples.AsSpan(_frame * clip.Channels, frames * clip.Channels).CopyTo(destination);
            _frame += frames;
            return frames;
        }

        protected override long SeekFrames(long frame, CancellationToken cancellationToken)
        {
            _frame = (int)Math.Min(frame, clip.FrameCount);
            return _frame;
        }
    }
}
