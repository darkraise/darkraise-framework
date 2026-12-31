using System.Text;
using Darkraise.Imaging.Codecs.Jpeg2000;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class TagTreeTests
{
    [Fact]
    public void A_zero_bit_follows_every_FF_byte()
    {
        Span<byte> bytes = stackalloc byte[8];
        var writer = new PacketBitWriter(bytes);
        writer.WriteBits(0xFFF, 12);
        writer.Align();

        Assert.Equal(new byte[] { 0xFF, 0x78 }, bytes[..writer.Position].ToArray());

        var reader = new PacketBitReader(bytes[..writer.Position]);
        Assert.Equal(0xFFFu, reader.ReadBits(12));
        reader.Align();
        Assert.Equal(2, reader.Position);
        Assert.False(reader.Exhausted);
    }

    [Fact]
    public void A_header_that_ends_on_FF_takes_the_byte_after_it()
    {
        Span<byte> bytes = stackalloc byte[8];
        var writer = new PacketBitWriter(bytes);
        writer.WriteBits(0x1FF, 9);
        writer.WriteBits(0, 7);
        writer.WriteBits(0x55, 7);
        writer.Align();
        Assert.Equal(new byte[] { 0xFF, 0x40, 0x55 }, bytes[..writer.Position].ToArray());

        writer = new PacketBitWriter(bytes);
        writer.WriteBits(0xFF, 8);
        writer.Align();
        Assert.Equal(new byte[] { 0xFF, 0x00 }, bytes[..writer.Position].ToArray());

        var reader = new PacketBitReader([0xFF, 0x00, 0xA0]);
        Assert.Equal(0xFFu, reader.ReadBits(8));
        reader.Align();
        Assert.Equal(2, reader.Position);
        Assert.Equal(5u, reader.ReadBits(3));
    }

    [Fact]
    public void All_32_bits_of_a_value_come_back()
    {
        Span<byte> bytes = stackalloc byte[8];
        var writer = new PacketBitWriter(bytes);
        writer.WriteBits(0x89AB_CDEF, 32);
        writer.WriteBits(0, 0);
        writer.Align();
        Assert.Equal(0x89AB_CDEFu, new PacketBitReader(bytes[..writer.Position]).ReadBits(32));
    }

    [Fact]
    public void Reads_past_the_end_give_zeros_and_say_so()
    {
        var reader = new PacketBitReader([0x81]);
        Assert.Equal(0x81u, reader.ReadBits(8));
        Assert.False(reader.Exhausted);
        Assert.Equal(0u, reader.ReadBits(32));
        Assert.True(reader.Exhausted);
        Assert.Equal(1, reader.Position);

        var cut = new PacketBitReader([0xFF]);
        cut.ReadBits(8);
        cut.Align();
        Assert.True(cut.Exhausted);
    }

    [Fact]
    public void Writes_past_the_buffer_are_dropped_and_say_so()
    {
        Span<byte> bytes = stackalloc byte[3];
        var writer = new PacketBitWriter(bytes[..1]);
        writer.WriteBits(0x1234, 16);
        writer.Align();
        Assert.True(writer.Overflowed);
        Assert.Equal(1, writer.Position);
        Assert.Equal(new byte[] { 0x12, 0, 0 }, bytes.ToArray());
    }

    // ITU-T T.800 B.10.2, figure B.12: its text gives the first three codes, the others follow by the same rule.
    private static readonly int[] StandardLeaves = [1, 3, 2, 3, 2, 3, 2, 2, 1, 4, 3, 2, 2, 2, 2, 2, 1, 2];

    private static readonly string[] StandardCodes =
    [
        "01111",
        "001",
        "101",
        "001",
        "1011",
        "01",
        "01",
        "01",
        "1",
        "0001",
        "01",
        "1",
        "011",
        "1",
        "011",
        "1",
        "11",
        "01",
    ];

    [Fact]
    public void The_standards_example_codes_to_its_bits()
    {
        var tree = new TagTree(6, 3);
        Span<byte> bytes = stackalloc byte[32];
        string expected = string.Concat(StandardCodes);
        // A tree that was reset holds nothing of the precinct before.
        for (int precinct = 0; precinct < 2; precinct++)
        {
            for (int i = 0; i < StandardLeaves.Length; i++)
                tree.SetValue(i, StandardLeaves[i]);
            var writer = new PacketBitWriter(bytes);
            for (int i = 0; i < StandardLeaves.Length; i++)
                tree.Encode(ref writer, i, StandardLeaves[i] + 1);
            writer.Align();

            var reader = new PacketBitReader(bytes[..writer.Position]);
            var bits = new StringBuilder();
            for (int i = 0; i < expected.Length; i++)
                bits.Append(reader.ReadBit());
            Assert.Equal(expected, bits.ToString());
            tree.Reset();
        }
    }

    [Fact]
    public void The_standards_example_is_read_to_its_values()
    {
        Span<byte> bytes = stackalloc byte[32];
        var writer = new PacketBitWriter(bytes);
        foreach (char bit in string.Concat(StandardCodes))
            writer.WriteBit(bit - '0');
        writer.Align();

        var trees = new PrecinctTrees(6, 3);
        var reader = new PacketBitReader(bytes[..writer.Position]);
        for (int i = 0; i < StandardLeaves.Length; i++)
            Assert.Equal(StandardLeaves[i], trees.ReadZeroPlanes(ref reader, i % 6, i / 6));
        reader.Align();
        Assert.Equal(writer.Position, reader.Position);
    }

    // As a packet's header holds them: a block's first layer until it is there, and then its zero bit-planes.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 7)]
    [InlineData(9, 1)]
    [InlineData(5, 4)]
    [InlineData(33, 18)]
    public void What_the_encoders_trees_write_layer_by_layer_is_read_back(int wide, int high)
    {
        const int Layers = 6;
        var random = new Random(wide * 100 + high);
        int[] layers = [.. Enumerable.Range(0, wide * high).Select(_ => random.Next(Layers + 1))];
        int[] zeroPlanes = [.. Enumerable.Range(0, wide * high).Select(_ => random.Next(12))];
        var inclusion = new TagTree(wide, high);
        var zeros = new TagTree(wide, high);
        for (int i = 0; i < layers.Length; i++)
        {
            inclusion.SetValue(i, layers[i]);
            zeros.SetValue(i, zeroPlanes[i]);
        }
        byte[] bytes = new byte[layers.Length * 8 + 8];
        var writer = new PacketBitWriter(bytes);
        for (int layer = 0; layer < Layers; layer++)
        for (int i = 0; i < layers.Length; i++)
        {
            if (layers[i] >= layer)
                inclusion.Encode(ref writer, i, layer + 1);
            if (layers[i] == layer)
                zeros.Encode(ref writer, i, 999);
        }
        writer.Align();
        Assert.False(writer.Overflowed);

        var trees = new PrecinctTrees(wide, high);
        var reader = new PacketBitReader(bytes.AsSpan(0, writer.Position));
        for (int layer = 0; layer < Layers; layer++)
        for (int i = 0; i < layers.Length; i++)
        {
            if (layers[i] >= layer)
                Assert.Equal(layers[i] == layer, trees.Includes(ref reader, i % wide, i / wide, layer, out _));
            if (layers[i] == layer)
                Assert.Equal(zeroPlanes[i], trees.ReadZeroPlanes(ref reader, i % wide, i / wide));
        }
        reader.Align();
        Assert.Equal(writer.Position, reader.Position);
        Assert.False(reader.Exhausted);
    }

    // A tile has up to 65535 layers. The second leaf joins in none of those asked for.
    [Fact]
    public void A_leaf_of_a_late_layer_is_told_from_one_that_never_joins()
    {
        const int Layers = 1300;
        var tree = new TagTree(2, 1);
        tree.SetValue(0, 1200);
        Span<byte> bytes = stackalloc byte[1024];
        var writer = new PacketBitWriter(bytes);
        for (int layer = 0; layer < Layers; layer++)
        {
            if (layer <= 1200)
                tree.Encode(ref writer, 0, layer + 1);
            tree.Encode(ref writer, 1, layer + 1);
        }
        writer.Align();

        var trees = new PrecinctTrees(2, 1);
        var reader = new PacketBitReader(bytes[..writer.Position]);
        for (int layer = 0; layer < Layers; layer++)
        {
            if (layer <= 1200)
                Assert.Equal(layer == 1200, trees.Includes(ref reader, 0, 0, layer, out _));
            Assert.False(trees.Includes(ref reader, 1, 0, layer, out _));
        }
        reader.Align();
        Assert.Equal(writer.Position, reader.Position);
        Assert.False(reader.Exhausted);
    }
}
