using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.Gai;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

/// <summary>
/// The batch frame mutations. Both exist so an editor acting on a multi-frame selection writes the
/// file once rather than once per frame, so the properties that matter are the ones a fold of the
/// existing single-frame ops would have: the same surviving frames, in the same order, with the wait
/// table still tracking them. Frames carry distinct Seek values here, which is what lets every
/// assertion name the frames themselves rather than only how many are left.
/// </summary>
public class GaiMutationsTests
{
    private static GaiAnimation Anim(int frameCount, params (int Num, int Value)[] waits) =>
        new(
            RawBytes: Array.Empty<byte>(),
            Header: new GaiHeader(
                Version: 1,
                StartX: 0,
                StartY: 0,
                FinishX: 16,
                FinishY: 16,
                FrameCount: frameCount,
                HaveBg: 0,
                WaitSeek: 64,
                WaitSize: 18 + 8 * waits.Length,
                Reserved1: 0,
                Reserved2: 0
            ),
            Frames: Enumerable
                .Range(0, frameCount)
                .Select(i => new GaiFrame(Seek: 1000 + i, Size: 10, IsZl01Compressed: false))
                .ToList(),
            WaitTable: waits.Select(w => new GaiWaitEntry(w.Num, w.Value)).ToList()
        );

    /// <summary>Frames by the Seek that identifies each one, so a reordering is visible.</summary>
    private static int[] Seeks(GaiAnimation a) => a.Frames.Select(f => f.Seek - 1000).ToArray();

    private static (int Num, int Value)[] Waits(GaiAnimation a) => a.WaitTable.Select(w => (w.Num, w.Value)).ToArray();

    [Fact]
    public void RemoveFrames_RemovesExactlyTheNamedFrames()
    {
        var result = GaiMutations.RemoveFrames(Anim(5), [0, 2]);

        Assert.Equal(new[] { 1, 3, 4 }, Seeks(result));
        Assert.Equal(3, result.Header.FrameCount);
    }

    [Fact]
    public void RemoveFrames_IsIndependentOfTheOrderTheIndicesArriveIn()
    {
        var ascending = GaiMutations.RemoveFrames(Anim(5, (0, 50), (2, 70), (4, 90)), [0, 2]);
        var descending = GaiMutations.RemoveFrames(Anim(5, (0, 50), (2, 70), (4, 90)), [2, 0]);

        Assert.Equal(Seeks(ascending), Seeks(descending));
        Assert.Equal(Waits(ascending), Waits(descending));
    }

    [Fact]
    public void RemoveFrames_MatchesFoldingTheSingleFrameOpInDescendingOrder()
    {
        var batch = GaiMutations.RemoveFrames(Anim(6, (1, 10), (3, 30), (5, 50)), [1, 3, 4]);

        var folded = Anim(6, (1, 10), (3, 30), (5, 50));
        foreach (int index in new[] { 4, 3, 1 })
        {
            folded = GaiMutations.RemoveFrame(folded, index);
        }

        Assert.Equal(Seeks(folded), Seeks(batch));
        Assert.Equal(Waits(folded), Waits(batch));
        Assert.Equal(folded.Header.FrameCount, batch.Header.FrameCount);
    }

    [Fact]
    public void RemoveFrames_DropsTheWaitEntriesOfRemovedFramesAndRenumbersTheRest()
    {
        var result = GaiMutations.RemoveFrames(Anim(5, (0, 10), (1, 20), (3, 40), (4, 50)), [0, 3]);

        // Surviving frames 1, 2, 4 become 0, 1, 2 — so 20ms follows the frame that was 1, and 50ms
        // the frame that was 4. The entries for the deleted frames are gone rather than renumbered.
        Assert.Equal(new[] { (0, 20), (2, 50) }, Waits(result));
    }

    [Fact]
    public void RemoveFrames_TreatsRepeatedIndicesAsOne()
    {
        var result = GaiMutations.RemoveFrames(Anim(4), [2, 2, 2]);

        Assert.Equal(new[] { 0, 1, 3 }, Seeks(result));
    }

