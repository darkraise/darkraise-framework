using System;
using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Res.Formats;

/// <summary>
/// The index permutation behind moving a block of frames, shared by the GAI and HAI batch mutations so
/// the two formats cannot drift apart on where a dropped block lands. Pure index arithmetic: neither
/// format's frame payloads, nor GAI's wait table, are its concern.
/// </summary>
internal static class FrameBlockOrder
{
    /// <summary>
    /// The frame indices of <paramref name="count"/> frames in their order after the frames named by
    /// <paramref name="indices"/> are lifted out as one block (keeping their relative order) and
    /// reinserted at <paramref name="target"/> — an index into the list that REMAINS once the block is
    /// out, which is the meaning the single-frame move's <c>to</c> already carries. Returns null when
    /// the block is empty, i.e. there is nothing to move.
    /// </summary>
    public static List<int>? Permutation(int count, IReadOnlyList<int> indices, int target, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(indices);
        var block = new SortedSet<int>();
        foreach (int index in indices)
        {
            if (index < 0 || index >= count)
            {
                throw new ArgumentOutOfRangeException(parameterName, index, "Frame index is outside the animation.");
            }
            block.Add(index);
        }
        if (block.Count == 0)
        {
            return null;
        }

        var remaining = new List<int>(count - block.Count);
        for (int i = 0; i < count; i++)
        {
            if (!block.Contains(i))
            {
                remaining.Add(i);
            }
        }

        int at = Math.Clamp(target, 0, remaining.Count);
        var order = new List<int>(count);
        for (int i = 0; i < at; i++)
        {
            order.Add(remaining[i]);
        }
        order.AddRange(block);
        for (int i = at; i < remaining.Count; i++)
        {
            order.Add(remaining[i]);
        }
        return order;
    }
}
