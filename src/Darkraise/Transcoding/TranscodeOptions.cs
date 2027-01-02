using Darkraise.Audio;
using Darkraise.Audio.Encoders;
using Darkraise.Media.Streaming;
using Darkraise.Video;
using Darkraise.Video.Encoders;

namespace Darkraise.Transcoding;

/// <summary>How a video is encoded anew.</summary>
/// <param name="Encoder">The codec and how it encodes.</param>
/// <remarks>
/// Pictures keep their shape, are turned as the file says that they should be, and are never made larger. Their sizes are even numbers.
/// When <see cref="VideoEncoderOptions.Color"/> is not set, the colours mean what those of the source do, and else they are converted to
/// that. Colours of which the source tells nothing are taken to be those of BT.709 for 720 rows or more, and else those of BT.601.
/// </remarks>
public sealed record VideoConversion(VideoEncoderOptions Encoder)
{
    /// <summary>How many pixels the pictures are wide at most; null for as many as there are.</summary>
    public int? MaxWidth { get; init; }

    /// <summary>How many pixels they are high at most; null for as many as there are.</summary>
    public int? MaxHeight { get; init; }

    internal void Check(string name)
    {
        ArgumentNullException.ThrowIfNull(Encoder, name);
        if (MaxWidth < 2 || MaxHeight < 2)
            throw new ArgumentOutOfRangeException(name, "Pictures have at least 2 x 2 pixels.");
        Encoder.Verify();
    }
}

/// <summary>How sound is encoded anew.</summary>
/// <param name="Encoder">The codec and how it encodes.</param>
public sealed record AudioConversion(AudioEncoderOptions Encoder)
{
    /// <summary>How many channels there are at most: 1 or 2 mixes the others in, and null keeps all.</summary>
    public int? MaxChannels { get; init; }

    internal void Check(string name)
    {
        ArgumentNullException.ThrowIfNull(Encoder, name);
        if (MaxChannels is not (null or 1 or 2))
            throw new ArgumentOutOfRangeException(name, MaxChannels, "Sound is mixed to one channel or two.");
    }
}

/// <summary>What the source is decoded with, and for how long.</summary>
public abstract record TranscodeSettings
{
    private protected TranscodeSettings() { }

    /// <summary>
    /// How video is decoded. H.264 and HEVC are decoded only when <see cref="Darkraise.Video.H264.H264Video.WithH264"/> and
    /// <see cref="Darkraise.Video.Hevc.HevcVideo.WithHevc"/> ask for it.
    /// </summary>
    public VideoDecodeOptions VideoDecoding { get; init; } = VideoDecodeOptions.Default;

    /// <summary>
    /// The decoders of sound. AAC is decoded only when <see cref="Darkraise.Audio.Aac.AacAudio.WithAac"/> has added it.
    /// </summary>
    public AudioDecoderRegistry AudioDecoders { get; init; } = AudioDecoderRegistry.CreateDefault();

    /// <summary>How sound is decoded. <see cref="AudioLimits.MaxInputBytes"/> does not count, as the file is mostly video.</summary>
    public AudioDecodeOptions AudioDecoding { get; init; } = new();

    /// <summary>
    /// How many pictures a second there are at most; of more some are left out, and those before them are shown for longer. Null keeps
    /// all. It does not count for video that is copied.
    /// </summary>
    public double? MaxFrameRate { get; init; }

    /// <summary>After how much time the work ends with a <see cref="TimeoutException"/>; null for no limit.</summary>
    public TimeSpan? MaxTime { get; init; }

    private protected void CheckSettings()
    {
        ArgumentNullException.ThrowIfNull(VideoDecoding);
        VideoDecoding.Check();
        ArgumentNullException.ThrowIfNull(AudioDecoders);
        ArgumentNullException.ThrowIfNull(AudioDecoding);
        if (MaxFrameRate is { } rate && !(rate > 0 && double.IsFinite(rate)))
            throw new ArgumentOutOfRangeException(nameof(MaxFrameRate), rate, "A video has more than 0 pictures a second.");
        if (MaxTime is { } time && (time <= TimeSpan.Zero || time.TotalMilliseconds > int.MaxValue))
            throw new ArgumentOutOfRangeException(nameof(MaxTime), time, "The time is between 0 and 24 days.");
    }
}

/// <summary>How a media file becomes another one.</summary>
public sealed record TranscodeOptions : TranscodeSettings
{
    /// <summary>How the video is encoded; null copies its packets.</summary>
    public VideoConversion? Video { get; init; }

    /// <summary>How the sound is encoded; null copies its packets.</summary>
    public AudioConversion? Audio { get; init; }

    /// <summary>Whether the file has the video.</summary>
    public bool KeepsVideo { get; init; } = true;

    /// <summary>Whether the file has the sound, in all its languages.</summary>
    public bool KeepsAudio { get; init; } = true;

    /// <summary>Whether the file has the subtitles, which are copied.</summary>
    public bool KeepsSubtitles { get; init; } = true;

    internal void Check()
    {
        CheckSettings();
        Video?.Check(nameof(Video));
        Audio?.Check(nameof(Audio));
    }
}

/// <summary>How a media file becomes a stream of several sizes.</summary>
/// <param name="Videos">
/// The videos between which players choose, the one with which they begin first. Those that are larger than the source are left out when
/// one has its size, and else all but the smallest of them, which then has the size of the source.
/// </param>
public sealed record LadderOptions(IReadOnlyList<VideoConversion> Videos) : TranscodeSettings
{
    /// <summary>How the sound is encoded, which all videos share; null copies its packets.</summary>
    public AudioConversion? Audio { get; init; }

    /// <summary>How the stream is packaged. Its segments begin at the same pictures in all videos.</summary>
    public StreamPackageOptions Package { get; init; } = new();

    /// <summary>
    /// Where the encoded tracks are kept until all are done, which needs as much room as the package; null for the folder of the
    /// system for such files. They are deleted afterwards.
    /// </summary>
    public string? TemporaryFolder { get; init; }

    internal void Check()
    {
        CheckSettings();
        ArgumentNullException.ThrowIfNull(Videos);
        ArgumentNullException.ThrowIfNull(Package);
        if (Videos.Count == 0)
            throw new ArgumentException("There is no video to choose.", nameof(Videos));
        foreach (VideoConversion video in Videos)
        {
            ArgumentNullException.ThrowIfNull(video, nameof(Videos));
            video.Check(nameof(Videos));
        }

        Audio?.Check(nameof(Audio));
        Package.Check();
    }
}
