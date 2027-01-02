using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Media;
using Darkraise.Media.Codecs;
using Darkraise.Video;

namespace Darkraise.Tests.Video;

/// <summary>Streams of HEVC that lack a picture, end in the middle or have more in them than an encoder writes.</summary>
public sealed class HevcDamageTests
{
    private const int GroupLength = 6;

    // A picture from which on decoding can begin, though pictures shown before it may need older ones.
    private const int CleanPicture = 21;

    // The unit that ends a sequence.
    private static readonly byte[] End = [36 << 1, 1];

    // The message that all is right from the next picture on.
    private static readonly byte[] RecoveryPoint = [39 << 1, 1, 6, 1, 0xD0, 0x80];

    [Fact]
    public void Behind_a_picture_that_is_missing_it_goes_on_with_the_next_key()
    {
        (MediaTrack track, List<MediaPacket> packets) = VideoSample.Hevc.Read();
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;
        packets.RemoveAt(1);

        bool[] isDecoded = [.. packets.Select(packet => decoder.TryDecode(packet))];
        decoder.Finish();

        Assert.Equal(Enumerable.Range(0, packets.Count).Select(i => i is 0 or >= GroupLength - 1), isDecoded);
        Assert.Equal([VideoSample.Hevc.Sums[0], .. VideoSample.Hevc.Sums[GroupLength..]], Take(decoder));
    }

    [Fact]
    public void Pictures_that_need_those_before_the_end_of_a_sequence_are_left_out()
    {
        (MediaTrack track, List<MediaPacket> packets) = VideoSample.HevcDeep.Read();
        int key = packets.FindIndex(1, packet => packet.IsKey);
        packets[key] = packets[key] with { Data = Join(4, [End, .. UnitsOf(packets[key])]) };
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;

        Assert.All(packets, packet => Assert.True(decoder.TryDecode(packet)));
        decoder.Finish();

        List<string> sums = Take(decoder);
        int first = (int)(packets[key].Time / (packets[key].Time / GroupLength));
        Assert.Equal(VideoSample.HevcDeep.Sums[first..], sums[^(packets.Count - first)..]);
        Assert.InRange(sums.Count, packets.Count - first + 1, packets.Count - 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sets_of_another_stream_are_not_used_after_a_reset(bool isDamaged)
    {
        (MediaTrack track, List<MediaPacket> packets) = VideoSample.Hevc.Read();
        List<byte[]> others = HevcConfig.SetsOf(VideoSample.HevcDeep.Read().Track.CodecData.Span);
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;
        Assert.True(decoder.TryDecode(packets[0] with { Data = Join(4, others) }));

        if (isDamaged)
            Assert.False(decoder.TryDecode(packets[0] with { Data = new byte[] { 0, 0, 1 } }));
        else
            decoder.Reset();
        Assert.All(packets, packet => Assert.True(decoder.TryDecode(packet)));
        decoder.Finish();

        Assert.Equal(VideoSample.Hevc.Sums, Take(decoder));
    }

    [Fact]
    public void Another_stream_may_follow_without_an_end_before_it()
    {
        (MediaTrack track, List<MediaPacket> packets) = VideoSample.Hevc.Read();
        (MediaTrack otherTrack, List<MediaPacket> others) = VideoSample.HevcDeep.Read();
        // From its second key on, whose picture is not one that a stream has to begin with.
        int key = others.FindIndex(1, packet => packet.IsKey);
        others.RemoveRange(0, key);
        Assert.Equal(CleanPicture, HevcConfig.KindOf(UnitsOf(others[0])[^1][0]));
        others[0] = others[0] with { Data = Join(4, [.. HevcConfig.SetsOf(otherTrack.CodecData.Span), .. UnitsOf(others[0])]) };
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;

        Assert.All([.. packets, .. others], packet => Assert.True(decoder.TryDecode(packet)));
        decoder.Finish();

        List<string> sums = Take(decoder);
        Assert.Equal(VideoSample.Hevc.Sums, sums[..packets.Count]);
        Assert.Equal(VideoSample.HevcDeep.Sums[GroupLength..], sums[packets.Count..]);
    }

    [Fact]
    public void A_packet_has_only_so_many_large_pictures()
    {
        (MediaTrack track, List<MediaPacket> packets) = VideoSample.Hevc.Read();
        VideoDecodeOptions options = VideoSample.Options with { Limits = new VideoLimits { MaxPixels = 56 * 40 } };
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, options)!;
        List<byte[]> picture = UnitsOf(packets[0]);

        Assert.True(decoder.TryDecode(packets[0] with { Data = Join(4, Repeat(4)) }));
        Assert.False(decoder.TryDecode(packets[0] with { Data = Join(4, Repeat(5)) }));

        IEnumerable<byte[]> Repeat(int count) => Enumerable.Repeat(picture, count).SelectMany(units => units);
    }

    [Fact]
    public void What_later_versions_add_to_a_set_is_ignored_in_the_first_profiles()
    {
        VideoSample sample = VideoSample.Hevc;
        (MediaTrack track, List<MediaPacket> packets) = sample.Read();
        List<byte[]> sets = HevcConfig.SetsOf(track.CodecData.Span);
        int at = sets.FindIndex(set => HevcConfig.KindOf(set[0]) == HevcConfig.PictureSet);
        sets[at] = Extend(sets[at]);
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track with { CodecData = default }, VideoSample.Options)!;

        for (int i = 0; i < packets.Count; i++)
        {
            byte[] data = Join(0, [.. i == 0 ? sets : [], .. UnitsOf(packets[i])]);
            Assert.True(decoder.TryDecode(packets[i] with { Data = data }));
        }

        decoder.Finish();
        Assert.Equal(sample.Sums, Take(decoder));

        // Its last two bits say that nothing is added, and end it. What is added has all four known kinds, and other bits.
        static byte[] Extend(byte[] set)
        {
            string bits = string.Concat(set.Select(value => Convert.ToString(value, 2).PadLeft(8, '0'))).TrimEnd('0');
            Assert.EndsWith("01", bits);
            bits = bits[..^2] + "1" + "1111" + "0001" + "1011011" + "1";
            bits = bits.PadRight((bits.Length + 7) / 8 * 8, '0');
            return [.. bits.Chunk(8).Select(part => Convert.ToByte(new string(part), 2))];
        }
    }

