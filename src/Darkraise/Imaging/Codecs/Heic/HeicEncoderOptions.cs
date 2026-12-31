namespace Darkraise.Imaging.Codecs.Heic;

/// <summary>Options for a HEIC encode: an HEVC intra picture, 4:2:0 for colour and 4:0:0 for gray.</summary>
/// <remarks>The output bytes depend only on the pixels and these options.</remarks>
public sealed record HeicEncoderOptions : EncoderOptions
{
    private readonly int _quality = 50;
    private readonly int? _alphaQuality;
    private readonly int? _bitDepth;

    /// <summary>Creates options for an encode at quality 50 with the full search and no metadata.</summary>
    public HeicEncoderOptions() { }

    /// <summary>The colour quality, 0-100; 50 by default, as heif-enc's. Every two steps are one step of HEVC's quantiser.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0-100.</exception>
    public int Quality
    {
        get => _quality;
        init => _quality = InRange(value, nameof(Quality));
    }

    /// <summary>The alpha quality, 0-100, or null (the default) for <see cref="Quality"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0-100.</exception>
    public int? AlphaQuality
    {
        get => _alphaQuality;
        init => _alphaQuality = value is { } quality ? InRange(quality, nameof(AlphaQuality)) : null;
    }

    /// <summary>
    /// Whether to search less: about a third of the time for files about 5 percent larger at the same quality.
    /// </summary>
    public bool Fast { get; init; }

    /// <summary>
    /// The coded bit depth, 8 or 10, or null (the default): 8 for 8-bit input and 10 for 16-bit input.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is neither 8 nor 10.</exception>
    public int? BitDepth
    {
        get => _bitDepth;
        init =>
            _bitDepth = value is null or 8 or 10
                ? value
                : throw new ArgumentOutOfRangeException(nameof(BitDepth), value, "BitDepth must be 8 or 10.");
    }

    private static int InRange(int value, string name) =>
        value is >= 0 and <= 100
            ? value
            : throw new ArgumentOutOfRangeException(name, value, $"{name} must be between 0 and 100.");
}
