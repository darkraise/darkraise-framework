using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Video;
using Darkraise.Video.Encoders;
using Darkraise.Video.Hevc;
using Darkraise.Video.Hevc.Encoding;
using static Darkraise.Tests.Video.Encoders.EncodedVideo;
using HevcBitWriter = Darkraise.Imaging.Codecs.Heic.Hevc.Encoding.HevcBitWriter;

namespace Darkraise.Tests.Video.Encoders;

public sealed class HevcEncoderTests
{
    // Each picture that is made must be what a decoder makes, sample for sample: else errors grow from one to the next.
    [Theory]
    [InlineData(2, 2, 8, false)]
    [InlineData(16, 16, 10, false)]
    [InlineData(18, 70, 8, false)]
    [InlineData(64, 64, 8, true)]
    [InlineData(130, 66, 10, false)]
    [InlineData(132, 78, 8, true)]
    public void A_decoder_makes_the_same_pictures(int width, int height, int bits, bool isFast)
    {
        // The second is shown last, and those between are made from both sides.
        Plan[] plans =
        [
            new(0, [], [], 20),
            new(16, [0], [], 4),
            new(8, [0], [16], 30),
            new(4, [0, 8], [8, 16], 10),
            new(6, [4], [8], 51, IsKept: false),
            new(12, [0, 16, 8], [16], 38, Dropped: [4]),
            new(18, [8, 12, 0], [], 27, Dropped: [0, 8]),
        ];
        var random = new Random(3);
        MakeAndCompare(
            width,
            height,
            bits,
            isFast,
            plans,
            order =>
            {
                Picture<ushort> picture = MovingPictures.Make(width, height, order, square: 8);
                foreach (ushort[] plane in picture.Planes)
                {
                    int noise = plane == picture.Planes[0] ? 9 : 0;
                    for (int i = 0; i < plane.Length; i++)
                        plane[i] = (ushort)(Math.Clamp(plane[i] + random.Next(-noise, noise + 1), 0, 255) << bits - 8);
                }

                return picture;
            }
        );
    }

    // Four blocks can cost exactly as much as the one around them here.
    [Fact]
    public void Pictures_of_one_grey_come_back()
    {
        const int Width = 60,
            Height = 80;
        MakeAndCompare(
            Width,
            Height,
            8,
            false,
            [new(0, [], [], 31), new(1, [0], [0], 29, IsKept: false), new(2, [0], [], 6)],
            _ =>
            {
                var picture = new Picture<ushort>(HevcPictureEncoder.SizesOf(Width, Height));
                foreach (ushort[] plane in picture.Planes)
                    plane.AsSpan().Fill(127);
                return picture;
            }
        );
    }

    private sealed record Plan(int Order, int[] First, int[] Second, int Quantizer, bool IsKept = true, int[]? Dropped = null);

