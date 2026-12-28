using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Tests.Media;
using Darkraise.Video;

namespace Darkraise.Tests.Video;

public sealed class VideoReaderTests
{
    private const int Width = 50,
        Height = 38,
        GroupLength = 6;

    public static TheoryData<string> Names => ["vp8", "vp8-simple", "vp9", "vp9-10"];

    [Theory]
    [MemberData(nameof(Names))]
    public void A_file_has_the_pictures_that_its_encoder_decodes(string name)
    {
        VideoSample sample = Sample(name);
        using VideoReader reader = Open(sample);

        Assert.Equal(sample.Codec, reader.Codec);
        Assert.Equal(sample.Sums, ReadAll(reader).Select(frame => frame.Sum));
        Assert.Equal(0, reader.DamagedPackets);
        Assert.False(reader.TryRead(out _));
    }

    [Fact]
    public void A_picture_tells_its_time_and_form()
    {
        using VideoReader reader = Open(VideoSample.Vp9Deep);
        Assert.True(reader.TryRead(out VideoFrame? first));
        Assert.True(reader.TryRead(out VideoFrame? second));
        using (first)
        using (second)
        {
            Assert.Equal((Width, Height, 10, ChromaFormat.Yuv422), (first.Width, first.Height, first.BitDepth, first.Chroma));
            Assert.Equal((3, 2), (first.PlaneCount, first.BytesPerSample));
            Assert.Equal((Width, Height), first.GetPlaneSize(0));
            Assert.Equal((Width / 2, Height), first.GetPlaneSize(2));
            Assert.Equal((true, false), (first.IsKey, second.IsKey));
            Assert.Equal((TimeSpan.Zero, TimeSpan.FromSeconds(0.1)), (first.Time, second.Time));
            Assert.Throws<ArgumentOutOfRangeException>(() => first.GetPlaneSize(3));
        }
    }

    [Theory]
    [InlineData("vp8")]
    [InlineData("vp9")]
    public void A_seek_finds_the_picture_that_is_seen_then(string name)
    {
        VideoSample sample = Sample(name);
        using VideoReader reader = Open(sample);
        foreach (int number in (int[])[8, 3, 11, 0, 6, 5])
        {
            reader.Seek(TimeSpan.FromSeconds(0.1 * number + 0.05));

            Assert.Equal(sample.Sums.Skip(number), ReadAll(reader).Select(frame => frame.Sum));
        }

        reader.Seek(TimeSpan.FromSeconds(-1));
        Assert.Equal(sample.Sums, ReadAll(reader).Select(frame => frame.Sum));
        reader.Seek(TimeSpan.FromHours(1));
        Assert.Equal(sample.Sums.TakeLast(1), ReadAll(reader).Select(frame => frame.Sum));
        Assert.Equal(0, reader.DamagedPackets);
    }

    [Theory]
    [InlineData("vp8")]
    [InlineData("vp9")]
    public void Behind_a_damaged_packet_it_goes_on_with_the_next_key(string name)
    {
        const int Damaged = 2;
        VideoSample sample = Sample(name);
        (MediaTrack track, List<MediaPacket> packets) = sample.Read();
        packets[Damaged] = packets[Damaged] with { Data = packets[Damaged].Data[..3] };
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track)!;
        var sums = new List<string>();
        var isDecoded = new List<bool>();
        foreach (MediaPacket packet in packets)
        {
            isDecoded.Add(decoder.TryDecode(packet));
            while (decoder.TryTake(out VideoFrame? frame))
            {
                using (frame)
                    sums.Add(VideoSample.SumOf(frame));
            }
        }

