using Darkraise.Media;
using Darkraise.Video;
using Darkraise.Video.Encoders;
using Darkraise.Video.H264;
using Darkraise.Video.Hevc;

namespace Darkraise.Tests.Video.Encoders;

// Pictures to packets, and back.
internal static class EncodedVideo
{
    internal static List<MediaPacket> Encode(
        VideoEncoderOptions options,
        int width,
        int height,
        int count,
        out MediaTrack track,
        int bitDepth = 8
    )
    {
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(options, width, height);
        for (int i = 0; i < count; i++)
        {
            using VideoFrame frame = MovingPictures.MakeFrame(width, height, i, 25, bitDepth);
            encoder.Write(frame);
        }

        encoder.Finish();
        track = encoder.Track;
        return Take(encoder);
    }

    internal static List<MediaPacket> Take(VideoPacketEncoder encoder)
    {
        var packets = new List<MediaPacket>();
        while (encoder.TryTake(out MediaPacket packet))
            packets.Add(packet);
        return packets;
    }

    internal static IEnumerable<VideoFrame> Decode(MediaTrack track, IEnumerable<MediaPacket> packets)
    {
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, new VideoDecodeOptions().WithH264().WithHevc())!;
        foreach (MediaPacket packet in packets)
        {
            Assert.True(decoder.TryDecode(packet));
            while (decoder.TryTake(out VideoFrame? frame))
            {
                using (frame)
                    yield return frame;
            }
        }

        decoder.Finish();
        while (decoder.TryTake(out VideoFrame? frame))
        {
            using (frame)
                yield return frame;
        }
    }
}