    private static void MakeAndCompare(
        int width,
        int height,
        int bits,
        bool isFast,
        Plan[] plans,
        Func<int, Picture<ushort>> make
    )
    {
        HevcVideoLevel level = HevcVideoLevel.Find(136, 136, 60, 0, out bool isHigh)!.Value;
        var stream = new HevcStreamWriter(width, height, bits, new CicpColour(1, 1, 1, false), level, isHigh, 5, 3);
        var encoder = new HevcPictureEncoder(stream, isFast ? HevcSearchDepth.Fast : new HevcSearchDepth());
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(
            new MediaTrack
            {
                Kind = MediaKind.Video,
                Codec = MediaCodecs.Hevc,
                TimeBase = new MediaTimeBase(1, 25),
                Width = width,
                Height = height,
                CodecData = stream.Configuration,
            },
            new VideoDecodeOptions().WithHevc()
        )!;
        var kept = new SortedDictionary<int, HevcKept>();
        var made = new Dictionary<int, ushort[][]>();
        foreach (Plan plan in plans)
        {
            bool isKey = plan.First.Length == 0;
            HevcKept own = encoder.Take(plan.Order);
            byte[] data = encoder.Encode(
                make(plan.Order),
                new HevcPicturePlan
                {
                    Slice = new HevcSlicePlan
                    {
                        Kind =
                            isKey ? HevcSliceHeader.TypeI
                            : plan.Second.Length == 0 ? HevcSliceHeader.TypeP
                            : HevcSliceHeader.TypeB,
                        IsKey = isKey,
                        IsReference = plan.IsKept,
                        Order = plan.Order,
                        Held = [.. kept.Keys.Select(one => one - plan.Order)],
                        References =
                        [
                            [.. plan.First.Select(one => one - plan.Order)],
                            [.. plan.Second.Select(one => one - plan.Order)],
                        ],
                        Collocated = isKey ? null : (plan.Second.Length == 0 ? 0 : 1, 0),
                        Quantizer = plan.Quantizer,
                    },
                    References =
                    [
                        [.. plan.First.Select(one => kept[one])],
                        [.. plan.Second.Select(one => kept[one])],
                    ],
                    Guesses = [new Vector[plan.First.Length][], new Vector[plan.Second.Length][]],
                },
                own,
                2
            );
            made[plan.Order] = [.. own.Samples.Planes.Select(plane => plane.ToArray())];
            foreach (int one in plan.Dropped ?? [])
            {
                encoder.Drop(kept[one]);
                kept.Remove(one);
            }

            if (plan.IsKept)
                kept[plan.Order] = own;
            else
                encoder.Drop(own);
            Assert.True(decoder.TryDecode(new MediaPacket(0, plan.Order, plan.Order, 1, isKey, data)));
        }

        decoder.Finish();
        int count = 0;
        while (decoder.TryTake(out VideoFrame? frame))
        {
            using (frame)
            {
                ushort[][] expected = made[(int)Math.Round(frame.Time.TotalSeconds * 25)];
                for (int plane = 0; plane < 3; plane++)
                {
                    int stride = plane == 0 ? width + 7 & ~7 : (width + 7 & ~7) / 2,
                        own = plane == 0 ? width : width / 2;
                    ushort[] samples = frame.ReadPlane(plane);
                    for (int i = 0; i < samples.Length; i++)
                        Assert.Equal(expected[plane][i / own * stride + i % own], samples[i]);
                }
            }

            count++;
        }

        Assert.Equal(plans.Length, count);
    }

    // The values of noise are as large as any get.
    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void Noise_comes_back(int bits)
    {
        const int Width = 64,
            Height = 48;
        var random = new Random(4);
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(
            new HevcEncoderOptions { Quality = 100, BitDepth = bits },
            Width,
            Height
        );
        var made = new List<ushort[]>();
        for (int i = 0; i < 3; i++)
        {
            Picture<ushort> picture = MovingPictures.Make(Width, Height, i, square: 8);
            foreach (ushort[] plane in picture.Planes)
            {
                for (int k = 0; k < plane.Length; k++)
                    plane[k] = (ushort)(random.Next(2) * ((1 << bits) - 1));
            }

            made.Add(picture.Planes[0][..(Width * Height)]);
            using var frame = new VideoFrame(picture, Width, Height, bits, ChromaFormat.Yuv420, null)
            {
                Time = TimeSpan.FromSeconds(i / 25.0),
            };
            encoder.Write(frame);
        }

        encoder.Finish();
        int number = 0;
        foreach (VideoFrame frame in Decode(encoder.Track, Take(encoder)))
        {
            ushort[] samples = frame.ReadPlane(0);
            for (int i = 0; i < samples.Length; i++)
                Assert.InRange(Math.Abs(samples[i] - made[number][i]), 0, 4 << bits - 8);
            number++;
        }

        Assert.Equal(3, number);
    }

