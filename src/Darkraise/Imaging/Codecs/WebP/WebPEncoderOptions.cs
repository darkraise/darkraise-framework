namespace Darkraise.Imaging.Codecs.WebP;

/// <summary>Options for a WebP encode.</summary>
public sealed record WebPEncoderOptions : EncoderOptions
{
    private readonly int _quality = 75;

    /// <summary>Creates options for a lossy encode at quality 75 with no metadata.</summary>
    public WebPEncoderOptions() { }

    /// <summary>Whether the encode is lossless rather than lossy.</summary>
    public bool Lossless { get; init; }

    /// <summary>The quality, 0-100; 75 by default. In a lossless encode it trades size against encode effort.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0-100.</exception>
    public int Quality
    {
        get => _quality;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 100);
            _quality = value;
        }
    }
}