    [Fact]
    public void RemoveFrames_WithNoIndicesReturnsTheInputUnchanged()
    {
        var src = Anim(3);
        Assert.Same(src, GaiMutations.RemoveFrames(src, []));
    }

    [Fact]
    public void RemoveFrames_RejectsAnIndexOutsideTheAnimation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GaiMutations.RemoveFrames(Anim(3), [0, 3]));
        Assert.Throws<ArgumentOutOfRangeException>(() => GaiMutations.RemoveFrames(Anim(3), [-1]));
    }

    [Fact]
    public void MoveFrames_DraggedRightwardsLandsAfterTheTargetFrame()
    {
        // [0,1,2,3,4] with 0,1 lifted out leaves [2,3,4]; inserting at 2 puts them behind frame 3.
        var result = GaiMutations.MoveFrames(Anim(5), [0, 1], 2);

        Assert.Equal(new[] { 2, 3, 0, 1, 4 }, Seeks(result));
    }

    [Fact]
    public void MoveFrames_DraggedLeftwardsLandsBeforeTheTargetFrame()
    {
        var result = GaiMutations.MoveFrames(Anim(5), [3, 4], 1);

        Assert.Equal(new[] { 0, 3, 4, 1, 2 }, Seeks(result));
    }

    [Fact]
    public void MoveFrames_KeepsTheBlockInItsOwnOrderEvenWhenItIsNotContiguous()
    {
        var result = GaiMutations.MoveFrames(Anim(6), [4, 0], 1);

        Assert.Equal(new[] { 1, 0, 4, 2, 3, 5 }, Seeks(result));
    }

    [Fact]
    public void MoveFrames_OfOneFrameMatchesTheSingleFrameOp()
    {
        foreach ((int from, int to) in new[] { (0, 3), (4, 1), (2, 2), (0, 4) })
        {
            var batch = GaiMutations.MoveFrames(Anim(5, (0, 10), (2, 30), (4, 50)), [from], to);
            var single = GaiMutations.MoveFrame(Anim(5, (0, 10), (2, 30), (4, 50)), from, to);

            Assert.Equal(Seeks(single), Seeks(batch));
            Assert.Equal(Waits(single).OrderBy(w => w.Num), Waits(batch).OrderBy(w => w.Num));
        }
    }

    [Fact]
    public void MoveFrames_CarriesTheWaitTableWithTheFrames()
    {
        var result = GaiMutations.MoveFrames(Anim(5, (0, 10), (3, 40)), [0, 1], 2);

        // Frames end up [2,3,0,1,4]: the 10ms that belonged to frame 0 is now on position 2, and the
        // 40ms that belonged to frame 3 on position 1.
        Assert.Equal(new[] { (2, 10), (1, 40) }, Waits(result));
    }

    [Fact]
    public void MoveFrames_ClampsATargetPastTheEndToTheEnd()
    {
        var result = GaiMutations.MoveFrames(Anim(4), [0], 99);

        Assert.Equal(new[] { 1, 2, 3, 0 }, Seeks(result));
    }

    [Fact]
    public void MoveFrames_MovingEveryFrameIsANoOp()
    {
        var result = GaiMutations.MoveFrames(Anim(3, (1, 20)), [0, 1, 2], 0);

        Assert.Equal(new[] { 0, 1, 2 }, Seeks(result));
        Assert.Equal(new[] { (1, 20) }, Waits(result));
    }

    [Fact]
    public void MoveFrames_WithNoIndicesReturnsTheInputUnchanged()
    {
        var src = Anim(3);
        Assert.Same(src, GaiMutations.MoveFrames(src, [], 1));
    }

    [Fact]
    public void MoveFrames_RejectsAnIndexOutsideTheAnimation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GaiMutations.MoveFrames(Anim(3), [3], 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => GaiMutations.MoveFrames(Anim(3), [-1], 0));
    }

    [Fact]
    public void MoveFrames_LeavesTheFrameCountAlone()
    {
        var result = GaiMutations.MoveFrames(Anim(5), [1, 2], 3);

        Assert.Equal(5, result.Header.FrameCount);
        Assert.Equal(5, result.Frames.Count);
    }
}
