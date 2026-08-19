using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.Hai;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

/// <summary>
/// HAI's batch block move. HAI carries no timing table, so the whole content of the mutation is the
/// frame permutation — and it must be the SAME permutation GAI produces, or a dragged block would land
/// in one place in a .gai and another in a .hai. Each frame here carries its own index as its first
/// palette byte, so every assertion names the frames rather than counting them.
/// </summary>
public class HaiMutationsTests
{
    private static HaiAnimation Anim(int frameCount) =>
        new(
            RawBytes: Array.Empty<byte>(),
            Header: new HaiHeader(
                Width: 4,
                Height: 4,
                RowBytes: 4,
                Count: frameCount,
                FrameSize: 16,
                Reserved1: 0,
                Reserved2: 0,
                Reserved3: 0,
                Reserved4: 0,
                Reserved5: 0,
                Reserved6: 0,
                PalSize: 2
            ),
            Frames: Enumerable.Range(0, frameCount).Select(i => new HaiFrame(new byte[16], [(byte)i, 0])).ToList()
        );

    private static int[] Ids(HaiAnimation a) => a.Frames.Select(f => (int)f.Palette[0]).ToArray();

    [Fact]
    public void MoveFrames_DraggedRightwardsLandsAfterTheTargetFrame()
    {
        Assert.Equal(new[] { 2, 3, 0, 1, 4 }, Ids(HaiMutations.MoveFrames(Anim(5), [0, 1], 2)));
    }

    [Fact]
    public void MoveFrames_DraggedLeftwardsLandsBeforeTheTargetFrame()
    {
        Assert.Equal(new[] { 0, 3, 4, 1, 2 }, Ids(HaiMutations.MoveFrames(Anim(5), [3, 4], 1)));
    }

    [Fact]
    public void MoveFrames_OfOneFrameMatchesTheSingleFrameOp()
    {
        foreach ((int from, int to) in new[] { (0, 3), (4, 1), (2, 2), (0, 4) })
        {
            Assert.Equal(Ids(HaiMutations.MoveFrame(Anim(5), from, to)), Ids(HaiMutations.MoveFrames(Anim(5), [from], to)));
        }
    }

    [Fact]
    public void MoveFrames_KeepsTheFrameCountAndTheBlocksOwnOrder()
    {
        var result = HaiMutations.MoveFrames(Anim(6), [4, 0], 1);

        Assert.Equal(new[] { 1, 0, 4, 2, 3, 5 }, Ids(result));
        Assert.Equal(6, result.Header.Count);
    }

    [Fact]
    public void MoveFrames_WithNoIndicesReturnsTheInputUnchanged()
    {
        var src = Anim(3);
        Assert.Same(src, HaiMutations.MoveFrames(src, [], 1));
    }

    [Fact]
    public void MoveFrames_RejectsAnIndexOutsideTheAnimation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HaiMutations.MoveFrames(Anim(3), [3], 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => HaiMutations.MoveFrames(Anim(3), [-1], 0));
    }
}
