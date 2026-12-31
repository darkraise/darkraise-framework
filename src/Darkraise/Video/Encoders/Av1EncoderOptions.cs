using Darkraise.Video.Av1.Encoding;

namespace Darkraise.Video.Encoders;

/// <summary>
/// How video is encoded as AV1, which newer browsers and devices play, and which needs no licence. Files are smaller than those of
/// <see cref="Vp9EncoderOptions"/>, and encoding takes longer. The colours have half the rows and columns (4:2:0).
/// </summary>
public sealed record Av1EncoderOptions : VideoEncoderOptions
{
    /// <summary>The most columns or rows a picture can have.</summary>
    public const int MostSize = 16384;

    /// <summary>How many bits a sample has: 8 or 10. What plays AV1 plays both.</summary>
    public int BitDepth { get; init; } = 8;

    private protected override void Check()
    {
        base.Check();
        if (BitDepth is not (8 or 10))
            throw new ArgumentOutOfRangeException(nameof(BitDepth), BitDepth, "AV1 is encoded with 8 or 10 bits a sample.");
    }

    internal override VideoPacketEncoder Create(int width, int height)
    {
        Check();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MostSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MostSize);
        return new Av1PacketEncoder(this, width, height);
    }
}