    // Gray pictures stand for those from before the place where decoding begins.
    [Fact]
    public void Decoding_can_begin_at_a_picture_that_is_no_key()
    {
        VideoSample sample = VideoSample.Hevc;
        (MediaTrack track, List<MediaPacket> packets) = sample.Read();
        packets.RemoveAt(0);
        packets[0] = packets[0] with { Data = Join(4, [RecoveryPoint, .. UnitsOf(packets[0])]) };
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;

        Assert.All(packets, packet => Assert.True(decoder.TryDecode(packet)));
        decoder.Finish();

        Assert.Equal(sample.Sums[GroupLength..], Take(decoder)[^(sample.Sums.Length - GroupLength)..]);
    }

    // A player holds 12 pictures of such a size, and the packet of some hundred bytes names 15.
    [Fact]
    public void No_more_pictures_are_made_up_than_a_player_holds()
    {
        const int Width = 3072,
            Height = 2944,
            References = 15;
        byte[] data = Join(
            0,
            [Unit(32, WriteVideoSet), Unit(33, WriteSequenceSet), Unit(34, WritePictureSet), RecoveryPoint, Unit(1, WriteSlice)]
        );
        var track = new MediaTrack
        {
            Kind = MediaKind.Video,
            Codec = MediaCodecs.Hevc,
            TimeBase = MediaTimeBase.PerSecond(25),
        };
        using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track, VideoSample.Options)!;
        long before = GC.GetTotalAllocatedBytes(true);

        Assert.False(decoder.TryDecode(new MediaPacket(0, 0, 0, 1, true, data)));

        Assert.InRange(GC.GetTotalAllocatedBytes(true) - before, 0, 2L * Width * Height * 3 / 2);

