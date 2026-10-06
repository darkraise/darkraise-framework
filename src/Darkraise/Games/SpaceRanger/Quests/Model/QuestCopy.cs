using System;
using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Quests.Model;

internal static class QuestCopy
{
    /// <summary>Replaces <paramref name="target"/>'s contents with copies of <paramref name="source"/>'s elements,
    /// keeping the target list itself: the model's lists are get-only.</summary>
    internal static void Replace<T>(List<T> target, List<T> source, Func<T, T> copy)
    {
        if (ReferenceEquals(target, source))
            return;
        target.Clear();
        foreach (var item in source)
            target.Add(copy(item));
    }
}
