namespace Darkraise.Imaging.Codecs.WebP;

/// <summary>Options for a WebP encode.</summary>
/// <remarks>
/// <para>
/// The encoder writes the bytes libwebp 1.6.0 writes for the same pixels and settings. It copies each frame's pixels
/// when it pulls the frame and never keeps the caller's buffer. An animation is assembled at the end, as libwebp
/// assembles it: every frame's encoded candidate and the animation encoder's canvases (the current frame's copy, the
/// previous frame and the previous frame disposed) are held until the sequence ends, and nothing is written until
/// every frame is encoded.
/// </para>
/// <para>
/// Consecutive identical frames are merged into one whose duration is the sum of theirs. An animation whose frames are
/// all identical is merged to one frame and may then be written as a still, which loses its loop count and delay.
/// </para>
/// </remarks>
public sealed record WebPEncoderOptions : EncoderOptions
{
    private readonly int _quality = 75;
    private readonly int _effort = 4;
    private readonly int _loopCount;
    private readonly int _maxKeyframeDistance;

    /// <summary>Creates options for a lossy encode at quality 75 and effort 4 with no metadata.</summary>
    public WebPEncoderOptions() { }

    /// <summary>Whether the encode is lossless rather than lossy.</summary>
    public bool Lossless { get; init; }

    /// <summary>The quality, 0-100; 75 by default. In a lossless encode it trades size against encode effort.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0-100.</exception>
    public int Quality
    {
        get => _quality;
        init => _quality = InRange(value, 0, 100, nameof(Quality));
    }

    /// <summary>
    /// The compression effort, libwebp's <c>method</c>: 0 (fastest) to 6 (smallest); 4 by default.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0-6.</exception>
    public int Effort
    {
        get => _effort;
        init => _effort = InRange(value, 0, 6, nameof(Effort));
    }

    /// <summary>
    /// Whether the colour of fully transparent pixels is kept; false by default, as in libwebp. With false, a lossless
    /// encode may change that colour and a lossy encode clears it.
    /// </summary>
    public bool Exact { get; init; }

    /// <summary>
    /// How many times an animation plays, 0-65,535; 0, the default, plays it forever. A GIF read as 65,536 plays has no
    /// WebP equivalent: pass 65,535. A still ignores it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0-65,535.</exception>
    public int LoopCount
    {
        get => _loopCount;
        init => _loopCount = InRange(value, 0, ushort.MaxValue, nameof(LoopCount));
    }

    /// <summary>
    /// The largest distance between an animation's keyframes, in frames: 0, the default, takes libwebp's own default;
    /// 1 makes every frame a keyframe; <c>n</c> of 2 or more sets libwebp's <c>kmax</c> to <c>n</c> and its
    /// <c>kmin</c> to <c>n - 1</c>. A still ignores it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int MaxKeyframeDistance
    {
        get => _maxKeyframeDistance;
        init => _maxKeyframeDistance = InRange(value, 0, int.MaxValue, nameof(MaxKeyframeDistance));
    }

    private static int InRange(int value, int minimum, int maximum, string paramName) =>
        value < minimum || value > maximum
            ? throw new ArgumentOutOfRangeException(paramName, value, $"{paramName} must be {minimum} to {maximum}.")
            : value;
}
