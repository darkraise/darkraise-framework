namespace Darkraise.Media.Streaming;

/// <summary>How media is packaged for streaming.</summary>
public sealed record StreamPackageOptions
{
    /// <summary>
    /// <see cref="MediaFormat.Mp4"/>, which HLS and DASH take, or <see cref="MediaFormat.MpegTs"/> for old players of HLS.
    /// </summary>
    public MediaFormat Format { get; init; } = MediaFormat.Mp4;

    /// <summary>
    /// How long a segment is, from a tenth of a second to a day: it ends at the first picture behind each multiple of this with which
    /// decoding can begin.
    /// </summary>
    public TimeSpan SegmentDuration { get; init; } = TimeSpan.FromSeconds(6);

    /// <summary>
    /// Whether all segments of a track are in one file, of which players ask for ranges of bytes; else each has its own.
    /// </summary>
    public bool IsSingleFile { get; init; }

    internal void Check()
    {
        if (Format is not (MediaFormat.Mp4 or MediaFormat.MpegTs))
            throw new ArgumentException("Players take segments of MP4 files or of transport streams only.", nameof(Format));
        if (SegmentDuration < TimeSpan.FromSeconds(0.1) || SegmentDuration > TimeSpan.FromDays(1))
            throw new ArgumentException("A segment has to last between a tenth of a second and a day.", nameof(SegmentDuration));
    }
}

/// <summary>What was made of media for streaming.</summary>
public sealed record StreamPackage
{
    /// <summary>The playlist that a player of HLS opens.</summary>
    public required string HlsFile { get; init; }

    /// <summary>The manifest that a player of DASH opens; null for transport streams, which few such players take.</summary>
    public string? DashFile { get; init; }

    /// <summary>How long it plays.</summary>
    public TimeSpan Duration { get; init; }

    /// <summary>The tracks, each of which a player can load by itself.</summary>
    public IReadOnlyList<StreamRendition> Renditions { get; init; } = [];

    /// <summary>
    /// The tracks that were not taken, by the number of the source: players could not play them, another source gave the same, or there
    /// is nothing in them.
    /// </summary>
    public IReadOnlyList<(int Source, MediaTrack Track)> LeftOut { get; init; } = [];
}

/// <summary>A track of a <see cref="StreamPackage"/>.</summary>
public sealed record StreamRendition
{
    /// <summary>Its name, with which the names of its files begin.</summary>
    public required string Id { get; init; }

    /// <summary>The number of the source that it is from.</summary>
    public int Source { get; init; }

    /// <summary>The track.</summary>
    public required MediaTrack Track { get; init; }

    /// <summary>What players know its codec by.</summary>
    public required string Codec { get; init; }

    /// <summary>How many segments it has.</summary>
    public int SegmentCount { get; init; }

    /// <summary>The bits of a second on average.</summary>
    public long BitRate { get; init; }

    /// <summary>The bits of a second of the largest segment.</summary>
    public long PeakBitRate { get; init; }
}
