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