    // A decoder makes what the encoder made, so only the source tells whether that was a good choice.
    [Theory]
    [InlineData(VideoEncodeEffort.Good, 8)]
    [InlineData(VideoEncodeEffort.Good, 10)]
    [InlineData(VideoEncodeEffort.Fast, 10)]
    public void Black_turns_white(VideoEncodeEffort effort, int bits)
    {
        const int Width = 192,
            Height = 128,
            Count = 12;
        int most = (1 << bits) - 1;
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(
            new HevcEncoderOptions { Effort = effort, BitDepth = bits },
            Width,
            Height
        );
        for (int i = 0; i < Count; i++)
        {
            Picture<ushort> picture = MovingPictures.Make(Width, Height, i);
            picture.Planes[0].AsSpan().Fill((ushort)ValueOf(i));
            foreach (ushort[] plane in picture.Planes[1..])
                plane.AsSpan().Fill((ushort)(1 << bits - 1));
            using var frame = new VideoFrame(picture, Width, Height, bits, ChromaFormat.Yuv420, new CicpColour(1, 1, 1, true))
            {
                Time = TimeSpan.FromSeconds(i / 25.0),
            };
            encoder.Write(frame);
        }

        encoder.Finish();
        // Without colours in the options the range is the narrow one.
        int number = 0;
        foreach (VideoFrame frame in Decode(encoder.Track, Take(encoder)))
        {
            int expected = (16 << bits - 8) + ValueOf(number++) * (219 << bits - 8) / most;
            foreach (ushort sample in frame.ReadPlane(0))
                Assert.InRange(sample, expected - (4 << bits - 8), expected + (4 << bits - 8));
        }

        Assert.Equal(Count, number);

        int ValueOf(int number) => number < Count / 2 ? 0 : most;
    }

    // The rows of a picture are parts of their own, whose lengths count the bytes that keep start codes out.
    [Fact]
    public void Lengths_count_bytes_that_are_put_in()
    {
        var part = new HevcBitWriter();
        foreach (byte value in (byte[])[0, 0, 0, 0, 1, 0, 0, 7, 0, 0, 3, 9])
            part.WriteBits(value, 8);
        Assert.Equal(15, part.EscapedLength());
        var whole = new HevcBitWriter();
        whole.WriteBits(0x80, 8);
        whole.Append(part);
        Assert.Equal((byte[])[2, 1, 0x80, 0, 0, 3, 0, 0, 3, 1, 0, 0, 7, 0, 0, 3, 3, 9], whole.ToNalUnit(1));
        part.Clear();
        Assert.Equal(0, part.EscapedLength());
    }

    // Large pictures leave room for four or five that others are made from, which small ones do not reach by themselves.
    [Theory]
    [InlineData(5, 16, 4)]
    [InlineData(6, 16, 4)]
    public void The_limits_of_large_pictures_hold(int kept, int group, int reordered)
    {
        const int Width = 80,
            Height = 48,
            Count = 70,
            Second = 1000;
        HevcVideoLevel level = HevcVideoLevel.Find(Width, Height, 60, 0, out bool isHigh)!.Value;
        var stream = new HevcStreamWriter(Width, Height, 8, new CicpColour(1, 1, 1, false), level, isHigh, kept, reordered);
        var encoder = new HevcVideoEncoder(
            stream,
            new HevcLimits(level, isHigh, kept, group, reordered),
            Width,
            Height,
            8,
            HevcSearchDepth.Fast,
            new GroupSettings { Second = Second, KeyInterval = 3 * Second }
        );
        // Scenes begin at two places, one of them within a group, and pictures are shown for as long as they like.
        var random = new Random(8);
        var pictures = new List<(long Time, int Number, int Scene)>();
        long time = 500;
        for (int i = 0; i < Count; i++)
        {
            int scene = i is >= 21 and < 45 ? 1 : 0,
                duration = random.Next(6) == 0 ? random.Next(1, 900) : 40;
            pictures.Add((time, i, scene));
            encoder.Add(MovingPictures.Make(Width, Height, i, scene: scene, square: 8), time, duration);
            time += duration;
        }

        encoder.Finish();
        var packets = new List<MediaPacket>();
        while (encoder.TryTake(out EncodedPacket packet))
            packets.Add(new MediaPacket(0, packet.Time, packet.DecodeTime, packet.Duration, packet.IsKey, packet.Data));
        Assert.Equal(Count, packets.Count);
        Assert.Contains(packets, packet => packet.IsKey && packet.Time == pictures[21].Time);
        Assert.All(packets, packet => Assert.True(packet.DecodeTime <= packet.Time));
        for (int i = 1; i < Count; i++)
            Assert.True(packets[i].DecodeTime > packets[i - 1].DecodeTime);
        var track = new MediaTrack
        {
            Kind = MediaKind.Video,
            Codec = MediaCodecs.Hevc,
            TimeBase = new MediaTimeBase(1, Second),
            Width = Width,
            Height = Height,
            CodecData = stream.Configuration,
        };
        int next = 0;
        foreach (VideoFrame frame in Decode(track, packets))
        {
            (long shown, int number, int scene) = pictures[next++];
            Assert.Equal(shown, (long)Math.Round(frame.Time.TotalSeconds * Second));
            Assert.InRange(MovingPictures.ErrorOf(frame, number, scene), 0, 20);
        }

        Assert.Equal(Count, next);
    }

