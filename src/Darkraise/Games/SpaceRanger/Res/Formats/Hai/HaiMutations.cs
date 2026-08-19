using System;
using System.Collections.Generic;
using System.Linq;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Hai;

public static class HaiMutations
{
    public static HaiAnimation RemoveFrame(HaiAnimation src, int index)
    {
        if (index < 0 || index >= src.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        var frames = src.Frames.ToList();
        frames.RemoveAt(index);
        return src with { Header = src.Header with { Count = frames.Count }, Frames = frames };
    }

    /// <summary>
    /// Moves several frames as one block, keeping their relative order, in one mutation — so an editor
    /// acting on a multi-frame selection rewrites the file once rather than once per frame.
    /// <paramref name="target"/> means what <see cref="MoveFrame"/>'s <c>to</c> means: an index into the
    /// list that REMAINS once the block is lifted out. The ordering itself is
    /// <see cref="Formats.FrameBlockOrder"/>'s, shared with the GAI mutation of the same name so a
    /// dropped block cannot land in different places in the two formats.
    /// </summary>
    public static HaiAnimation MoveFrames(HaiAnimation src, IReadOnlyList<int> indices, int target)
    {
        var order = FrameBlockOrder.Permutation(src.Frames.Count, indices, target, nameof(indices));
        if (order is null)
        {
            return src;
        }

        var frames = new List<HaiFrame>(order.Count);
        foreach (int index in order)
        {
            frames.Add(src.Frames[index]);
        }
        return src with { Frames = frames };
    }

    public static HaiAnimation MoveFrame(HaiAnimation src, int from, int to)
    {
        if (from < 0 || from >= src.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(from));
        }
        if (to < 0 || to >= src.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(to));
        }
        if (from == to)
        {
            return src;
        }
        var frames = src.Frames.ToList();
        var entry = frames[from];
        frames.RemoveAt(from);
        frames.Insert(to, entry);
        return src with { Frames = frames };
    }
}
