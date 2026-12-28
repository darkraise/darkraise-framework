using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Video;
using Darkraise.Video.Encoders;
using Darkraise.Video.Vp9;
using Darkraise.Video.Vp9.Encoding;

namespace Darkraise.Tests.Video.Encoders;

public sealed class Vp9EncoderTests
{
    // Each picture that is made must be what a decoder makes, sample for sample: else errors grow from one to the next.
    [Theory]
    [InlineData(1, 1, 8, false)]
    [InlineData(8, 8, 8, false)]
    [InlineData(9, 71, 8, false)]
    [InlineData(64, 64, 8, true)]
    [InlineData(130, 66, 8, false)]
    [InlineData(131, 65, 8, true)]
    [InlineData(100, 78, 10, false)]
    [InlineData(100, 78, 10, true)]
    [InlineData(530, 40, 8, true)]
    public void A_decoder_makes_the_same_pictures(int width, int height, int bitDepth, bool isFast)
    {
        var encoder = new Vp9FrameEncoder(
            width,
            height,
            new Vp9Format(bitDepth, true, true),
            null,
            isFast ? Vp9SearchDepth.Fast : new Vp9SearchDepth(),
            2
        );
        var decoder = new Vp9FrameDecoder(VideoLimits.Default, 1);
        // The second is shown last, and the pair of both makes that between them.
        Vp9FramePlan[] plans =
        [
            new() { IsKey = true, Step = 60 },
            new()
            {
                IsShown = false,
                Kept = 2,
                Step = 1,
            },
            new()
            {
                References = (0, 0, 1),
                IsLater = (false, false, true),
                Kept = 4,
                Step = 90,
                Odds = 1,
            },
            new()
            {
                References = (2, 0, 1),
                IsLater = (false, false, true),
                Kept = 8,
                Step = 255,
                Odds = 2,
            },
            new()
            {
                References = (3, 2, 0),
                Kept = 1,
                Step = 140,
                Odds = 2,
            },
        ];
        int[] numbers = [0, 8, 4, 6, 9];
        for (int i = 0; i < plans.Length; i++)
        {
            byte[] data = encoder.Encode(MovingPictures.Make(width, height, numbers[i], bitDepth), plans[i]);
            Assert.Equal(data.Length, decoder.Decode(data, out Vp9Reference? shown));
            if (!plans[i].IsShown)
            {
                Assert.Null(shown);
                decoder.Decode(Vp9HeaderWriter.WriteShown(1, bitDepth), out shown);
            }

            AssertSame(encoder.Made, shown!);
        }
    }

    [Fact]
    public void Noise_and_the_finest_steps_are_kept_too()
    {
        const int Size = 80;
        var random = new Random(5);
        var encoder = new Vp9FrameEncoder(Size, Size, new Vp9Format(8, true, true), null, new Vp9SearchDepth(), 1);
        var decoder = new Vp9FrameDecoder(VideoLimits.Default, 1);
        for (int i = 0; i < 3; i++)
        {
            Picture<ushort> picture = MovingPictures.Make(Size, Size, 0);
            foreach (ushort[] plane in picture.Planes)
            {
                for (int k = 0; k < plane.Length; k++)
                    plane[k] = (ushort)(random.Next(2) * 255);
            }

            byte[] data = encoder.Encode(
                picture,
                new Vp9FramePlan
                {
                    IsKey = i == 0,
                    Kept = 1,
                    Step = 1,
                }
            );
            decoder.Decode(data, out Vp9Reference? shown);
            AssertSame(encoder.Made, shown!);
        }
    }

    private static void AssertSame(Vp9Reference made, Vp9Reference shown)
    {
        for (int plane = 0; plane < 3; plane++)
        {
            int width = plane == 0 ? made.Width : (made.Width + 1) / 2,
                height = plane == 0 ? made.Height : (made.Height + 1) / 2;
            for (int row = 0; row < height; row++)
            {
                ReadOnlySpan<ushort> first = made.Picture.Planes[plane].AsSpan(row * made.Picture.Sizes[plane].Width, width),
                    second = shown.Picture.Planes[plane].AsSpan(row * shown.Picture.Sizes[plane].Width, width);
                Assert.True(first.SequenceEqual(second), $"plane {plane}, row {row}");
            }
        }
    }