    // The first pictures are decoded a little before the video begins, and not as long before as the first one is shown.
    [Fact]
    public void A_title_does_not_move_the_beginning()
    {
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(
            new HevcEncoderOptions { Effort = VideoEncodeEffort.Fast },
            32,
            32
        );
        for (int i = 0; i < 20; i++)
        {
            using PixelBuffer pixels = MovingPictures.Fill(32, 32, (byte)(i * 9), 80, 80);
            encoder.Write(pixels, TimeSpan.FromSeconds(i == 0 ? 0 : 10 + i / 25.0));
        }

        encoder.Finish();
        List<MediaPacket> packets = Take(encoder);
        Assert.InRange(packets[0].DecodeTime, -4 * 3600, -1);
        for (int i = 1; i < packets.Count; i++)
            Assert.InRange(packets[i].DecodeTime, packets[i - 1].DecodeTime + 1, packets[i].Time);
    }

    [Theory]
    [InlineData(VideoEncodeEffort.Good, 8)]
    [InlineData(VideoEncodeEffort.Fast, 8)]
    [InlineData(VideoEncodeEffort.Fast, 10)]
    public void Pictures_come_back_in_their_order(VideoEncodeEffort effort, int bits)
    {
        var options = new HevcEncoderOptions { Effort = effort, BitDepth = bits };
        List<MediaPacket> packets = Encode(options, 90, 70, 40, out MediaTrack track, bits);
        Assert.Equal(40, packets.Count);
        Assert.True(packets[0].IsKey);
        Assert.Equal(Enumerable.Range(0, 40).Select(i => i * 3600L), packets.Select(packet => packet.Time).Order());
        Assert.All(packets, packet => Assert.True(packet.DecodeTime <= packet.Time));
        for (int i = 1; i < packets.Count; i++)
            Assert.True(packets[i].DecodeTime > packets[i - 1].DecodeTime);
        int number = 0;
        foreach (VideoFrame frame in Decode(track, packets))
        {
            Assert.Equal(TimeSpan.FromSeconds(number / 25.0), frame.Time);
            Assert.InRange(MovingPictures.ErrorOf(frame, number++), 0, 12);
        }

        Assert.Equal(40, number);
    }

    [Fact]
    public void Threads_change_nothing()
    {
        List<MediaPacket> one = Encode(new HevcEncoderOptions { Threads = 1 }, 200, 200, 12, out _),
            many = Encode(new HevcEncoderOptions { Threads = 5 }, 200, 200, 12, out _);
        Assert.Equal(one.Count, many.Count);
        for (int i = 0; i < one.Count; i++)
            Assert.True(one[i].Data.Span.SequenceEqual(many[i].Data.Span));
    }

    [Fact]
    public void The_bit_rate_is_kept()
    {
        const int Count = 200,
            Rate = 100_000;
        var options = new HevcEncoderOptions { Effort = VideoEncodeEffort.Fast, BitRate = Rate };
        List<MediaPacket> packets = Encode(options, 160, 96, Count, out _);
        double rate = packets.Sum(packet => packet.Data.Length) * 8.0 * 25 / Count;
        Assert.InRange(rate / Rate, 0.8, 1.25);
    }

