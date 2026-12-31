using Darkraise.Imaging;
using Darkraise.Media;
using Darkraise.Video;
using Darkraise.Video.H264;

namespace Darkraise.Tests.Video;

/// <summary>Streams that no encoder makes: gray key pictures of 16 x 16 pixels and more, written bit by bit.</summary>
public sealed class H264DamageTests
{
    [Fact]
    public void A_picture_is_gray()
    {
        using VideoPacketDecoder decoder = Decoder();
        Assert.True(decoder.TryDecode(Packet(Sequence(), Set(), KeyPicture(0))));
        decoder.Finish();

        Assert.True(decoder.TryTake(out VideoFrame? frame));
        using (frame)
        {
            Assert.Equal((16, 16), (frame.Width, frame.Height));
            byte[] samples = new byte[256];
            frame.CopyPlane(0, samples, 16);
            Assert.All(samples, sample => Assert.Equal(128, sample));
        }
    }

    [Fact]
    public void Decoding_goes_on_behind_a_picture_that_is_over_the_limit()
    {
        using VideoPacketDecoder decoder = Decoder(maxPixels: 1024);
        Assert.True(decoder.TryDecode(Packet(Sequence(), Set(), Sequence(id: 1, size: 4), Set(id: 1), KeyPicture(0))));
        Assert.Throws<ImageLimitExceededException>(() => decoder.TryDecode(Packet(KeyPicture(1, set: 1, count: 16))));
        Assert.True(decoder.TryDecode(Packet(KeyPicture(2))));
        decoder.Finish();
        Assert.Equal(2, Take(decoder));
    }

    [Theory]
    [InlineData(1u << 30)]
    [InlineData(2147483646u)]
    [InlineData(1u)]
    public void A_slice_that_begins_behind_its_picture_is_damaged(uint first)
    {
        using VideoPacketDecoder decoder = Decoder();
        Assert.False(decoder.TryDecode(Packet(Sequence(isAdaptive: true), Set(), KeyPicture(0, first: first, isAdaptive: true))));
    }

    [Fact]
    public void A_remark_without_end_is_passed_over()
    {
        // The length has so many parts that 32 bits do not hold it.
        byte[] remark = new byte[10_485_763];
        remark.AsSpan().Fill(0xFF);
        (remark[0], remark[1], remark[^2], remark[^1]) = (6, 0, 0xFE, 0x80);

        using VideoPacketDecoder decoder = Decoder();
        Assert.True(decoder.TryDecode(Packet(remark, Sequence(), Set(), KeyPicture(0))));
    }

    [Fact]
    public void A_packet_has_only_so_many_large_pictures()
    {
        using VideoPacketDecoder decoder = Decoder(maxPixels: 256);
        byte[][] pictures = [.. Enumerable.Range(0, 5).Select(number => KeyPicture((uint)number))];
        Assert.True(decoder.TryDecode(Packet([Sequence(), Set(), .. pictures[..4]])));
        Assert.False(decoder.TryDecode(Packet(pictures)));
    }

    [Fact]
    public void Sets_that_change_in_turn_do_not_take_long()
    {
        // Each set lists the group of every macroblock, and depends on the sequence that changes.
        const int Changes = 20_000;
        List<byte[]> units = [Sequence()];
        units.AddRange(Enumerable.Range(0, 64).Select(id => Set((uint)id, listed: 1 << 20)));
        for (int i = 0; i < Changes; i++)
            units.Add(Sequence(size: 1 + (uint)i % 2));

        using VideoPacketDecoder decoder = Decoder();
        long start = Environment.TickCount64;
        Assert.True(decoder.TryDecode(Packet([.. units])));
        Assert.InRange(Environment.TickCount64 - start, 0, 20_000);
    }

    private static VideoPacketDecoder Decoder(long maxPixels = 1 << 20)
    {
        var track = new MediaTrack
        {
            Kind = MediaKind.Video,
            Codec = MediaCodecs.H264,
            TimeBase = new MediaTimeBase(1, 25),
        };
        VideoDecodeOptions options = new() { Limits = new VideoLimits { MaxPixels = maxPixels } };
        return VideoPacketDecoder.TryCreate(track, options.WithH264())!;
    }