        Assert.Equal(Enumerable.Range(0, packets.Count).Select(i => i is < Damaged or >= GroupLength), isDecoded);
        Assert.Equal([.. sample.Sums[..Damaged], .. sample.Sums[GroupLength..]], sums);
    }

    [Theory]
    [InlineData("vp8")]
    [InlineData("vp9")]
    public void Without_a_key_nothing_is_decoded(string name)
    {
        (MediaTrack track, List<MediaPacket> packets) = Sample(name).Read();
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track)!;

        Assert.False(decoder.TryDecode(packets[1]));
        Assert.True(decoder.TryDecode(packets[0]));
        decoder.Reset();
        Assert.False(decoder.TryTake(out _));
        Assert.False(decoder.TryDecode(packets[1]));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void A_picture_stays_what_it_is_until_it_is_disposed(string name)
    {
        VideoSample sample = Sample(name);
        using VideoReader reader = Open(sample);
        var frames = new List<VideoFrame>();
        while (reader.TryRead(out VideoFrame? frame))
            frames.Add(frame);
        reader.Dispose();

        Assert.Equal(sample.Sums, frames.Select(VideoSample.SumOf));
        frames[0].Dispose();
        frames[0].Dispose();
        Assert.Throws<ObjectDisposedException>(() => VideoSample.SumOf(frames[0]));
        Assert.Throws<ObjectDisposedException>(() => frames[0].ToPixels());
        Assert.Throws<ObjectDisposedException>(() => reader.TryRead(out _));
        Assert.Equal(sample.Sums[1], VideoSample.SumOf(frames[1]));
    }

    [Theory]
    [InlineData("vp8")]
    [InlineData("vp9")]
    public void What_is_over_a_limit_is_refused(string name)
    {
        VideoSample sample = Sample(name);
        var pixels = new VideoDecodeOptions { Limits = new VideoLimits { MaxPixels = Width * Height - 1 } };
        var bytes = new VideoDecodeOptions { Limits = new VideoLimits { MaxPacketBytes = 100 } };

        foreach (VideoDecodeOptions options in (VideoDecodeOptions[])[pixels, bytes])
        {
            using VideoReader reader = VideoReader.Open(ByteSource.FromMemory(sample.File), options);
            Assert.Throws<ImageLimitExceededException>(() => reader.TryRead(out _));
        }
    }

    [Fact]
    public void A_file_without_video_that_is_known_is_refused()
    {
        byte[] sound = SampleTracks.Write(MediaFormat.Mp4, null, SampleTracks.Create(MediaCodecs.Opus)),
            other = SampleTracks.Write(MediaFormat.Mp4, null, SampleTracks.Create(MediaCodecs.Mpeg4));

        Assert.Equal("The file has no video.", Fail(sound));
        Assert.Equal("The file has video of the codec 'mpeg4', which is not supported.", Fail(other));

        static string Fail(byte[] file) =>
            Assert.Throws<UnsupportedFormatException>(() => VideoReader.Open(ByteSource.FromMemory(file))).Message;
    }

    [Theory]
    [InlineData("vp8", "Rgb8")]
    [InlineData("vp9-10", "Rgb16")]
    public void A_picture_becomes_red_green_and_blue(string name, string format)
    {
        using VideoReader reader = Open(Sample(name));
        Assert.True(reader.TryRead(out VideoFrame? frame));
        using (frame)
        using (PixelBuffer pixels = frame.ToPixels())
        {
            Assert.Equal((Width, Height, format), (pixels.Width, pixels.Height, pixels.Format.ToString()));
            // FFmpeg's test picture has stripes of red, green and blue.
            Assert.InRange(Distance(pixels, 4, (62, 0, 0)), 0, 8);
            Assert.InRange(Distance(pixels, 11, (0, 62, 0)), 0, 8);
            Assert.InRange(Distance(pixels, 30, (0, 0, 62)), 0, 8);
        }
    }

    // How far the first eight bits of a pixel in the middle row are from a colour.
    private static int Distance(PixelBuffer pixels, int x, (int Red, int Green, int Blue) color)
    {
        int size = pixels.Format.BytesPerPixel(0) / 3;
        byte[] pixel = pixels.GetRow(0, Height / 2).Slice(x * 3 * size, 3 * size).ToArray();
        return Math.Max(
            Math.Abs(pixel[size - 1] - color.Red),
            Math.Max(Math.Abs(pixel[2 * size - 1] - color.Green), Math.Abs(pixel[3 * size - 1] - color.Blue))
        );
    }

    private static VideoSample Sample(string name) =>
        name switch
        {
            "vp8" => VideoSample.Vp8,
            "vp8-simple" => VideoSample.Vp8Simple,
            "vp9" => VideoSample.Vp9,
            _ => VideoSample.Vp9Deep,
        };

    private static VideoReader Open(VideoSample sample) => VideoReader.Open(ByteSource.FromMemory(sample.File));

    private static List<(TimeSpan Time, string Sum)> ReadAll(VideoReader reader)
    {
        var frames = new List<(TimeSpan, string)>();
        while (reader.TryRead(out VideoFrame? frame))
        {
            using (frame)
                frames.Add((frame.Time, VideoSample.SumOf(frame)));
        }

        return frames;
    }
}
