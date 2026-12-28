using Darkraise.IO;
using Darkraise.Tests.Video;
using Darkraise.Video;

namespace Darkraise.AotTests.Modules;

internal static class VideoChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Video", "A file is read and sought", Read));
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