    private static int Take(VideoPacketDecoder decoder)
    {
        int count = 0;
        for (; decoder.TryTake(out VideoFrame? frame); count++)
            frame.Dispose();
        return count;
    }

    private static MediaPacket Packet(params byte[][] units) =>
        new(0, 0, 0, 1, true, units.SelectMany(unit => (byte[])[0, 0, 0, 1, .. unit]).ToArray());

    private static byte[] Sequence(uint id = 0, uint size = 1, bool isAdaptive = false)
    {
        var bits = new UnitWriter(0x67);
        bits.Write(isAdaptive ? 77u : 66, 8);
        bits.Write(30, 16);
        bits.WriteCode(id);
        // The numbers of frames have four bits, and pictures are shown in the order of decoding.
        bits.WriteCode(0);
        bits.WriteCode(2);
        bits.WriteCode(1);
        bits.Write(0, 1);
        bits.WriteCode(size - 1);
        bits.WriteCode(size - 1);
        bits.Write(isAdaptive ? 0u : 1, 1);
        if (isAdaptive)
            bits.Write(1, 1);
        bits.Write(0b100, 3);
        return bits.Finish();
    }

    private static byte[] Set(uint id = 0, int listed = 0)
    {
        var bits = new UnitWriter(0x68);
        bits.WriteCode(id);
        bits.WriteCode(listed > 0 ? 0 : id);
        bits.Write(0, 2);
        bits.WriteCode(listed > 0 ? 1u : 0);
        if (listed > 0)
        {
            bits.WriteCode(6);
            bits.WriteCode((uint)listed - 1);
            for (int i = 0; i < listed; i++)
                bits.Write(1, 1);
        }

        bits.WriteCode(0);
        bits.WriteCode(0);
        bits.Write(0, 3);
        for (int i = 0; i < 3; i++)
            bits.WriteCode(0);
        bits.Write(0, 3);
        return bits.Finish();
    }

    private static byte[] KeyPicture(uint number, uint set = 0, int count = 1, uint first = 0, bool isAdaptive = false)
    {
        const uint IntraSlices = 7,
            Average16 = 3;
        var bits = new UnitWriter(0x65);
        bits.WriteCode(first);
        bits.WriteCode(IntraSlices);
        bits.WriteCode(set);
        bits.Write(0, 4);
        if (isAdaptive)
            bits.Write(0, 1);
        bits.WriteCode(number);
        bits.Write(0, 2);
        bits.WriteCode(0);
        for (int i = 0; i < count; i++)
        {
            bits.WriteCode(Average16);
            // The average for the colours too, the same quantizer and no coefficients.
            bits.Write(0b111, 3);
        }

        return bits.Finish();
    }

    private sealed class UnitWriter(byte header)
    {
        private readonly List<byte> _bytes = [];
        private int _current;
        private int _count;

        internal void Write(uint value, int count)
        {
            while (count-- > 0)
            {
                _current = (_current << 1) | (int)((value >> count) & 1);
                if (++_count < 8)
                    continue;
                _bytes.Add((byte)_current);
                (_current, _count) = (0, 0);
            }
        }

        internal void WriteCode(uint value)
        {
            int zeros = 31 - int.CreateChecked(uint.LeadingZeroCount(value + 1));
            Write(0, zeros);
            Write(value + 1, zeros + 1);
        }

        // Ends the unit, and keeps start codes out of it.
        internal byte[] Finish()
        {
            Write(1, 1);
            while (_count > 0)
                Write(0, 1);
            List<byte> unit = [header];
            int zeros = 0;
            foreach (byte value in _bytes)
            {
                if (zeros == 2 && value <= 3)
                {
                    unit.Add(3);
                    zeros = 0;
                }

                unit.Add(value);
                zeros = value == 0 ? zeros + 1 : 0;
            }

            return [.. unit];
        }
    }
}
