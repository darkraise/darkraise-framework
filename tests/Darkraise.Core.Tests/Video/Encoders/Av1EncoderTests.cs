using System.Numerics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Video;
using Darkraise.Video.Av1.Encoding;
using Darkraise.Video.Encoders;
using static Darkraise.Tests.Video.Encoders.EncodedVideo;

namespace Darkraise.Tests.Video.Encoders;

public sealed class Av1EncoderTests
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
    public void A_decoder_makes_the_same_pictures(int width, int height, int bitDepth, bool isFast)
    {
        // The second is shown last, and those between are made from both sides.
        Av1FramePlan[] plans =
        [
            Plan(0, 60) with
            {
                IsKey = true,
                Kept = 255,
            },
            Plan(8, 1) with
            {
                IsShown = false,
                Kept = 2,
            },
            Plan(4, 90) with
            {
                References = [0, 0, 0, 0, 1, 1, 1],
                Kept = 4,
                Odds = 4,
            },
            Plan(6, 255) with
            {
                References = [2, 0, 0, 0, 1, 1, 1],
                Kept = 8,
                Odds = 0,
            },
            Plan(9, 140) with
            {
                References = [1, 3, 2, 0, 1, 1, 1],
                Kept = 1,
                Odds = 2,
            },
        ];
        AssertSame(width, height, bitDepth, isFast, plans, 0);
    }

    // The nearest two pictures of the seven are both among those from behind: AV1 has a name for few such pairs.
    [Fact]
    public void Pairs_without_a_name_are_not_taken()
    {
        Av1FramePlan[] plans =
        [
            Plan(0, 100) with
            {
                IsKey = true,
                Kept = 255,
            },
            Plan(10, 100) with
            {
                Kept = 2,
            },
            Plan(20, 100) with
            {
                Kept = 4,
            },
            Plan(15, 20) with
            {
                References = [0, 0, 0, 0, 1, 2, 0],
                Kept = 8,
            },
            Plan(14, 20) with
            {
                References = [0, 0, 0, 0, 1, 3, 0],
                Kept = 1,
            },
        ];
        AssertSame(72, 72, 8, false, plans, 0);
        AssertSame(72, 72, 8, false, plans, 9);
    }

    private static Av1FramePlan Plan(int order, int step) => new() { Order = order, Step = step };

    private static void AssertSame(int width, int height, int bitDepth, bool isFast, Av1FramePlan[] plans, int noise)
    {
        var random = new Random(3);
        var encoder = new Av1VideoFrameEncoder(
            width,
            height,
            bitDepth,
            null,
            25,
            isFast ? Av1SearchDepth.Fast : new Av1SearchDepth()
        );
        var decoder = new Av1Decoder { IsVideo = true };
        foreach (Av1FramePlan plan in plans)
        {
            Picture<ushort> picture = MovingPictures.Make(width, height, plan.Order, bitDepth);
            for (int i = 0; i < picture.Planes[0].Length && noise > 0; i++)
                picture.Planes[0][i] = (ushort)Math.Clamp(picture.Planes[0][i] + random.Next(-noise, noise + 1), 0, 255);
            byte[] frame = encoder.Plan(picture, plan)(2),
                shown = plan.IsShown ? [] : Av1StreamWriter.WriteShown(1),
                data = [0x12, 0, .. plan.IsKey ? encoder.Stream.SequenceData : [], .. frame, .. shown];
            Av1Picture made = Assert.Single(decoder.Decode(data, 0, data.Length, default)).Picture;
            Av1Picture own = encoder.MadeIn(BitOperations.TrailingZeroCount(plan.Kept));
            Assert.Equal(own.Y.Samples, made.Y.Samples);
            Assert.Equal(own.U!.Samples, made.U!.Samples);
            Assert.Equal(own.V!.Samples, made.V!.Samples);
        }
    }

    [Theory]
    [InlineData(VideoEncodeEffort.Good, 8)]
    [InlineData(VideoEncodeEffort.Fast, 8)]
    [InlineData(VideoEncodeEffort.Fast, 10)]
    public void Pictures_come_back_in_their_order(VideoEncodeEffort effort, int bitDepth)
    {
        var options = new Av1EncoderOptions { Effort = effort, BitDepth = bitDepth };
        List<MediaPacket> packets = Encode(options, 90, 70, 40, out MediaTrack track, bitDepth);
        Assert.Equal(40, packets.Count);
        Assert.True(packets[0].IsKey);
        Assert.Equal(Enumerable.Range(0, 40).Select(i => i * 3600L), packets.Select(packet => packet.Time));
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
        List<MediaPacket> one = Encode(new Av1EncoderOptions { Threads = 1 }, 200, 200, 12, out _),
            many = Encode(new Av1EncoderOptions { Threads = 5 }, 200, 200, 12, out _);
        Assert.Equal(one.Count, many.Count);
        for (int i = 0; i < one.Count; i++)
            Assert.True(one[i].Data.Span.SequenceEqual(many[i].Data.Span));
    }

    [Fact]
    public void The_bit_rate_is_kept()
    {
        const int Count = 200,
            Rate = 100_000;
        var options = new Av1EncoderOptions { Effort = VideoEncodeEffort.Fast, BitRate = Rate };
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
            int own = Encode(new Av1EncoderOptions { Quality = quality }, 96, 64, 5, out _).Sum(packet => packet.Data.Length);
            Assert.True(own > last);
            last = own;
        }
    }

    [Fact]
    public void Decoding_can_begin_where_asked()
    {
        var options = new Av1EncoderOptions { Effort = VideoEncodeEffort.Fast, KeyInterval = TimeSpan.FromSeconds(1) };
        List<MediaPacket> packets = Encode(options, 64, 64, 60, out MediaTrack track);
        Assert.Equal([0, 25, 50], Enumerable.Range(0, 60).Where(i => packets[i].IsKey));
        int number = 25;
        foreach (VideoFrame frame in Decode(track, packets.Skip(25)))
            Assert.InRange(MovingPictures.ErrorOf(frame, number++), 0, 20);
        Assert.Equal(60, number);
    }

    // A file tells what the colours mean, whether or not that was known before the first picture.
    [Theory]
    [InlineData(MediaFormat.Matroska, true)]
    [InlineData(MediaFormat.Matroska, false)]
    [InlineData(MediaFormat.Mp4, true)]
    [InlineData(MediaFormat.Mp4, false)]
    [InlineData(MediaFormat.Ivf, false)]
    public void Files_can_be_read_again(MediaFormat format, bool isTold)
    {
        const int Head = 4;
        var options = new Av1EncoderOptions { Color = isTold ? new CicpColour(9, 16, 9, false) : null };
        List<MediaPacket> packets = Encode(options, 90, 70, 20, out MediaTrack track);
        Assert.Equal(isTold, !track.CodecData.IsEmpty);
        using var stream = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(stream, format))
        {
            writer.AddTrack(track);
            foreach (MediaPacket packet in packets)
                writer.Write(packet);
            writer.Finish();
        }

        using VideoReader reader = VideoReader.Open(ByteSource.FromMemory(stream.ToArray()));
        Assert.True(packets[0].Data.Span.StartsWith(reader.Track.CodecData.Span[Head..]));
        int number = 0;
        while (reader.TryRead(out VideoFrame? frame))
        {
            using (frame)
            {
                Assert.Equal(isTold ? new CicpColour(9, 16, 9, false) : new CicpColour(6, 6, 6, false), frame.Color);
                if (!isTold)
                    Assert.InRange(MovingPictures.ErrorOf(frame, number), 0, 12);
                number++;
            }
        }

        Assert.Equal(20, number);
        Assert.Equal(0, reader.DamagedPackets);
    }

    [Fact]
    public void What_does_not_fit_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VideoPacketEncoder.Create(new Av1EncoderOptions { BitDepth = 12 }, 64, 48)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VideoPacketEncoder.Create(new Av1EncoderOptions { Quality = -1 }, 64, 48)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VideoPacketEncoder.Create(new Av1EncoderOptions { Color = new CicpColour(1, 1, 0, true) }, 64, 48)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoPacketEncoder.Create(new Av1EncoderOptions(), 64, 16385));
    }

    // The level is that of 60 pictures a second, or a higher one for the bits.
    [Theory]
    [InlineData(1920, 1080, null, 9)]
    [InlineData(352, 288, null, 1)]
    [InlineData(352, 288, 5_000_000, 4)]
    [InlineData(1920, 1080, 25_000_000, 12)]
    [InlineData(6, 200, null, 31)]
    public void The_level_allows_the_video(int width, int height, int? bitRate, int level)
    {
        var options = new Av1EncoderOptions { BitRate = bitRate, Color = new CicpColour(1, 1, 1, false) };
        ReadOnlySpan<byte> data = VideoPacketEncoder.Create(options, width, height).Track.CodecData.Span;
        Assert.Equal(level, data[1] & 31);
    }

    // Where a vector is expected can be further from it than any difference that has a name.
    [Fact]
    public void Vectors_too_far_from_what_is_expected_are_never_taken()
    {
        var header = new FrameHeader { AllowHighPrecisionMv = true };
        var costs = new Av1VectorCosts(new Av1ModeCoder(null!, header) { Odds = DefaultCdfs.Create(100) });
        const int Most = Av1VectorCosts.Most;
        Assert.InRange(costs.Of(Most, -Most), 1, 100_000);
        Assert.True(costs.Of(Most + 1, 0) > 1_000_000);
        Assert.True(costs.Of(0, -Most - 1) > 1_000_000);
        Assert.False(Av1VectorCosts.CanSay(-2 * Most, 0));
    }

    // The still encoder's transforms are checked against libaom; these are the same but for rounding.
    [Theory]
    [MemberData(nameof(Sizes))]
    public void Transforms_agree_with_those_of_stills(string name)
    {
        const int Stride = 64;
        TxSize size = Enum.Parse<TxSize>(name);
        int length = TxSizes.CodedArea(size),
            width = Math.Min(TxSizes.Width(size), 32);
        var random = new Random(4);
        short[] differences = [.. Enumerable.Range(0, Stride * Stride).Select(_ => (short)random.Next(-255, 256))];
        var transforms = new Av1ForwardTransforms();
        int[] own = new int[length],
            others = new int[length];
        ReadOnlySpan<byte> kinds = CoefficientReader.InterTypes(size, out _);
        foreach (byte kind in kinds.IsEmpty ? [(byte)TxType.DctDct] : kinds)
        {
            transforms.Transform(differences, Stride, own, size, (TxType)kind);
            ForwardTransform.Apply(differences, Stride, others, size, (TxType)kind, 8);
            for (int i = 0; i < length; i++)
                Assert.True(Math.Abs(own[i] - others[i]) <= 12, $"{(TxType)kind} {i % width},{i / width}: {own[i]} {others[i]}");
        }
    }

    public static TheoryData<string> Sizes => [.. Enum.GetNames<TxSize>()];
}
