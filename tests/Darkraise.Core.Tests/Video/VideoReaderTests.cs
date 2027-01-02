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

    public static TheoryData<string> Names =>
        ["vp8", "vp8-simple", "vp9", "vp9-10", "av1", "av1-10", "h264", "h264-10", "hevc", "hevc-10"];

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
    [InlineData("av1")]
    [InlineData("h264")]
    [InlineData("h264-10")]
    [InlineData("hevc")]
    [InlineData("hevc-10")]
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
    [InlineData("av1")]
    [InlineData("h264-10")]
    public void Behind_a_damaged_packet_it_goes_on_with_the_next_key(string name)
    {
        const int Damaged = 2;
        VideoSample sample = Sample(name);
        (MediaTrack track, List<MediaPacket> packets) = sample.Read();
        packets[Damaged] = packets[Damaged] with { Data = packets[Damaged].Data[..3] };
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;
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
    [InlineData("av1")]
    [InlineData("h264")]
    [InlineData("h264-10")]
    [InlineData("hevc")]
    [InlineData("hevc-10")]
    public void Without_a_key_nothing_is_decoded(string name)
    {
        (MediaTrack track, List<MediaPacket> packets) = Sample(name).Read();
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;

        Assert.False(decoder.TryDecode(packets[1]));
        Assert.True(decoder.TryDecode(packets[0]));
        decoder.Reset();
        Assert.False(decoder.TryTake(out _));
        Assert.False(decoder.TryDecode(packets[1]));
    }

    [Theory]
    [InlineData("vp8")]
    [InlineData("vp9")]
    [InlineData("av1")]
    [InlineData("h264-10")]
    [InlineData("hevc")]
    public void Behind_what_is_over_a_limit_nothing_is_made_from_older_pictures(string name)
    {
        (MediaTrack track, List<MediaPacket> packets) = Sample(name).Read();
        int most = packets.Max(packet => packet.Data.Length);
        var options = VideoSample.Options with { Limits = new VideoLimits { MaxPacketBytes = most } };
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, options)!;

        Assert.True(decoder.TryDecode(packets[0]));
        Assert.Throws<ImageLimitExceededException>(() => decoder.TryDecode(packets[1] with { Data = new byte[most + 1] }));
        Assert.False(decoder.TryDecode(packets[1]));
        Assert.True(decoder.TryDecode(packets[GroupLength]));
    }

    [Fact]
    public void A_packet_gives_one_picture_however_often_it_shows_one()
    {
        VideoSample sample = VideoSample.Vp9;
        (MediaTrack track, List<MediaPacket> packets) = sample.Read();
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;
        // Each byte shows the first of the pictures that are kept.
        byte[] again = [.. Enumerable.Repeat((byte)0x88, 1000)];

        Assert.True(decoder.TryDecode(packets[0]));
        Assert.True(decoder.TryDecode(packets[1] with { Data = again }));
        for (int i = 0; i < 2; i++)
        {
            Assert.True(decoder.TryTake(out VideoFrame? frame));
            using (frame)
                Assert.Equal((sample.Sums[0], i == 0), (VideoSample.SumOf(frame), frame.IsKey));
        }

        Assert.False(decoder.TryTake(out _));
    }

    [Fact]
    public void A_packet_of_zeros_is_damaged()
    {
        (MediaTrack track, List<MediaPacket> packets) = VideoSample.Vp9.Read();
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;

        Assert.True(decoder.TryDecode(packets[0]));
        Assert.False(decoder.TryDecode(packets[1] with { Data = new byte[100] }));
        Assert.False(decoder.TryDecode(packets[2]));
    }

    [Fact]
    public void A_video_cannot_begin_with_odds_that_no_frame_set()
    {
        (MediaTrack track, List<MediaPacket> packets) = VideoSample.Vp9.Read();
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;
        (int Value, int Count)[] header =
        [
            (2, 2), // the mark
            (0, 2), // the profile
            (0, 1),
            (1, 1), // not a key,
            (0, 1), // not shown,
            (0, 1),
            (1, 1), // but without others,
            (0, 2), // and the odds stay
            (0x498342, 24),
            (0xFF, 8), // kept in all places
            (15, 16),
            (15, 16),
            (0, 1),
            (1, 1),
            (1, 1),
            (0, 2), // the first odds
            (0, 9),
            (0, 1),
            (60, 8),
            (0, 3),
            (0, 1),
            (0, 1),
            (1, 16),
        ];
        string bits = string.Concat(header.Select(part => Convert.ToString(part.Value, 2).PadLeft(part.Count, '0')));
        byte[] data = [.. bits.Chunk(8).Select(part => Convert.ToByte(new string(part).PadRight(8, '0'), 2)), .. new byte[40]];

        Assert.False(decoder.TryDecode(packets[0] with { Data = data }));
    }

    [Fact]
    public void Fewer_threads_than_none_are_refused()
    {
        VideoSample sample = VideoSample.Vp9;
        VideoDecodeOptions options = VideoSample.Options with { Threads = -1 };

        Assert.Throws<ArgumentOutOfRangeException>(() => VideoPacketDecoder.TryCreate(sample.Read().Track, options));
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoReader.Open(ByteSource.FromMemory(sample.File), options));
    }

    [Fact]
    public void A_decoder_that_is_gone_decodes_nothing()
    {
        (MediaTrack track, List<MediaPacket> packets) = VideoSample.Vp9.Read();
        VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;
        decoder.Dispose();

        Assert.Throws<ObjectDisposedException>(() => decoder.TryDecode(packets[0]));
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
    [InlineData("av1")]
    [InlineData("h264")]
    [InlineData("h264-10")]
    [InlineData("hevc")]
    [InlineData("hevc-10")]
    public void What_is_over_a_limit_is_refused(string name)
    {
        VideoSample sample = Sample(name);
        var pixels = VideoSample.Options with { Limits = new VideoLimits { MaxPixels = Width * Height - 1 } };
        var bytes = VideoSample.Options with { Limits = new VideoLimits { MaxPacketBytes = 100 } };

        foreach (VideoDecodeOptions options in (VideoDecodeOptions[])[pixels, bytes])
        {
            using VideoReader reader = VideoReader.Open(ByteSource.FromMemory(sample.File), options);
            Assert.Throws<ImageLimitExceededException>(() => reader.TryRead(out _));
        }
    }

    [Fact]
    public void The_last_part_of_a_packet_of_av1_needs_no_length()
    {
        VideoSample sample = VideoSample.Av1;
        (MediaTrack track, List<MediaPacket> packets) = sample.Read();
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;
        var sums = new List<string>();
        foreach (MediaPacket packet in packets)
        {
            Assert.True(decoder.TryDecode(packet with { Data = WithoutLastLength(packet.Data.ToArray()) }));
            while (decoder.TryTake(out VideoFrame? frame))
            {
                using (frame)
                    sums.Add(VideoSample.SumOf(frame));
            }
        }

        Assert.Equal(sample.Sums, sums);

        static byte[] WithoutLastLength(byte[] packet)
        {
            for (int at = 0; ; )
            {
                int content = at + 1,
                    size = 0;
                for (int shift = 0; ; shift += 7)
                {
                    byte part = packet[content++];
                    size |= (part & 0x7F) << shift;
                    if (part < 0x80)
                        break;
                }

                if (content + size == packet.Length)
                    return [.. packet[..at], (byte)(packet[at] & ~2), .. packet[content..]];
                at = content + size;
            }
        }
    }

    [Fact]
    public void Pictures_of_av1_need_a_header_before_them()
    {
        (MediaTrack track, List<MediaPacket> packets) = VideoSample.Av1.Read();
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track with { CodecData = default })!;

        Assert.False(decoder.TryDecode(packets[1]));
        Assert.True(decoder.TryDecode(packets[0]));
        Assert.True(decoder.TryDecode(packets[1]));
    }

    [Fact]
    public void Pictures_that_a_track_of_av1_has_in_its_data_are_not_decoded()
    {
        (MediaTrack track, List<MediaPacket> packets) = VideoSample.Av1.Read();
        byte[] data = [.. track.CodecData.Span[..4], .. packets[0].Data.Span];
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track with { CodecData = data })!;

        Assert.False(decoder.TryDecode(packets[1]));
    }

    [Theory]
    [InlineData("h264", "WithH264")]
    [InlineData("hevc", "WithHevc")]
    public void Codecs_under_patents_are_decoded_only_when_a_host_asks_for_it(string name, string how)
    {
        VideoSample sample = Sample(name);
        (MediaTrack track, List<MediaPacket> _) = sample.Read();

        Assert.Null(VideoPacketDecoder.TryCreate(track));
        Assert.Equal(
            $"The file has video of the codec '{name}', which is not supported unless the options ask for it ({how}).",
            Assert.Throws<UnsupportedFormatException>(() => VideoReader.Open(ByteSource.FromMemory(sample.File))).Message
        );
    }

    [Theory]
    [InlineData("h264")]
    [InlineData("hevc")]
    public void Pictures_that_wait_for_others_come_at_the_end_and_before_damage(string name)
    {
        const int Before = 6;
        VideoSample sample = Sample(name);
        (MediaTrack track, List<MediaPacket> packets) = sample.Read();
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;

        Assert.All(packets, packet => Assert.True(decoder.TryDecode(packet)));
        int count = Take();
        decoder.Finish();
        Assert.InRange(count, 1, packets.Count - 1);
        Assert.Equal(packets.Count, count + Take());

        Assert.All(packets[..Before], packet => Assert.True(decoder.TryDecode(packet)));
        Assert.False(decoder.TryDecode(packets[Before] with { Data = new byte[] { 0, 0, 0, 9, 0x65 } }));
        Assert.Equal(Before, Take());

        int Take()
        {
            int number = 0;
            for (; decoder.TryTake(out VideoFrame? frame); number++)
                frame.Dispose();
            return number;
        }
    }

    [Theory]
    [InlineData("h264")]
    [InlineData("hevc")]
    public void Units_behind_start_codes_are_decoded(string name)
    {
        VideoSample sample = Sample(name);
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(sample.File));
        using var file = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(file, MediaFormat.MpegTs))
        {
            writer.CopyFrom(reader);
            writer.Finish();
        }

        using VideoReader video = VideoReader.Open(ByteSource.FromMemory(file.ToArray()), VideoSample.Options);
        Assert.Equal(sample.Sums, ReadAll(video).Select(frame => frame.Sum));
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
    [InlineData("av1", "Rgb8")]
    [InlineData("av1-10", "Rgb16")]
    [InlineData("h264", "Rgb8")]
    [InlineData("h264-10", "Rgb16")]
    [InlineData("hevc", "Rgb8")]
    [InlineData("hevc-10", "Rgb16")]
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
            "av1" => VideoSample.Av1,
            "av1-10" => VideoSample.Av1Deep,
            "h264" => VideoSample.H264,
            "h264-10" => VideoSample.H264Deep,
            "hevc" => VideoSample.Hevc,
            "hevc-10" => VideoSample.HevcDeep,
            _ => VideoSample.Vp9Deep,
        };

    private static VideoReader Open(VideoSample sample) =>
        VideoReader.Open(ByteSource.FromMemory(sample.File), VideoSample.Options);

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