    [Theory]
    [InlineData(VideoEncodeEffort.Good, 8)]
    [InlineData(VideoEncodeEffort.Fast, 8)]
    [InlineData(VideoEncodeEffort.Fast, 10)]
    public void Pictures_come_back_in_their_order(VideoEncodeEffort effort, int bitDepth)
    {
        List<MediaPacket> packets = Encode(
            new Vp9EncoderOptions { Effort = effort, BitDepth = bitDepth },
            90,
            70,
            40,
            out MediaTrack track
        );
        Assert.Equal(40, packets.Count);
        Assert.True(packets[0].IsKey);
        Assert.Equal(Enumerable.Range(0, 40).Select(i => i * 3600L), packets.Select(packet => packet.Time));
        Assert.All(packets, packet => Assert.Equal(3600, packet.Duration));
        int number = 0;
        foreach (VideoFrame frame in Decode(track, packets))
        {
            Assert.Equal(bitDepth, frame.BitDepth);
            Assert.InRange(MovingPictures.ErrorOf(frame, number++), 0, 12);
        }

        Assert.Equal(40, number);
    }

    [Fact]
    public void Threads_change_nothing()
    {
        List<MediaPacket> one = Encode(new Vp9EncoderOptions { Threads = 1 }, 200, 200, 12, out _),
            many = Encode(new Vp9EncoderOptions { Threads = 5 }, 200, 200, 12, out _);
        Assert.Equal(one.Count, many.Count);
        for (int i = 0; i < one.Count; i++)
            Assert.True(one[i].Data.Span.SequenceEqual(many[i].Data.Span));
    }

    [Theory]
    [InlineData(60_000)]
    [InlineData(200_000)]
    public void The_bit_rate_is_kept(int bitRate)
    {
        const int Count = 200;
        var options = new Vp9EncoderOptions { Effort = VideoEncodeEffort.Fast, BitRate = bitRate };
        List<MediaPacket> packets = Encode(options, 160, 96, Count, out _);
        double rate = packets.Sum(packet => packet.Data.Length) * 8.0 * 25 / Count;
        Assert.InRange(rate / bitRate, 0.8, 1.25);
    }

    [Fact]
    public void Better_quality_takes_more()
    {
        int last = 0;
        foreach (int quality in (int[])[0, 30, 60, 90, 100])
        {
            int own = Encode(new Vp9EncoderOptions { Quality = quality }, 96, 64, 5, out _).Sum(packet => packet.Data.Length);
            Assert.True(own > last);
            last = own;
        }
    }

    [Fact]
    public void Decoding_can_begin_where_asked()
    {
        var options = new Vp9EncoderOptions { Effort = VideoEncodeEffort.Fast, KeyInterval = TimeSpan.FromSeconds(1) };
        List<MediaPacket> packets = Encode(options, 64, 64, 60, out MediaTrack track);
        Assert.Equal([0, 25, 50], Enumerable.Range(0, 60).Where(i => packets[i].IsKey));
        int number = 25;
        foreach (VideoFrame frame in Decode(track, packets.Skip(25)))
            Assert.InRange(MovingPictures.ErrorOf(frame, number++), 0, 20);
        Assert.Equal(60, number);
    }

    [Fact]
    public void Another_scene_begins_with_a_key()
    {
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(
            new Vp9EncoderOptions { Effort = VideoEncodeEffort.Fast },
            128,
            96
        );
        for (int i = 0; i < 30; i++)
        {
            using VideoFrame frame = MovingPictures.MakeFrame(128, 96, i, 25, scene: i < 13 ? 0 : 2);
            encoder.Write(frame);
        }

        encoder.Finish();
        List<MediaPacket> packets = Take(encoder);
        Assert.Equal([0, 13], Enumerable.Range(0, 30).Where(i => packets[i].IsKey));
    }

