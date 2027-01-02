using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Video;
using Darkraise.Video.Encoders;
using Darkraise.Video.H264;
using Darkraise.Video.H264.Encoding;
using static Darkraise.Tests.Video.Encoders.EncodedVideo;

namespace Darkraise.Tests.Video.Encoders;

public sealed class H264EncoderTests
{
    // Each picture that is made must be what a decoder makes, sample for sample: else errors grow from one to the next.
    [Theory]
    [InlineData(2, 2, false)]
    [InlineData(16, 16, false)]
    [InlineData(18, 70, false)]
    [InlineData(64, 64, true)]
    [InlineData(130, 66, false)]
    [InlineData(132, 78, true)]
    public void A_decoder_makes_the_same_pictures(int width, int height, bool isFast)
    {
        // The second is shown last, and those between are made from both sides; the last has its list in an unusual order.
        (int Order, int[] First, int[] Second, int Quantizer, bool IsKept, int[] Dropped)[] plans =
        [
            (0, [], [], 20, true, []),
            (16, [0], [], 4, true, []),
            (8, [0], [16], 30, true, []),
            (4, [0, 8], [8, 16], 10, true, []),
            (6, [4], [8], 51, false, []),
            (12, [0, 16, 8], [16], 38, true, [4]),
            (18, [8, 12, 0], [], 27, true, [0, 8]),
        ];
        var stream = new H264StreamWriter(
            width,
            height,
            new CicpColour(1, 1, 1, false),
            H264Level.Find(9, 9, 60, 0)!.Value,
            5,
            3
        );
        var encoder = new H264PictureEncoder(
            stream,
            H264Level.Find(9, 9, 60, 0)!.Value,
            isFast ? H264SearchDepth.Fast : new H264SearchDepth()
        );
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(
            new MediaTrack
            {
                Kind = MediaKind.Video,
                Codec = MediaCodecs.H264,
                TimeBase = new MediaTimeBase(1, 25),
                Width = width,
                Height = height,
                CodecData = stream.Configuration,
            },
            new VideoDecodeOptions().WithH264()
        )!;
        var random = new Random(3);
        var kept = new SortedDictionary<int, H264Kept>();
        var made = new Dictionary<int, ushort[][]>();
        int number = 0;
        foreach (var plan in plans)
        {
            Picture<ushort> picture = MovingPictures.Make(width, height, plan.Order, square: 16);
            for (int i = 0; i < picture.Planes[0].Length; i++)
                picture.Planes[0][i] = (ushort)Math.Clamp(picture.Planes[0][i] + random.Next(-9, 10), 0, 255);
            H264Kept[][] references =
            [
                [.. plan.First.Select(one => kept[one])],
                [.. plan.Second.Select(one => kept[one])],
            ];
            H264Kept own = encoder.Take(number, plan.Order);
            byte[] data = encoder.Encode(
                picture,
                new H264PicturePlan
                {
                    Slice = new H264SlicePlan
                    {
                        Kind =
                            plan.First.Length == 0 ? H264SliceKind.I
                            : plan.Second.Length == 0 ? H264SliceKind.P
                            : H264SliceKind.B,
                        IsKey = plan.First.Length == 0,
                        IsReference = plan.IsKept,
                        Number = number,
                        Order = plan.Order,
                        References =
                        [
                            [.. references[0].Select(Name)],
                            [.. references[1].Select(Name)],
                        ],
                        Kept = [.. kept.Values.Select(Name)],
                        Dropped = [.. plan.Dropped.Select(one => kept[one].Number)],
                    },
                    References = references,
                    Guesses = [new Vector[plan.First.Length][], new Vector[plan.Second.Length][]],
                    Quantizer = plan.Quantizer,
                },
                own,
                2
            );
            made[plan.Order] = [.. own.Frame.Samples!.Planes.Select(plane => plane.ToArray())];
            foreach (int one in plan.Dropped)
            {
                encoder.Drop(kept[one]);
                kept.Remove(one);
            }

            if (plan.IsKept)
            {
                kept[plan.Order] = own;
                number++;
            }
            else
                encoder.Drop(own);

            Assert.True(decoder.TryDecode(new MediaPacket(0, plan.Order, plan.Order, 1, plan.First.Length == 0, data)));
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
                    int stride = plane == 0 ? width + 15 & ~15 : (width + 15 & ~15) / 2,
                        own = plane == 0 ? width : width / 2;
                    ushort[] samples = frame.ReadPlane(plane);
                    for (int i = 0; i < samples.Length; i++)
                        Assert.Equal(expected[plane][i / own * stride + i % own], samples[i]);
                }
            }

