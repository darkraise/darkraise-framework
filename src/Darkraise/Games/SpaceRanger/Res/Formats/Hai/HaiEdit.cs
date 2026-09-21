using System;
using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Hai;

/// <summary>
/// One HAI edit expressed as an output-indexed permutation plus at most one substituted frame, so a save
/// can stream frames straight from the source instead of materializing every one of them.
///
/// <para><c>Order[i]</c> is the SOURCE frame that becomes output frame <c>i</c>.
/// <see cref="ReplacedOutputIndex"/> is an OUTPUT position, so a replacement and a reorder compose without
/// ambiguity.</para>
/// </summary>
public readonly record struct HaiEdit(int[] Order, int? ReplacedOutputIndex, HaiFrame? ReplacementFrame)
{
    /// <summary>Substitute one frame's bytes, leaving the order alone.</summary>
    public static HaiEdit Replace(int frameCount, int index, HaiFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, frameCount);
        var order = new int[frameCount];
        for (int i = 0; i < frameCount; i++)
            order[i] = i;
        return new HaiEdit(order, index, frame);
    }

    /// <summary>Move one frame, with the same meaning <see cref="HaiMutations.MoveFrame"/> gives it.</summary>
    public static HaiEdit? Move(int frameCount, int from, int to)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(from, frameCount);
        ArgumentOutOfRangeException.ThrowIfNegative(to);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(to, frameCount);
        if (from == to)
            return null;

        var order = new List<int>(frameCount);
        for (int i = 0; i < frameCount; i++)
            if (i != from)
                order.Add(i);
        order.Insert(to, from);
        return new HaiEdit([.. order], null, null);
    }

    /// <summary>Move a selected block. Delegates to the permutation the GAI and HAI batch mutations already
    /// share, so the three cannot drift apart on where a dropped block lands.</summary>
    public static HaiEdit? MoveMany(int frameCount, IReadOnlyList<int> indices, int target)
    {
        var order = FrameBlockOrder.Permutation(frameCount, indices, target, nameof(indices));
        return order is null ? null : new HaiEdit([.. order], null, null);
    }

    /// <summary>True when <see cref="Order"/> names every source frame exactly once. A duplicated or missing
    /// index would silently corrupt the file, so the writer refuses an edit that fails this.</summary>
    public bool IsPermutationOf(int frameCount)
    {
        if (Order is null || Order.Length != frameCount)
            return false;
        var seen = new bool[frameCount];
        foreach (int index in Order)
        {
            if (index < 0 || index >= frameCount || seen[index])
                return false;
            seen[index] = true;
        }
        return true;
    }
}