    [Fact]
    public void Better_quality_takes_more()
    {
        int last = 0;
        foreach (int quality in (int[])[0, 30, 60, 90, 100])
        {
            int own = Encode(new HevcEncoderOptions { Quality = quality }, 96, 64, 5, out _).Sum(packet => packet.Data.Length);
            Assert.True(own > last);
            last = own;
        }
    }

    [Fact]
    public void Decoding_can_begin_where_asked()
    {
        var options = new HevcEncoderOptions { Effort = VideoEncodeEffort.Fast, KeyInterval = TimeSpan.FromSeconds(1) };
        List<MediaPacket> packets = Encode(options, 64, 64, 60, out MediaTrack track);
        Assert.Equal([0, 25, 50], Enumerable.Range(0, 60).Where(i => packets[i].IsKey));
        int number = 25;
        foreach (VideoFrame frame in Decode(track, packets.Skip(25)))
            Assert.InRange(MovingPictures.ErrorOf(frame, number++), 0, 20);
        Assert.Equal(60, number);
    }

    [Theory]
    [InlineData(MediaFormat.Matroska)]
    [InlineData(MediaFormat.Mp4)]
    [InlineData(MediaFormat.MpegTs)]
    public void Files_can_be_read_again(MediaFormat format)
    {
        List<MediaPacket> packets = Encode(new HevcEncoderOptions(), 90, 70, 20, out MediaTrack track);
        using var stream = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(stream, format))
        {
            writer.AddTrack(track);
            foreach (MediaPacket packet in packets)
                writer.Write(packet);
            writer.Finish();
        }

        using VideoReader reader = VideoReader.Open(ByteSource.FromMemory(stream.ToArray()), new VideoDecodeOptions().WithHevc());
        int number = 0;
        while (reader.TryRead(out VideoFrame? frame))
        {
            using (frame)
            {
                Assert.Equal(new CicpColour(6, 6, 6, false), frame.Color);
                Assert.Equal(number * 0.04, frame.Time.TotalSeconds, 0.001);
                Assert.InRange(MovingPictures.ErrorOf(frame, number++), 0, 12);
            }
        }

        Assert.Equal(20, number);
        Assert.Equal(0, reader.DamagedPackets);
    }

    [Fact]
    public void What_does_not_fit_is_refused()
    {
        Assert.Throws<ArgumentException>(() => VideoPacketEncoder.Create(new HevcEncoderOptions(), 63, 48));
        Assert.Throws<ArgumentException>(() => VideoPacketEncoder.Create(new HevcEncoderOptions(), 64, 47));
        Assert.Throws<ArgumentException>(() => VideoPacketEncoder.Create(new HevcEncoderOptions(), 64, 17000));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VideoPacketEncoder.Create(new HevcEncoderOptions { Quality = 101 }, 64, 48)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VideoPacketEncoder.Create(new HevcEncoderOptions { BitDepth = 12 }, 64, 48)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VideoPacketEncoder.Create(new HevcEncoderOptions { Color = new CicpColour(300, 1, 1, false) }, 64, 48)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VideoPacketEncoder.Create(new HevcEncoderOptions { Color = new CicpColour(1, -1, 1, false) }, 64, 48)
        );
    }

    // The level is that of 60 pictures a second, or a higher one for the bits; the first byte also tells the tier.
    [Theory]
    [InlineData(1920, 1080, null, 8, 123, 1)]
    [InlineData(1920, 1080, null, 10, 123, 2)]
    [InlineData(1280, 720, null, 8, 120, 1)]
    [InlineData(352, 288, null, 8, 63, 1)]
    [InlineData(3840, 2160, null, 8, 153, 1)]
    [InlineData(1920, 1080, 30_000_000, 8, 123, 0x21)]
    public void The_level_allows_the_video(int width, int height, int? bitRate, int bits, int level, int profile)
    {
        var options = new HevcEncoderOptions { BitRate = bitRate, BitDepth = bits };
        ReadOnlySpan<byte> data = VideoPacketEncoder.Create(options, width, height).Track.CodecData.Span;
        Assert.Equal(profile, data[1]);
        Assert.Equal(level, data[12]);
    }
}
