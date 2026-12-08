namespace Darkraise.Assets;

/// <summary>How a <see cref="ThumbnailService"/> renders.</summary>
public sealed class ThumbnailServiceOptions
{
    /// <summary>The most thumbnails rendered at the same time; at least 1.</summary>
    public int MaxConcurrency { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
}
