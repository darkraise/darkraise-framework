using Darkraise.Video.Encoders;
using Darkraise.Video.H264.Encoding;

namespace Darkraise.Video.H264;

/// <summary>
/// How video is encoded as H.264, which almost every device plays: the High profile with 8 bits a sample, and colours with half the rows
/// and columns (4:2:0). H.264 is under patents in some countries, and whoever distributes an encoder has to see to the licences; that
/// is why these options are apart from those of the other codecs.
/// </summary>
/// <remarks>
/// The width and the height are even. <see cref="VideoEncoderOptions.Color"/> has to be set for a video that is not of the usual
/// colours, because the track tells what they mean before the first frame comes. Frames with another matrix or range are converted, but
/// primaries and the curve of HDR never are.
/// </remarks>
public sealed record H264EncoderOptions : VideoEncoderOptions
{
    internal override VideoPacketEncoder Create(int width, int height)
    {
        Check();
        if (((width | height) & 1) != 0)
            throw new ArgumentException($"Pictures of H.264 have even sizes, and not {width} x {height} pixels.");
        return H264PacketEncoder.Create(this, width, height);
    }
}
