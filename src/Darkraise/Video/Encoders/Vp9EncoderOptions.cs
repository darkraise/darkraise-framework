using Darkraise.Video.Vp9.Encoding;

namespace Darkraise.Video.Encoders;

/// <summary>
/// How video is encoded as VP9, which browsers and Android play, and which needs no licence. The colours have half the rows and columns
/// (4:2:0).
/// </summary>
public sealed record Vp9EncoderOptions : VideoEncoderOptions
{
    /// <summary>The most columns or rows a picture can have.</summary>
    public const int MostSize = 16384;

    /// <summary>How many bits a sample has: 8, or 10, which fewer devices play.</summary>
    public int BitDepth { get; init; } = 8;

    private protected override void Check()
    {
        base.Check();
        if (BitDepth is not (8 or 10))
            throw new ArgumentOutOfRangeException(nameof(BitDepth), BitDepth, "VP9 is encoded with 8 or 10 bits a sample.");
    }

    internal override VideoPacketEncoder Create(int width, int height)
    {
        Check();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MostSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MostSize);
        return new Vp9PacketEncoder(this, width, height);
    }
}
