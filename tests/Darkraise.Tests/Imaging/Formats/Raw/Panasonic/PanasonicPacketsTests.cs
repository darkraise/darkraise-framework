using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Panasonic;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Panasonic;

public class PanasonicPacketsTests
{
    private const int BlockBytes = 0x4000;

    // Read from the last byte to the first: 40 1 | 00 | 2 | 85 | 7B | 00 | ...
    //   0: 0x40, 0x1 -> 0x401 = 1025          1: 0x00: nothing yet -> 0
    //   2: shift 01 -> 1; 0x85: 1025 - 256 + 266 = 1035
    //   3: 0x02, 0x3 -> 0x023 = 35            4: 0x00: the same -> 1035
    //   5: shift 11 -> 4; 0x01: 35 - 2048 < 0 -> its low four bits, 3; + 16 -> 19
    //   6: 0x80: 1035 - 2048 -> low four bits 0xB; + 2048 -> 2059
    //   7: 0x00 -> 19                          8: shift 00 -> 0; 0x7F: 2059 - 128 + 127 = 2058
    //   9: 0x81: 19 - 128 < 0 -> 0; + 129 = 129
    //   10: 0x00 -> 2058                       11: shift 10 -> 2; 0x00 -> 129
    //   12: 0x82: 2058 - 512 + 520 = 2066      13: 0x7E: 129 - 512 < 0 -> 1; + 504 = 505
    private const string Bits =
        "0100 0000 0001 | 0000 0000 | 01 1000 0101 | 0000 0010 0011 | 0000 0000 | 11 0000 0001 | 1000 0000 | 0000 0000 "
        + "| 00 0111 1111 | 1000 0001 | 0000 0000 | 10 0000 0000 | 1000 0010 | 0111 1110";

    private static readonly ushort[] s_samples = [1025, 0, 1035, 35, 1035, 19, 2059, 19, 2058, 129, 2058, 129, 2066, 505];

    [Theory]
    [InlineData(0)]
    [InlineData(0x2008)]
    public void A_packet_holds_fourteen_samples_from_its_last_bit_on(int turn)
    {
        byte[] block = new byte[BlockBytes];
        byte[] packet = Packet(Bits);

        // The second packet of the block, whose bytes are turned.
        for (int i = 0; i < packet.Length; i++)
            block[(16 + i - turn) & (BlockBytes - 1)] = packet[i];
        using IByteSource source = Source([0xAA, .. block]);
        using RawFrame frame = Frame(28, 1);

        PanasonicPackets.Decode(source, 1, turn, frame, Context());

        Assert.Equal([.. new ushort[14], .. s_samples], frame.Row(0).ToArray());
    }

    // The last two samples end a packet of nothing but small ones with four bits more each.
    [Fact]
    public void A_packet_without_a_large_sample_has_low_bits_at_its_end()
    {
        string bits =
            string.Concat(Enumerable.Range(0, 12).Select(i => i % 3 == 2 ? "0000000000" : "00000000"))
            + "000000000101"
            + "000000000110";
        byte[] block = new byte[BlockBytes];
        Packet(bits).CopyTo(block, 0);
        using IByteSource source = Source(block);
        using RawFrame frame = Frame(14, 1);

        PanasonicPackets.Decode(source, 0, 0, frame, Context());

        Assert.Equal([.. new ushort[12], 5, 6], frame.Row(0).ToArray());
    }

    [Fact]
    public void A_width_that_is_not_whole_packets_is_refused() =>
        Assert.Throws<MalformedFileException>(() => PanasonicPackets.StoredBytes(3770, 2799));

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Rows_that_share_blocks_are_the_same_on_any_number_of_threads(int workers)
    {
        // 70 rows of 30 packets: two blocks and a part of the third.
        using IByteSource source = Source(Noise(3 * BlockBytes, 5));
        using RawFrame one = Frame(420, 70);
        using RawFrame many = Frame(420, 70);

        PanasonicPackets.Decode(source, 0, 0x2008, one, Context());
        PanasonicPackets.Decode(source, 0, 0x2008, many, Context(workers));

        for (int y = 0; y < one.Height; y++)
            Assert.Equal(one.Row(y).ToArray(), many.Row(y).ToArray());
    }

    // A picture of 1,025 packets needs one packet of its second block, which a turned block holds in two parts.
    [Theory]
    [InlineData(0, 16)]
    [InlineData(0x2008, 0x4000 - 0x2008 + 16)]
    public void A_block_may_end_after_its_last_packet_and_no_earlier(int turn, int bytes)
    {
        using RawFrame frame = Frame(14, 1025);
        using IByteSource enough = Source(new byte[BlockBytes + bytes]);
        using IByteSource shorter = Source(new byte[BlockBytes + bytes - 1]);

        PanasonicPackets.Decode(enough, 0, turn, frame, Context());

        Assert.Throws<MalformedFileException>(() => PanasonicPackets.Decode(shorter, 0, turn, frame, Context()));
    }

    // The first bit is the highest of the last byte.
    private static byte[] Packet(string bits)
    {
        string plain = string.Concat(bits.Where(char.IsAsciiDigit));
        Assert.Equal(128, plain.Length);
        return [.. Enumerable.Range(0, 16).Select(i => Convert.ToByte(plain.Substring((15 - i) * 8, 8), 2))];
    }
}
