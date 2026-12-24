using Darkraise.Imaging.Codecs.Jpeg2000;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class PrecinctTreesTests
{
    // ITU-T T.800 B.10.2, figure B.13: the blocks (0, 0), (1, 0) and (2, 0) of a precinct of 6 by 3 have the values 1, 3
    // and 2, coded as 01111, 001 and 101. The header ends with a zero bit.
    [Fact]
    public void The_zero_planes_of_the_standards_example_are_read()
    {
        var trees = new PrecinctTrees(6, 3);
        var bits = new PacketBitReader([0b0111_1001, 0b1010_0000]);

        Assert.Equal(1, trees.ReadZeroPlanes(ref bits, 0, 0));
        Assert.Equal(3, trees.ReadZeroPlanes(ref bits, 1, 0));
        Assert.Equal(2, trees.ReadZeroPlanes(ref bits, 2, 0));
        Assert.Equal(0u, bits.ReadBits(5));
        Assert.False(bits.Exhausted);
        Assert.Equal(2, bits.Position);
    }

    // 8 by 8 blocks have four levels of nodes. Layer 0 is the bit 0: the root's value is over it. Layer 1 is 110: the root
    // and the node of the first 4 by 4 blocks have the value 1, and that of the first 2 by 2 more. Layer 2 is 11: that node
    // and the first block have the value 2.
    [Fact]
    public void A_node_that_is_not_in_the_layer_answers_for_all_blocks_under_it()
    {
        var trees = new PrecinctTrees(8, 8);
        var bits = new PacketBitReader([0b0110_1100]);

        Assert.False(trees.Includes(ref bits, 0, 0, 0, out int level));
        Assert.Equal(3, level);
        Assert.False(trees.Includes(ref bits, 7, 7, 0, out level));
        Assert.Equal(3, level);
        Assert.False(trees.Includes(ref bits, 0, 0, 1, out level));
        Assert.Equal(1, level);
        Assert.False(trees.Includes(ref bits, 1, 1, 1, out level));
        Assert.Equal(1, level);
        Assert.True(trees.Includes(ref bits, 0, 0, 2, out level));
        Assert.Equal(0, level);
        Assert.Equal(0, bits.ReadBit());
        Assert.Equal(1, bits.Position);
    }

    // OpenJPEG ends the search for a value at 999.
    [Fact]
    public void Zero_planes_are_counted_to_999()
    {
        var trees = new PrecinctTrees(2, 1);
        var bits = new PacketBitReader(new byte[125]);

        Assert.Equal(999, trees.ReadZeroPlanes(ref bits, 0, 0));
        Assert.Equal(999, trees.ReadZeroPlanes(ref bits, 1, 0));
        Assert.Equal(0, bits.ReadBit());
        Assert.False(bits.Exhausted);
        bits.ReadBit();
        Assert.True(bits.Exhausted);
    }
}
