using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Tests.Video;
using Darkraise.Tests.Video.Encoders;
using Darkraise.Video;
using Darkraise.Video.Encoders;
using Darkraise.Video.H264;
using Darkraise.Video.Hevc;

namespace Darkraise.AotTests.Modules;

internal static class VideoChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Video", "A file is read and sought", Read));
        checks.Add(new("Video/Encoders", "A video that is encoded is what it was made of", Encode));
        checks.Add(
            new("Video/Vp8", "simd Vp8FrameDecoder.TryDecode", context => Decode(context, VideoSample.Vp8, VideoSample.Vp8Simple))
        );
        checks.Add(
            new("Video/Vp9", "simd Vp9FrameDecoder.Decode", context => Decode(context, VideoSample.Vp9, VideoSample.Vp9Deep))
        );
        checks.Add(
            new("Video/H264", "simd H264SliceDecoder.Decode", context => Decode(context, VideoSample.H264, VideoSample.H264Deep))
        );
        checks.Add(
            new("Video/Hevc", "simd HevcVideoDecoder.Decode", context => Decode(context, VideoSample.Hevc, VideoSample.HevcDeep))
        );
    }

    private static void Read(CheckContext context)
    {
        using VideoReader reader = VideoReader.Open(ByteSource.FromMemory(VideoSample.Vp9.File));
        reader.Seek(TimeSpan.FromSeconds(0.85));
        context.Require(reader.TryRead(out VideoFrame? frame), "there is no frame");
        using (frame)
        {
            context.Require(frame!.Time == TimeSpan.FromSeconds(0.8), $"the frame is of {frame.Time}");
            context.Require(VideoSample.SumOf(frame) == VideoSample.Vp9.Sums[8], "after a seek the frame is another");
        }
    }

    private static void Encode(CheckContext context)
    {
        foreach (
            (VideoEncoderOptions options, int depth) in (ReadOnlySpan<(VideoEncoderOptions, int)>)
                [
                    (new Vp9EncoderOptions(), 8),
                    (new Vp9EncoderOptions { BitDepth = 10 }, 10),
                    (new Av1EncoderOptions(), 8),
                    (new Av1EncoderOptions { BitDepth = 10 }, 10),
                    (new H264EncoderOptions(), 8),
                    (new HevcEncoderOptions(), 8),
                    (new HevcEncoderOptions { BitDepth = 10 }, 10),
                ]
        )
        {
            VideoPacketEncoder encoder = VideoPacketEncoder.Create(options, 90, 70);
            for (int i = 0; i < 10; i++)
            {
                using VideoFrame frame = MovingPictures.MakeFrame(90, 70, i, 25, depth);
                encoder.Write(frame);
            }

            encoder.Finish();
            using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(
                encoder.Track,
                new VideoDecodeOptions().WithH264().WithHevc()
            )!;
            int number = 0;
            while (encoder.TryTake(out MediaPacket packet))
            {
                context.Require(decoder.TryDecode(packet), $"packet {number} is damaged");
                TakeAll();
            }

            decoder.Finish();
            TakeAll();

            context.Require(number == 10, $"there are {number} pictures");

            void TakeAll()
            {
                while (decoder.TryTake(out VideoFrame? frame))
                {
                    using (frame)
                        context.Require(MovingPictures.ErrorOf(frame, number) < 12, $"picture {number} is another");
                    number++;
                }
            }
        }
    }

    // The frames have the sums that libvpx and FFmpeg give them, whatever vectors there are.
    private static void Decode(CheckContext context, params VideoSample[] samples)
    {
        foreach (VideoSample sample in samples)
        {
            using VideoReader reader = VideoReader.Open(ByteSource.FromMemory(sample.File), VideoSample.Options);
            int number = 0;
            while (reader.TryRead(out VideoFrame? frame))
            {
                using (frame)
                using (frame.ToPixels())
                    context.Require(VideoSample.SumOf(frame) == sample.Sums[number], $"frame {number} is another");
                number++;
            }

            context.Require(number == sample.Sums.Length, $"there are {number} frames");
        }
    }
}
