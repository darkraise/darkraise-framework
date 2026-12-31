using Darkraise.Video.Encoders;
using Darkraise.Video.Hevc.Encoding;

namespace Darkraise.Video.Hevc;

/// <summary>
/// How video is encoded as HEVC, which is also called H.265 and which most newer devices play: the Main profile with 8 bits a sample or
/// Main 10 with 10, and colours with half the rows and columns (4:2:0). HEVC is under patents in many countries, and whoever distributes
/// an encoder has to see to the licences; that is why these options are apart from those of the other codecs.
/// </summary>
/// <remarks>
/// The width and the height are even. <see cref="VideoEncoderOptions.Color"/> has to be set for a video that is not of the usual
/// colours, because the track tells what they mean before the first frame comes. Frames with another matrix or range are converted, but
/// primaries and the curve of HDR never are.
/// </remarks>
public sealed record HevcEncoderOptions : VideoEncoderOptions
{
    /// <summary>How many bits a sample has: 8 or 10. Some older devices play 8 bits alone.</summary>
    public int BitDepth { get; init; } = 8;

    private protected override void Check()
    {
        base.Check();
        if (BitDepth is not (8 or 10))
            throw new ArgumentOutOfRangeException(nameof(BitDepth), BitDepth, "HEVC is encoded with 8 or 10 bits a sample.");
    }

    internal override VideoPacketEncoder Create(int width, int height)
    {
        Check();
        if (((width | height) & 1) != 0)
            throw new ArgumentException($"Pictures of HEVC have even sizes, and not {width} x {height} pixels.");
        return HevcPacketEncoder.Create(this, width, height);
    }
}