    [Fact]
    public void Pixels_keep_their_colours_and_times()
    {
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(new Vp9EncoderOptions { Quality = 90 }, 50, 34);
        (byte Red, byte Green, byte Blue)[] colors = [(200, 30, 40), (20, 180, 60), (30, 50, 220)];
        double[] times = [0.5, 0.75, 2];
        for (int i = 0; i < 3; i++)
        {
            using PixelBuffer pixels = MovingPictures.Fill(50, 34, colors[i].Red, colors[i].Green, colors[i].Blue);
            encoder.Write(pixels, TimeSpan.FromSeconds(times[i]));
        }

        encoder.Finish();
        List<MediaPacket> packets = Take(encoder);
        Assert.Equal([45_000L, 67_500, 180_000], packets.Select(packet => packet.Time));
        Assert.Equal([22_500L, 112_500, 112_500], packets.Select(packet => packet.Duration));
        int number = 0;
        foreach (VideoFrame frame in Decode(encoder.Track, packets))
        {
            using PixelBuffer pixels = frame.ToPixels();
            Span<byte> row = pixels.GetRow(0, 20);
            Assert.InRange(row[60] - colors[number].Red, -4, 4);
            Assert.InRange(row[61] - colors[number].Green, -4, 4);
            Assert.InRange(row[62] - colors[number].Blue, -4, 4);
            number++;
        }

        Assert.Equal(3, number);
    }

    [Theory]
    [InlineData(MediaFormat.Matroska)]
    [InlineData(MediaFormat.Mp4)]
    [InlineData(MediaFormat.Ivf)]
    public void Files_can_be_read_again(MediaFormat format)
    {
        List<MediaPacket> packets = Encode(
            new Vp9EncoderOptions { Color = new CicpColour(1, 1, 1, false) },
            90,
            70,
            20,
            out MediaTrack track
        );
        using var stream = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(stream, format))
        {
            writer.AddTrack(track);
            foreach (MediaPacket packet in packets)
                writer.Write(packet);
            writer.Finish();
        }

        using VideoReader reader = VideoReader.Open(ByteSource.FromMemory(stream.ToArray()));
        int number = 0;
        while (reader.TryRead(out VideoFrame? frame))
        {
            using (frame)
            {
                Assert.Equal(1, frame.Color?.Matrix);
                Assert.InRange(MovingPictures.ErrorOf(frame, number++), 0, 12);
            }
        }

