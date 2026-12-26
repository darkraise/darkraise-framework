namespace Darkraise.Imaging.Codecs.JpegXl;

/// <summary>Options of <see cref="JpegXlCodec"/>'s encoder.</summary>
/// <remarks>The same picture and options give the same bytes on every processor, whatever vector instructions it has. Another
/// operating system's mathematics library may round a power or a logarithm differently, which can change the encoder's
/// choices and so the file, never what these options ask for. The file of
/// <see cref="JpegXlCodec.TryRecompressJpeg"/> may also differ between versions of .NET, never the JPEG that comes back.
/// </remarks>
public sealed record JpegXlEncoderOptions : EncoderOptions
{
    // From here libjxl halves the picture first, which this encoder does not.
    private const float MaxDistance = 20.0f;

    private readonly float _distance = 1.0f;
    private readonly int _effort = 7;
    private readonly int _loopCount;

    /// <summary>Creates the default options: visually lossless at effort 7.</summary>
    public JpegXlEncoderOptions() { }

    /// <summary>
    /// Whether every decoded sample equals its source, the colour of transparent pixels included. <see cref="Distance"/>
    /// is then not used.
    /// </summary>
    public bool Lossless { get; init; }

    /// <summary>
    /// The visual difference a lossy picture may have, from 0.1 to below 20: at 1 it is hard to see beside the original,
    /// and larger values give smaller files. Alpha is always kept exactly. The colour of a fully transparent pixel is
    /// not kept: it becomes one near its surroundings. Set <see cref="Lossless"/> to keep that colour.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a number from 0.1 to below 20.</exception>
    public float Distance
    {
        get => _distance;
        init =>
            _distance = value is >= 0.1f and < MaxDistance
                ? value
                : throw new ArgumentOutOfRangeException(nameof(Distance), value, "Distance must be from 0.1 to below 20.");
    }

    /// <summary>How long the encoder searches for a smaller file, from 3, the fastest, to 7.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 3 to 7.</exception>
    public int Effort
    {
        get => _effort;
        init =>
            _effort = value is >= 3 and <= 7
                ? value
                : throw new ArgumentOutOfRangeException(nameof(Effort), value, "Effort must be from 3 to 7.");
    }

    /// <summary>How often an animation plays; 0 repeats it without end.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int LoopCount
    {
        get => _loopCount;
        init =>
            _loopCount =
                value >= 0
                    ? value
                    : throw new ArgumentOutOfRangeException(nameof(LoopCount), value, "LoopCount must not be negative.");
    }
}
