using Darkraise.Media;

namespace Darkraise.Video;

/// <summary>Makes a decoder for a track.</summary>
internal delegate VideoPacketDecoder VideoDecoderFactory(MediaTrack track, VideoDecodeOptions options);

/// <summary>How video is decoded.</summary>
public sealed record VideoDecodeOptions
{
    /// <summary>What a decode uses when given none.</summary>
    public static VideoDecodeOptions Default { get; } = new();

    /// <summary>What is refused as too large.</summary>
    public VideoLimits Limits { get; init; } = VideoLimits.Default;

    /// <summary>How many threads may work on a picture; 0 for as many as there are processors, up to 8. More than 64 count as 64.</summary>
    public int Threads { get; init; }

    /// <summary>What decodes H.264, when a host asks for it.</summary>
    internal VideoDecoderFactory? CreateH264 { get; init; }

    /// <summary>What decodes HEVC, when a host asks for it.</summary>
    internal VideoDecoderFactory? CreateHevc { get; init; }

    internal void Check() => ArgumentOutOfRangeException.ThrowIfNegative(Threads);

    internal int ThreadCount => Threads > 0 ? Math.Min(Threads, 64) : Math.Min(Environment.ProcessorCount, 8);
}