        Assert.Equal(20, number);
        Assert.Equal(0, reader.DamagedPackets);
    }

    [Fact]
    public void Every_kind_of_pixels_gives_the_same_colours()
    {
        PixelFormat[] formats =
        [
            PixelFormat.Rgb8,
            PixelFormat.Bgra8,
            PixelFormat.Rgba16,
            PixelFormat.Bgra16,
            PixelFormat.RgbaHalf,
            PixelFormat.RgbaFloat,
        ];
        foreach (PixelFormat format in formats)
        {
            using PixelBuffer rgb = MovingPictures.Fill(32, 32, 200, 40, 90);
            using PixelBuffer pixels = PixelBuffer.Allocate(32, 32, format);
            for (int y = 0; y < 32; y++)
                PixelConverter.ConvertRows(
                    rgb.Format,
                    rgb.GetRow(0, y),
                    96,
                    format,
                    pixels.GetRow(0, y),
                    pixels.GetRow(0, y).Length,
                    32,
                    1
                );
            VideoPacketEncoder encoder = VideoPacketEncoder.Create(new Vp9EncoderOptions { Quality = 95 }, 32, 32);
            encoder.Write(pixels, default);
            encoder.Finish();
            foreach (VideoFrame frame in Decode(encoder.Track, Take(encoder)))
            {
                using PixelBuffer made = frame.ToPixels();
                Span<byte> row = made.GetRow(0, 9);
                Assert.InRange(row[30], 196, 204);
                Assert.InRange(row[31], 36, 44);
                Assert.InRange(row[32], 86, 94);
            }
        }

        Assert.Throws<ArgumentException>(() =>
        {
            using PixelBuffer ink = PixelBuffer.Allocate(32, 32, PixelFormat.Cmyk8);
            VideoPacketEncoder.Create(new Vp9EncoderOptions(), 32, 32).Write(ink, default);
        });
    }

    [Fact]
    public void Frames_with_other_colours_are_converted()
    {
        // The same red as red, green and blue, in full range, and as the video has it.
        using VideoFrame first = Plain(32, new CicpColour(1, 1, 1, false), ChromaFormat.Yuv420, 63, 102, 240),
            rgb = Plain(32, new CicpColour(1, 13, 0, true), ChromaFormat.Yuv444, 0, 0, 255),
            full = Plain(32, new CicpColour(1, 1, 1, true), ChromaFormat.Yuv420, 54, 99, 255);
        VideoFrame[] frames = [first, rgb, full];
        for (int start = 0; start < 2; start++)
        {
            VideoPacketEncoder encoder = VideoPacketEncoder.Create(new Vp9EncoderOptions { Quality = 95 }, 32, 32);
            for (int i = start; i < 3; i++)
            {
                using VideoFrame frame = Again(frames[i], i);
                encoder.Write(frame);
            }

            encoder.Finish();
            int count = 0;
            foreach (VideoFrame frame in Decode(encoder.Track, Take(encoder)))
            {
                using PixelBuffer pixels = frame.ToPixels();
                Assert.InRange(pixels.GetRow(0, 9)[30], 250, 255);
                Assert.InRange(pixels.GetRow(0, 9)[31], 0, 5);
                Assert.InRange(pixels.GetRow(0, 9)[32], 0, 5);
                count++;
            }

            Assert.Equal(3 - start, count);
        }

        static VideoFrame Again(VideoFrame frame, int number) =>
            Plain(32, frame.Color, frame.Chroma, frame.ReadPlane(0)[0], frame.ReadPlane(1)[0], frame.ReadPlane(2)[0], number);
    }

    private static VideoFrame Plain(int size, CicpColour? color, ChromaFormat chroma, int y, int u, int v, int number = 0)
    {
        int half = chroma == ChromaFormat.Yuv420 ? size / 2 : size;
        var picture = new Picture<ushort>((size, size), (half, half), (half, half));
        picture.Planes[0].AsSpan().Fill((ushort)y);
        picture.Planes[1].AsSpan().Fill((ushort)u);
        picture.Planes[2].AsSpan().Fill((ushort)v);
        return new VideoFrame(picture, size, size, 8, chroma, color) { Time = TimeSpan.FromSeconds(number / 25.0) };
    }

    [Fact]
    public void A_still_scene_does_not_let_the_next_take_too_much()
    {
        const int Still = 250,
            Count = 400,
            Rate = 150_000;
        var options = new Vp9EncoderOptions { Effort = VideoEncodeEffort.Fast, BitRate = Rate };
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(options, 160, 96);
        for (int i = 0; i < Count; i++)
        {
            using VideoFrame frame = MovingPictures.MakeFrame(160, 96, i < Still ? 0 : i - Still, 25, scene: i < Still ? 0 : 2);
            using VideoFrame own = Timed(frame, i);
            encoder.Write(own);
        }

        encoder.Finish();
        List<MediaPacket> packets = Take(encoder);
        double rate = packets.Skip(Still).Sum(packet => packet.Data.Length) * 8.0 * 25 / (Count - Still);
        Assert.InRange(rate, 0.8 * Rate, 2.2 * Rate);

        static VideoFrame Timed(VideoFrame frame, int number)
        {
            var picture = new Picture<ushort>((192, 128), (96, 64), (96, 64));
            for (int plane = 0; plane < 3; plane++)
            {
                (int width, int height) = frame.GetPlaneSize(plane);
                ushort[] samples = frame.ReadPlane(plane);
                for (int row = 0; row < height; row++)
                    samples.AsSpan(row * width, width).CopyTo(picture.Planes[plane].AsSpan(row * picture.Sizes[plane].Width));
            }

            return new VideoFrame(picture, 160, 96, 8, ChromaFormat.Yuv420, null) { Time = TimeSpan.FromSeconds(number / 25.0) };
        }
    }

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void Noise_and_flashes_are_no_cuts(int depth)
    {
        var random = new Random(8);
        var cuts = new CutFinder(depth);
        int found = 0;
        for (int i = 0; i < 40; i++)
        {
            ushort[] samples = [.. Enumerable.Range(0, 128 * 128).Select(_ => (ushort)(100 + random.Next(-9, 10) << depth - 8))];
            if (cuts.Add(GroupAnalysis.Halve(samples, 128, 128, 128), out _))
                found++;
        }

        Assert.InRange(found, 0, 1);
        cuts = new CutFinder(depth);
        var flashes = new List<int>();
        for (int i = 0; i < 20; i++)
        {
            int scene = i is 9 or >= 15 ? 2 : 0;
            ushort[] samples = MovingPictures.Make(128, 128, i, depth, scene).Planes[0];
            bool isCut = cuts.Add(GroupAnalysis.Halve(samples, 128, 128, 128), out bool wasFlash);
            Assert.Equal(i is 9 or 15, isCut);
            if (wasFlash)
                flashes.Add(i);
        }

        Assert.Equal([10], flashes);
    }

    [Fact]
    public void Keys_come_no_later_than_asked()
    {
        var options = new Vp9EncoderOptions { Effort = VideoEncodeEffort.Fast, KeyInterval = TimeSpan.FromSeconds(1) };
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(options, 64, 64);
        for (int i = 0; i < 70; i++)
        {
            using VideoFrame frame = MovingPictures.MakeFrame(64, 64, i, 30_000 / 1001.0);
            encoder.Write(frame);
        }

        encoder.Finish();
        List<MediaPacket> packets = Take(encoder);
        Assert.Equal([0, 29, 58], Enumerable.Range(0, 70).Where(i => packets[i].IsKey));
    }

    [Fact]
    public void What_does_not_fit_is_refused()
    {
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(new Vp9EncoderOptions(), 64, 48);
        using (VideoFrame frame = MovingPictures.MakeFrame(64, 50, 0, 25))
            Assert.Throws<ArgumentException>(() => encoder.Write(frame));
        using (VideoFrame frame = MovingPictures.MakeFrame(64, 48, 3, 25))
        {
            encoder.Write(frame);
            Assert.Throws<ArgumentException>(() => encoder.Write(frame));
        }

        encoder.Finish();
        encoder.Finish();
        Assert.Single(Take(encoder));
        using (VideoFrame frame = MovingPictures.MakeFrame(64, 48, 4, 25))
            Assert.Throws<InvalidOperationException>(() => encoder.Write(frame));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VideoPacketEncoder.Create(new Vp9EncoderOptions { BitDepth = 12 }, 64, 48)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VideoPacketEncoder.Create(new Vp9EncoderOptions { Quality = 101 }, 64, 48)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VideoPacketEncoder.Create(new Vp9EncoderOptions { BitRate = 0 }, 64, 48)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VideoPacketEncoder.Create(new Vp9EncoderOptions { Color = new CicpColour(1, 1, 0, true) }, 64, 48)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoPacketEncoder.Create(new Vp9EncoderOptions(), 0, 48));
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoPacketEncoder.Create(new Vp9EncoderOptions(), 16385, 48));
    }

    [Fact]
    public void No_picture_gives_no_packet()
    {
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(new Vp9EncoderOptions(), 64, 48);
        encoder.Finish();
        Assert.False(encoder.TryTake(out _));
    }

    private static List<MediaPacket> Encode(Vp9EncoderOptions options, int width, int height, int count, out MediaTrack track)
    {
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(options, width, height);
        for (int i = 0; i < count; i++)
        {
            using VideoFrame frame = MovingPictures.MakeFrame(width, height, i, 25, options.BitDepth);
            encoder.Write(frame);
        }

        encoder.Finish();
        track = encoder.Track;
        return Take(encoder);
    }

    private static List<MediaPacket> Take(VideoPacketEncoder encoder)
    {
        var packets = new List<MediaPacket>();
        while (encoder.TryTake(out MediaPacket packet))
            packets.Add(packet);
        return packets;
    }

    private static IEnumerable<VideoFrame> Decode(MediaTrack track, IEnumerable<MediaPacket> packets)
    {
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track)!;
        foreach (MediaPacket packet in packets)
        {
            Assert.True(decoder.TryDecode(packet));
            while (decoder.TryTake(out VideoFrame? frame))
            {
                using (frame)
                    yield return frame;
            }
        }
    }
}
