using Darkraise.Imaging;
using Darkraise.IO.Bits;
using Xunit;

namespace Darkraise.Tests.IO.Bits;

public sealed class BitReaderTests
{
    private enum OpKind
    {
        Read,
        Peek,
        Align,
    }

    private readonly record struct Op(OpKind Kind, int Width);

    // What one operation left behind: the value read (or peeked then read) and the reader's position afterwards.
    private readonly record struct Observation(
        uint Value,
        bool PeekMatched,
        int BytePosition,
        long BitsRemaining,
        long OverrunBits
    );

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reads_match_a_bit_by_bit_reference(bool msbFirst)
    {
        BitOrder order = msbFirst ? BitOrder.Msb : BitOrder.Lsb;
        var random = new Random(1);
        for (int stream = 0; stream < 200; stream++)
        {
            var data = new byte[random.Next(0, 65)];
            random.NextBytes(data);
            var ops = new Op[random.Next(1, 60)];
            for (int i = 0; i < ops.Length; i++)
            {
                int pick = random.Next(10);
                ops[i] = new Op(
                    pick < 6 ? OpKind.Read
                        : pick < 9 ? OpKind.Peek
                        : OpKind.Align,
                    random.Next(0, 33)
                );
            }

            Observation[] expected = Reference(data, ops, order);
            Observation[] actual = order == BitOrder.Msb ? RunMsb(data, ops) : RunLsb(data, ops);

            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void Past_the_end_supplies_counted_zero_bits()
    {
        byte[] data = [0xA5];

        var msb = new MsbBitReader(data);
        Assert.Equal(0xA5u, msb.Read(8));
        Assert.Equal(0u, msb.Read(32));
        Assert.Equal(32, msb.OverrunBits);

        var lsb = new LsbBitReader(data);
        Assert.Equal(0xA5u, lsb.Read(8));
        Assert.Equal(0u, lsb.Read(32));
        Assert.Equal(32, lsb.OverrunBits);
    }

    [Fact]
    public void Jpeg_stuffing_and_markers()
    {
        byte[] scan = [0xFF, 0x00, 0x12, 0xFF, 0xFF, 0xFF, 0xD0, 0x34];
        var reader = new MsbBitReader(scan, ByteStuffing.Jpeg);

        Assert.Equal(0xFFu, reader.Read(8));
        Assert.Equal(0x12u, reader.Read(8));
        Assert.Equal(0u, reader.Read(16));
        Assert.Equal(0xD0, reader.Marker);
        Assert.Equal(5, reader.MarkerPosition);
        Assert.Equal(16, reader.OverrunBits);

        byte[] trailing = [0x12, 0xFF];
        var lone = new MsbBitReader(trailing, ByteStuffing.Jpeg);

        Assert.Equal(0x12u, lone.Read(8));
        Assert.Equal(0u, lone.Read(8));
        Assert.Equal(-1, lone.Marker);
        Assert.Equal(-1, lone.MarkerPosition);
        Assert.Equal(8, lone.OverrunBits);
    }

    [Fact]
    public void Exp_golomb_round_values()
    {
        uint[] unsigned = [0, 1, 2, 254, 255, 65535, 1u << 31, uint.MaxValue - 1];
        int[] signed = [0, 1, -1, int.MaxValue, -int.MaxValue];
        var bits = new List<bool>();
        foreach (uint value in unsigned)
            WriteUe(bits, value);
        foreach (int value in signed)
            WriteSe(bits, value);
        byte[] stream = Pack(bits);

        var reader = new MsbBitReader(stream);
        foreach (uint value in unsigned)
            Assert.Equal(value, reader.ReadUe());
        foreach (int value in signed)
            Assert.Equal(value, reader.ReadSe());
        Assert.Equal(0, reader.OverrunBits);

        byte[] longPrefix = [0x00, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
        Assert.Throws<MalformedFileException>(() => new MsbBitReader(longPrefix).ReadUe());
    }

    private static Observation[] RunMsb(byte[] data, Op[] ops)
    {
        var reader = new MsbBitReader(data);
        var observed = new Observation[ops.Length];
        for (int i = 0; i < ops.Length; i++)
        {
            uint value = 0;
            bool peekMatched = true;
            switch (ops[i].Kind)
            {
                case OpKind.Read:
                    value = reader.Read(ops[i].Width);
                    break;
                case OpKind.Peek:
                    long before = reader.BitsRemaining;
                    uint peeked = reader.Peek(ops[i].Width);
                    peekMatched = reader.BitsRemaining == before;
                    value = reader.Read(ops[i].Width);
                    peekMatched &= peeked == value;
                    break;
                default:
                    reader.AlignToByte();
                    break;
            }
            observed[i] = new Observation(value, peekMatched, reader.BytePosition, reader.BitsRemaining, reader.OverrunBits);
        }
        return observed;
    }

    private static Observation[] RunLsb(byte[] data, Op[] ops)
    {
        var reader = new LsbBitReader(data);
        var observed = new Observation[ops.Length];
        for (int i = 0; i < ops.Length; i++)
        {
            uint value = 0;
            bool peekMatched = true;
            switch (ops[i].Kind)
            {
                case OpKind.Read:
                    value = reader.Read(ops[i].Width);
                    break;
                case OpKind.Peek:
                    long before = reader.BitsRemaining;
                    uint peeked = reader.Peek(ops[i].Width);
                    peekMatched = reader.BitsRemaining == before;
                    value = reader.Read(ops[i].Width);
                    peekMatched &= peeked == value;
                    break;
                default:
                    reader.AlignToByte();
                    break;
            }
            observed[i] = new Observation(value, peekMatched, reader.BytePosition, reader.BitsRemaining, reader.OverrunBits);
        }
        return observed;
    }

    private static Observation[] Reference(byte[] data, Op[] ops, BitOrder order)
    {
        long total = data.Length * 8L;
        long position = 0;
        long overrun = 0;
        var observed = new Observation[ops.Length];
        for (int i = 0; i < ops.Length; i++)
        {
            uint value = 0;
            if (ops[i].Kind == OpKind.Align)
            {
                position = (position + 7) / 8 * 8;
            }
            else
            {
                for (int b = 0; b < ops[i].Width; b++, position++)
                {
                    uint bit = 0;
                    if (position < total)
                    {
                        int shift = order == BitOrder.Msb ? 7 - (int)(position & 7) : (int)(position & 7);
                        bit = (uint)(data[position >> 3] >> shift) & 1;
                    }
                    else
                    {
                        overrun++;
                    }
                    value = order == BitOrder.Msb ? (value << 1) | bit : value | (bit << b);
                }
            }
            int bytePosition = (int)Math.Min((position + 7) / 8, data.Length);
            observed[i] = new Observation(value, true, bytePosition, Math.Max(total - position, 0), overrun);
        }
        return observed;
    }

    private static void WriteUe(List<bool> bits, uint value)
    {
        ulong coded = (ulong)value + 1;
        int length = 64 - System.Numerics.BitOperations.LeadingZeroCount(coded);
        for (int i = 0; i < length - 1; i++)
            bits.Add(false);
        for (int i = length - 1; i >= 0; i--)
            bits.Add(((coded >> i) & 1) == 1);
    }

    private static void WriteSe(List<bool> bits, int value) =>
        WriteUe(bits, value > 0 ? (uint)(2L * value - 1) : (uint)(-2L * value));

    private static byte[] Pack(List<bool> bits)
    {
        var bytes = new byte[(bits.Count + 7) / 8];
        for (int i = 0; i < bits.Count; i++)
            if (bits[i])
                bytes[i >> 3] |= (byte)(0x80 >> (i & 7));
        return bytes;
    }
}
