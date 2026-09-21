using System;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.Hai;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class HaiEditTests
{
    private static HaiFrame Frame(byte seed) => new([seed], [seed, seed]);

    [Fact]
    public void Replace_IsTheIdentityOrderPlusOneSubstitution()
    {
        var edit = HaiEdit.Replace(4, 2, Frame(9));

        Assert.Equal([0, 1, 2, 3], edit.Order);
        Assert.Equal(2, edit.ReplacedOutputIndex);
        Assert.NotNull(edit.ReplacementFrame);
    }

    [Fact]
    public void Move_MatchesHaiMutationsMoveFrame()
    {
        var edit = HaiEdit.Move(5, from: 0, to: 3);

        Assert.NotNull(edit);
        Assert.Equal([1, 2, 3, 0, 4], edit!.Value.Order);
        Assert.Null(edit.Value.ReplacedOutputIndex);
    }

    [Fact]
    public void MoveMany_AgreesWithHaiMutationsMoveFrames()
    {
        var source = BuildAnimation(6);
        int[] indices = [4, 1];

        var moved = HaiMutations.MoveFrames(source, indices, target: 1);
        var edit = HaiEdit.MoveMany(6, indices, target: 1);

        Assert.NotNull(edit);
        var expected = edit!.Value.Order.Select(i => source.Frames[i]).ToArray();
        Assert.Equal(expected, moved.Frames.ToArray());
    }

    [Fact]
    public void MoveMany_EmptySelection_IsNull()
    {
        Assert.Null(HaiEdit.MoveMany(4, [], target: 0));
    }

    [Fact]
    public void MoveMany_IndexOutsideTheAnimation_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HaiEdit.MoveMany(4, [9], target: 0));
    }

    [Fact]
    public void MoveMany_DeduplicatesRepeatedIndices()
    {
        var edit = HaiEdit.MoveMany(4, [2, 2], target: 0);

        Assert.NotNull(edit);
        Assert.Equal(4, edit!.Value.Order.Length);
        Assert.Equal([0, 1, 2, 3], edit.Value.Order.OrderBy(i => i).ToArray());
    }

    [Theory]
    [InlineData(new[] { 0, 0, 2 })]
    [InlineData(new[] { 0, 1 })]
    public void Validate_RejectsAnOrderThatIsNotAPermutation(int[] order)
    {
        var edit = new HaiEdit(order, null, null);

        Assert.False(edit.IsPermutationOf(3));
    }

    [Fact]
    public void Validate_AcceptsATruePermutation()
    {
        Assert.True(new HaiEdit([2, 0, 1], null, null).IsPermutationOf(3));
    }

    private static HaiAnimation BuildAnimation(int count)
    {
        var frames = Enumerable.Range(0, count).Select(i => Frame((byte)i)).ToArray();
        var header = new HaiHeader(1, 1, 1, count, 3, 1, 8, 0, 0, 0, 0, 2);
        return new HaiAnimation([], header, frames);
    }
}
