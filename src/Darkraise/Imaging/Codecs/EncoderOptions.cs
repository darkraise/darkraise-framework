namespace Darkraise.Imaging.Codecs;

/// <summary>Options every encode takes; a codec with options of its own derives from this record.</summary>
public record EncoderOptions
{
    /// <summary>Creates options that write no metadata.</summary>
    public EncoderOptions() { }

    /// <summary>The metadata to write, or null for none.</summary>
    public ImageMetadata? Metadata { get; init; }
}
