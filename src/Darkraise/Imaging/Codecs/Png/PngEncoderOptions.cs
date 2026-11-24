namespace Darkraise.Imaging.Codecs.Png;

/// <summary>Options for <see cref="PngCodec"/> encoding; the codec writes no metadata, so <see cref="EncoderOptions.Metadata"/> is ignored.</summary>
public sealed record PngEncoderOptions : EncoderOptions
{
    /// <summary>Creates options that write no metadata.</summary>
    public PngEncoderOptions() { }
}