            count++;
        }

        Assert.Equal(plans.Length, count);

        static (int, int) Name(H264Kept one) => (one.Number, one.Order);
    }

    // More bits can wait at the end than there is room for behind them, and what is carried over can go far back.
    [Fact]
    public void Symbols_come_back()
    {
        var random = new Random(5);
        var writer = new H264ArithmeticWriter();
        for (int trial = 0; trial < 500; trial++)
        {
            (int Context, int Value)[] symbols =
            [
                .. Enumerable
                    .Range(0, random.Next(200))
                    .Select(_ => (random.Next(-2, 60), random.Next(trial % 7 == 0 ? 30 : 2) == 0 ? 1 : 0)),
            ];
            writer.Begin(1, 26);
            foreach ((int context, int value) in symbols)
            {
                if (context == -2)
                    writer.WriteEnd(false);
                else if (context == -1)
                    writer.WriteEven(value);
                else
                    writer.Write(context, value);
            }

            writer.WriteEnd(true);
            var bits = new H264Bits();
            bits.Load(writer.Data);
            var reader = new H264Arithmetic(bits);
            reader.Reset(1, 26);
            reader.Begin();
            foreach ((int context, int value) in symbols)
            {
                if (context == -2)
                    Assert.False(reader.DecodeEnd());
                else
                    Assert.Equal(value, context == -1 ? reader.DecodeEven() : reader.Decode(context));
            }

            Assert.True(reader.DecodeEnd());
        }
    }

    // Rows of a picture are encoded at once, and the first ones ask for the lists together.
    [Fact]
    public void Lists_are_whole_for_every_thread()
    {
        for (int trial = 0; trial < 50; trial++)
        {
            var stream = new H264StreamWriter(16, 16, new CicpColour(1, 1, 1, false), H264Level.Find(1, 1, 60, 0)!.Value, 4, 3);
            using var begin = new Barrier(4);
            Thread[] threads = new Thread[4];
            bool[] isWhole = new bool[4];
            for (int i = 0; i < 4; i++)
            {
                int own = i;
                threads[i] = new Thread(() =>
                {
                    begin.SignalAndWait();
                    int[][] lists = stream.Set.ScalesOf8(stream.Sequence);
                    isWhole[own] = Array.TrueForAll(lists, list => list is not null && list[^1] != 0);
                });
                threads[i].Start();
            }

            foreach (Thread thread in threads)
                thread.Join();
            Assert.DoesNotContain(false, isWhole);
        }
    }

    // Large pictures leave room for four or five that others are made from, which small ones do not reach by themselves.
    [Theory]
    [InlineData(4, 8, 3)]
    [InlineData(5, 16, 4)]
    [InlineData(5, 8, 3)]
    public void The_limits_of_large_pictures_hold(int kept, int group, int reordered)
    {
        const int Width = 80,
            Height = 48,
            Count = 70,
            Second = 1000;
        H264Level level = H264Level.Find(5, 3, 60, 0)!.Value;
        var stream = new H264StreamWriter(Width, Height, new CicpColour(1, 1, 1, false), level, kept, reordered);
        var encoder = new H264VideoEncoder(
            stream,
            new H264Limits(level, kept, group, reordered),
            Width,
            Height,
            H264SearchDepth.Fast,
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
            encoder.Add(MovingPictures.Make(Width, Height, i, scene: scene, square: 16), time, duration);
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
            Codec = MediaCodecs.H264,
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
            new H264EncoderOptions { Effort = VideoEncodeEffort.Fast },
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

    // No macroblock may take many more bits than its samples do, which are then told as they are.
    [Fact]
    public void Noise_is_kept_as_it_is()
    {
        const int Width = 64,
            Height = 48,
            Macroblocks = 12;
        var random = new Random(4);
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(new H264EncoderOptions { Quality = 100 }, Width, Height);
        var made = new List<ushort[]>();
        for (int i = 0; i < 3; i++)
        {
            Picture<ushort> picture = MovingPictures.Make(Width, Height, i, square: 16);
            foreach (ushort[] plane in picture.Planes)
            {
                for (int k = 0; k < plane.Length; k++)
                    plane[k] = (ushort)random.Next(256);
            }

            made.Add(picture.Planes[0][..(Width * Height)]);
            using var frame = new VideoFrame(picture, Width, Height, 8, ChromaFormat.Yuv420, null)
            {
                Time = TimeSpan.FromSeconds(i / 25.0),
            };
            encoder.Write(frame);
        }

        encoder.Finish();
        List<MediaPacket> packets = Take(encoder);
        Assert.All(packets, packet => Assert.InRange(packet.Data.Length, 384 * Macroblocks, 390 * Macroblocks + 40));
        int number = 0;
        foreach (VideoFrame frame in Decode(encoder.Track, packets))
            Assert.Equal(made[number++], frame.ReadPlane(0));
        Assert.Equal(3, number);
    }

    // So many symbols may stand in a byte; words of zeros make up for more.
    [Theory]
    [InlineData(96, 0)]
    [InlineData(96 + 32 * 20, 60)]
    [InlineData(96 + 32 * 20 + 1, 63)]
    public void Many_symbols_are_followed_by_zeros(int symbols, int least)
    {
        var stream = new H264StreamWriter(16, 16, new CicpColour(1, 1, 1, false), H264Level.Find(1, 1, 60, 0)!.Value, 4, 3);
        byte[] data = stream.Finish(new H264SlicePlan { IsKey = true }, [1, 2], [3, 4, 0x80], symbols);
        const int Head = 4,
            Slice = 6;
        Assert.Equal(data.Length - Head, data[2] << 8 | data[3]);
        int zeros = data.Length - Head - Slice;
        Assert.Equal(0, zeros % 3);
        Assert.InRange(data.Length - Head, Math.Max(least, Slice), Math.Max(least + 2, Slice));
        for (int i = 0; i < zeros; i++)
            Assert.Equal(i % 3 == 2 ? 3 : 0, data[Head + Slice + i]);
    }

    [Theory]
    [InlineData(VideoEncodeEffort.Good)]
    [InlineData(VideoEncodeEffort.Fast)]
    public void Pictures_come_back_in_their_order(VideoEncodeEffort effort)
    {
        List<MediaPacket> packets = Encode(new H264EncoderOptions { Effort = effort }, 90, 70, 40, out MediaTrack track);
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
        List<MediaPacket> one = Encode(new H264EncoderOptions { Threads = 1 }, 200, 200, 12, out _),
            many = Encode(new H264EncoderOptions { Threads = 5 }, 200, 200, 12, out _);
        Assert.Equal(one.Count, many.Count);
        for (int i = 0; i < one.Count; i++)
            Assert.True(one[i].Data.Span.SequenceEqual(many[i].Data.Span));
    }

    [Fact]
    public void The_bit_rate_is_kept()
    {
        const int Count = 200,
            Rate = 100_000;
        var options = new H264EncoderOptions { Effort = VideoEncodeEffort.Fast, BitRate = Rate };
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
            int own = Encode(new H264EncoderOptions { Quality = quality }, 96, 64, 5, out _).Sum(packet => packet.Data.Length);
            Assert.True(own > last);
            last = own;
        }
    }

    [Fact]
    public void Decoding_can_begin_where_asked()
    {
        var options = new H264EncoderOptions { Effort = VideoEncodeEffort.Fast, KeyInterval = TimeSpan.FromSeconds(1) };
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
        List<MediaPacket> packets = Encode(new H264EncoderOptions(), 90, 70, 20, out MediaTrack track);
        using var stream = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(stream, format))
        {
            writer.AddTrack(track);
            foreach (MediaPacket packet in packets)
                writer.Write(packet);
            writer.Finish();
        }

        using VideoReader reader = VideoReader.Open(ByteSource.FromMemory(stream.ToArray()), new VideoDecodeOptions().WithH264());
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
        Assert.Throws<ArgumentException>(() => VideoPacketEncoder.Create(new H264EncoderOptions(), 63, 48));
        Assert.Throws<ArgumentException>(() => VideoPacketEncoder.Create(new H264EncoderOptions(), 64, 47));
        Assert.Throws<ArgumentException>(() => VideoPacketEncoder.Create(new H264EncoderOptions(), 64, 17000));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VideoPacketEncoder.Create(new H264EncoderOptions { Quality = 101 }, 64, 48)
        );
    }

    // The level is that of 60 pictures a second, or a higher one for the bits.
    [Theory]
    [InlineData(1920, 1080, null, 42)]
    [InlineData(1280, 720, null, 32)]
    [InlineData(352, 288, null, 30)]
    [InlineData(352, 288, 14_000_000, 31)]
    [InlineData(3840, 2160, null, 52)]
    public void The_level_allows_the_video(int width, int height, int? bitRate, int level)
    {
        MediaTrack track = VideoPacketEncoder.Create(new H264EncoderOptions { BitRate = bitRate }, width, height).Track;
        Assert.Equal(level, track.CodecData.Span[3]);
    }
}
