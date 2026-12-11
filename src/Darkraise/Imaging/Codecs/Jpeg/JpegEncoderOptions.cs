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

    /// <summary>
    /// Whether to write Huffman tables computed for this image (libjpeg's <c>optimize_coding</c>) instead of the standard
    /// tables; a smaller file for a second pass over the coefficients. False by default.
    /// </summary>
    public bool OptimizeHuffman { get; init; }

    /// <summary>
    /// Whether to write a progressive JPEG with libjpeg's <c>jpeg_simple_progression</c> scan script. A progressive file
    /// always carries Huffman tables computed for the image, whatever <see cref="OptimizeHuffman"/> says. False by default.
    /// </summary>
    public bool Progressive { get; init; }
}
