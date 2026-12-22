using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif;

/// <summary>Options for an AVIF encode.</summary>
/// <remarks>
/// The AV1 stream is coded as libaom's all-intra mode codes it under libavif, with PSNR tuning, no delta quantisation
/// and no quantisation matrices; the output bytes depend only on the pixels and these options.
/// </remarks>
public sealed record AvifEncoderOptions : EncoderOptions
{
    private readonly int _quality = 60;
    private readonly int? _alphaQuality;
    private readonly int _speed = 6;
    private readonly int? _bitDepth;
    private readonly ChromaSubsampling _subsampling = ChromaSubsampling.Y420;
    private readonly AvifMatrix _matrix = AvifMatrix.Bt601;
    private readonly int _loopCount;

    /// <summary>Creates options for a lossy 4:2:0 encode at quality 60 and speed 6 with no metadata.</summary>
    public AvifEncoderOptions() { }

    /// <summary>
    /// The colour quality, 0-100; 60 by default. It maps to the quantiser as libavif maps its quality; 100 without
    /// <see cref="Lossless"/> is near-lossless.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0-100.</exception>
    public int Quality
    {
        get => _quality;
        init => _quality = InRange(value, 0, 100, nameof(Quality));
    }

    /// <summary>The alpha quality, 0-100, or null (the default) for <see cref="Quality"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0-100.</exception>
    public int? AlphaQuality
    {
        get => _alphaQuality;
        init => _alphaQuality = value is { } quality ? InRange(quality, 0, 100, nameof(AlphaQuality)) : null;
    }

    /// <summary>
    /// Whether the encode is lossless: quantiser index 0, 4:4:4 and, for RGB input, the identity matrix, whatever
    /// <see cref="Subsampling"/> and <see cref="Matrix"/> say.
    /// </summary>
    public bool Lossless { get; init; }

    /// <summary>The speed, libaom's all-intra <c>cpu-used</c>: 6 (the default, libavif's) or 9 (its fastest).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is neither 6 nor 9.</exception>
    public int Speed
    {
        get => _speed;
        init =>
            _speed = value is 6 or 9
                ? value
                : throw new ArgumentOutOfRangeException(nameof(Speed), value, "Speed must be 6 or 9.");
    }

    /// <summary>
    /// The coded bit depth, 8, 10 or 12, or null (the default): 8 for 8-bit input and 10 for 16-bit input. 8-bit input
    /// is coded at 8 bits whatever this says.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not 8, 10 or 12.</exception>
    public int? BitDepth
    {
        get => _bitDepth;
        init =>
            _bitDepth = value is null or 8 or 10 or 12
                ? value
                : throw new ArgumentOutOfRangeException(nameof(BitDepth), value, "BitDepth must be 8, 10 or 12.");
    }

    /// <summary>The chroma subsampling of colour input; 4:2:0 by default. Gray input is coded 4:0:0 whatever it says.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a member of <see cref="ChromaSubsampling"/>.</exception>
    public ChromaSubsampling Subsampling
    {
        get => _subsampling;
        init =>
            _subsampling = Enum.IsDefined(value)
                ? value
                : throw new ArgumentOutOfRangeException(
                    nameof(Subsampling),
                    value,
                    "Subsampling is not a ChromaSubsampling member."
                );
    }

    /// <summary>The matrix that converts RGB input to Y'CbCr; BT.601 by default.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a member of <see cref="AvifMatrix"/>.</exception>
    public AvifMatrix Matrix
    {
        get => _matrix;
        init =>
            _matrix = Enum.IsDefined(value)
                ? value
                : throw new ArgumentOutOfRangeException(nameof(Matrix), value, "Matrix is not an AvifMatrix member.");
    }

    /// <summary>
    /// Whether the samples use the full range rather than the limited (video) range; true by default. A
    /// <see cref="Lossless"/> encode and the <see cref="AvifMatrix.Identity"/> matrix always use the full range, since the
    /// limited range cannot hold every sample value.
    /// </summary>
    public bool FullRange { get; init; } = true;

    /// <summary>How many times a sequence plays; 0, the default, plays it forever. A still ignores it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int LoopCount
    {
        get => _loopCount;
        init => _loopCount = InRange(value, 0, int.MaxValue, nameof(LoopCount));
    }

    private static int InRange(int value, int minimum, int maximum, string paramName) =>
        value < minimum || value > maximum
            ? throw new ArgumentOutOfRangeException(paramName, value, $"{paramName} must be {minimum} to {maximum}.")
            : value;
}
