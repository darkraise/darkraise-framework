namespace Darkraise.Media;

/// <summary>What a track holds.</summary>
public enum MediaKind
{
    /// <summary>Moving pictures.</summary>
    Video,

    /// <summary>Sound.</summary>
    Audio,

    /// <summary>Subtitles and captions.</summary>
    Text,

    /// <summary>Anything else, such as metadata with times.</summary>
    Other,
}

/// <summary>A track of a media file: one stream of packets of one codec. It says the same whatever container it is from.</summary>
public sealed record MediaTrack
{
    /// <summary>Its place in <see cref="MediaReader.Tracks"/>. A writer gives its own.</summary>
    public int Index { get; init; }

    /// <summary>The number that the file calls it by. A writer gives its own.</summary>
    public long Id { get; init; }

    /// <summary>What it holds.</summary>
    public required MediaKind Kind { get; init; }

    /// <summary>
    /// The name of the codec: one of <see cref="MediaCodecs"/>, or what the file calls a codec that is not among them.
    /// </summary>
    public required string Codec { get; init; }

    /// <summary>What a decoder needs before the first packet, in the form that <see cref="MediaCodecs"/> tells for each codec.</summary>
    public ReadOnlyMemory<byte> CodecData { get; init; }

    /// <summary>The unit of the times of its packets.</summary>
    public required MediaTimeBase TimeBase { get; init; }

    /// <summary>When it ends, in its own unit and counted from the time 0; null when the file does not say.</summary>
    public long? Duration { get; init; }

    /// <summary>How many pixels a picture is wide; 0 when it is not video, or not known.</summary>
    public int Width { get; init; }

    /// <summary>How many pixels a picture is high; 0 when it is not video, or not known.</summary>
    public int Height { get; init; }

    /// <summary>By how many degrees a picture has to be turned to the right to be shown: 0, 90, 180 or 270.</summary>
    public int Rotation { get; init; }

    /// <summary>
    /// What the colours of the pictures mean, as the container says it; null when it is not video, or the container does not say.
    /// </summary>
    public MediaColor? Color { get; init; }

    /// <summary>How many samples of sound a second has; 0 when it is not audio, or not known.</summary>
    public int SampleRate { get; init; }

    /// <summary>How many channels of sound there are; 0 when it is not audio, or not known.</summary>
    public int Channels { get; init; }

    /// <summary>How many bits a sample of uncompressed sound has, or of the sound that FLAC was made of where that is told; otherwise 0.</summary>
    public int BitsPerSample { get; init; }

    /// <summary>The language as three letters of ISO 639-2 or a tag such as <c>pt-BR</c>; null when the file does not say.</summary>
    public string? Language { get; init; }

    /// <summary>What a person called the track; null when nobody did.</summary>
    public string? Name { get; init; }

    /// <summary>Whether a player should choose it when it is not told otherwise.</summary>
    public bool IsDefault { get; init; } = true;

    /// <summary>Whether its packets are encrypted, so that they cannot be decoded without a key.</summary>
    public bool IsEncrypted { get; init; }

    /// <summary>Whether the times of its packets are those of samples, and not rounded ones that a file told.</summary>
    internal bool HasExactTimes { get; init; }
}
