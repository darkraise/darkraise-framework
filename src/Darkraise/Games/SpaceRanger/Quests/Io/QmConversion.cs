using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;

namespace Darkraise.Games.SpaceRanger.Quests.Io;

/// <summary>Turns a quest read by <see cref="QmReader"/> into one <see cref="QuestWriter"/> accepts. The header becomes
/// <see cref="QmmHeaders.V7OldTge"/>, so the player keeps the old-TGE rules the <c>.qm</c> asked for, with version 1.0, no
/// change log and the three unknown parameter bytes zero. The dense per-slot lists become sparse: an entry that changes
/// or restricts nothing is dropped, which the player reads exactly as the entry (no change entry is a zero-units change,
/// no condition is [min..max]). The source document is not modified.</summary>
public static class QmConversion
{
    public static QuestDocument ToQmm(QuestDocument source)
    {
        var copy = source.CloneProperties();
        copy.Header = QmmHeaders.V7OldTge;
        copy.MajorVersion = 1;
        copy.MinorVersion = 0;
        copy.ChangeLogString = null;
        foreach (var parameter in copy.Parameters)
        {
            parameter.Unknown1 = 0;
            parameter.Unknown2 = 0;
            parameter.Unknown3 = 0;
        }
        foreach (var location in source.Locations)
        {
            var clone = location.Clone();
            clone.Changes.RemoveAll(IsInert);
            copy.Locations.Add(clone);
        }
        foreach (var jump in source.Jumps)
        {
            var clone = jump.Clone();
            clone.Changes.RemoveAll(IsInert);
            clone.Conditions.RemoveAll(condition => IsUnrestricted(condition, copy.Parameters));
            copy.Jumps.Add(clone);
        }
        return copy;
    }

    internal static bool IsInert(QuestParameterChange change) =>
        change.Kind == QuestChangeKind.Units
        && change.Change == 0
        && string.IsNullOrEmpty(change.Formula)
        && string.IsNullOrEmpty(change.CritText)
        && change.ShowingType == QuestShowingType.DontTouch
        && change.Image is null
        && change.Sound is null
        && change.Track is null;

    internal static bool IsUnrestricted(QuestJumpCondition condition, IReadOnlyList<QuestParameter> parameters)
    {
        int slot = condition.ParameterNumber - 1;
        return slot >= 0
            && slot < parameters.Count
            && condition.MustFrom == parameters[slot].Min
            && condition.MustTo == parameters[slot].Max
            && condition.MustEqualValues.Count == 0
            && condition.MustModValues.Count == 0;
    }
}
