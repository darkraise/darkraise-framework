namespace Darkraise.Imaging.Codecs.Tiff;

/// <summary>Options for a TIFF encode.</summary>
public sealed record TiffEncoderOptions : EncoderOptions
{
    /// <summary>Creates options for LZW compression and no metadata.</summary>
    public TiffEncoderOptions() { }

    /// <summary>The compression method; <see cref="TiffCompression.Lzw"/> by default.</summary>
    public TiffCompression Compression { get; init; } = TiffCompression.Lzw;
}
