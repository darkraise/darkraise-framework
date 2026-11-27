using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>Options for a JPEG encode.</summary>
public sealed record JpegEncoderOptions : EncoderOptions
{
    private readonly int _quality = 90;

    /// <summary>Creates options for quality 90, 4:2:0 subsampling and no metadata.</summary>
    public JpegEncoderOptions() { }

    /// <summary>The quality, 1-100; 90 by default.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 1-100.</exception>
    public int Quality
    {
        get => _quality;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 100);
            _quality = value;
        }
    }

    /// <summary>The chroma subsampling; <see cref="ChromaSubsampling.Y420"/> by default.</summary>
    public ChromaSubsampling Subsampling { get; init; } = ChromaSubsampling.Y420;
}