        static byte[] Unit(int kind, Action<HevcBitWriter> write)
        {
            var bits = new HevcBitWriter();
            write(bits);
            bits.WriteTrailingBits();
            return bits.ToNalUnit(kind);
        }

        static void WriteZeros(HevcBitWriter bits, int count)
        {
            for (int i = 0; i < count; i++)
                bits.WriteUnsignedExpGolomb(0);
        }

        // Main profile of level 6.2.
        static void WriteLevel(HevcBitWriter bits)
        {
            bits.WriteBits(1, 8);
            bits.WriteBits(0x6000_0000, 32);
            bits.WriteBits(0b1001, 4);
            bits.WriteBits(0, 32);
            bits.WriteBits(0, 12);
            bits.WriteBits(186, 8);
        }

        static void WriteVideoSet(HevcBitWriter bits)
        {
            bits.WriteBits(0b11, 6);
            bits.WriteBits(0, 9);
            bits.WriteBits(0x1FFFF, 17);
            WriteLevel(bits);
            bits.WriteBits(1, 1);
            bits.WriteUnsignedExpGolomb(References);
            WriteZeros(bits, 2);
            bits.WriteBits(0, 6);
            bits.WriteUnsignedExpGolomb(0);
            bits.WriteBits(0, 2);
        }

        static void WriteSequenceSet(HevcBitWriter bits)
        {
            bits.WriteBits(1, 8);
            WriteLevel(bits);
            foreach (int value in (int[])[0, 1, Width, Height])
                bits.WriteUnsignedExpGolomb((uint)value);
            bits.WriteBits(0, 1);
            foreach (int value in (int[])[0, 0, 4])
                bits.WriteUnsignedExpGolomb((uint)value);
            bits.WriteBits(1, 1);
            foreach (int value in (int[])[References, 0, 0, 0, 3, 0, 3, 0, 0])
                bits.WriteUnsignedExpGolomb((uint)value);
            bits.WriteBits(0, 4);
            bits.WriteUnsignedExpGolomb(0);
            bits.WriteBits(0, 5);
        }

        static void WritePictureSet(HevcBitWriter bits)
        {
            WriteZeros(bits, 2);
            bits.WriteBits(0, 7);
            WriteZeros(bits, 3);
            bits.WriteBits(0, 3);
            WriteZeros(bits, 2);
            bits.WriteBits(0, 10);
            bits.WriteUnsignedExpGolomb(0);
            bits.WriteBits(0, 2);
        }

        // A picture that is made from all that may be held.
        static void WriteSlice(HevcBitWriter bits)
        {
            bits.WriteBits(1, 1);
            bits.WriteUnsignedExpGolomb(0);
            bits.WriteUnsignedExpGolomb(1);
            bits.WriteBits(100, 8);
            bits.WriteBits(0, 1);
            bits.WriteUnsignedExpGolomb(References);
            bits.WriteUnsignedExpGolomb(0);
            for (int i = 0; i < References; i++)
            {
                bits.WriteUnsignedExpGolomb(0);
                bits.WriteBits(1, 1);
            }

            bits.WriteBits(0, 1);
            WriteZeros(bits, 2);
            bits.WriteTrailingBits();
            bits.WriteBits(0x5555, 16);
        }
    }

    private static List<byte[]> UnitsOf(MediaPacket packet)
    {
        byte[] data = packet.Data.ToArray();
        return [.. NalUnits.Split(data, 4)!.Select(unit => data[unit])];
    }

    // Units behind lengths, or behind start codes when these have no bytes.
    private static byte[] Join(int lengthSize, IEnumerable<byte[]> units) =>
        [
            .. units.SelectMany(unit =>
                (byte[])[.. lengthSize == 0 ? (byte[])[0, 0, 0, 1] : [0, 0, (byte)(unit.Length >> 8), (byte)unit.Length], .. unit]
            ),
        ];

    private static List<string> Take(VideoPacketDecoder decoder)
    {
        var sums = new List<string>();
        while (decoder.TryTake(out VideoFrame? frame))
        {
            using (frame)
                sums.Add(VideoSample.SumOf(frame));
        }

        return sums;
    }
}
