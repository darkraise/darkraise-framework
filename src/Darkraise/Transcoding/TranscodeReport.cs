using Darkraise.Media;

namespace Darkraise.Transcoding;

/// <summary>What became of a media file.</summary>
public sealed record TranscodeReport
{
    /// <summary>The tracks that were written.</summary>
    public IReadOnlyList<MediaTrack> Tracks { get; init; } = [];

    /// <summary>
    /// The tracks of the source that were left out: other videos than the first, and what cannot be decoded or what the container
    /// cannot hold.
    /// </summary>
    public IReadOnlyList<MediaTrack> LeftOut { get; init; } = [];

    /// <summary>How many pictures were encoded; 0 when the video was copied.</summary>
    public long PictureCount { get; init; }

    /// <summary>How many packets of the video were damaged, whose pictures are missing.</summary>
    public int DamagedPackets { get; init; }
}
