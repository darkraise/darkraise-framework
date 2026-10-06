using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Quests.Model;

/// <summary>
/// Writes one parameter's edited change or condition back into a stored list without disturbing the rest: the
/// first entry for that parameter is updated in place, a parameter with none gets a copy appended at the end, and
/// nothing is removed or reordered. Thousands of corpus lists are out of parameter order, and a later duplicate is
/// kept as data, so any rebuild of the list would rewrite quests nobody edited.
/// </summary>
public static class QuestEntryLists
{
    public static void SetChange(List<QuestParameterChange> changes, QuestParameterChange edited)
    {
        foreach (var change in changes)
        {
            if (change.ParameterNumber == edited.ParameterNumber)
            {
                change.CopyFrom(edited);
                return;
            }
        }
        changes.Add(edited.Clone());
    }

    public static void SetCondition(List<QuestJumpCondition> conditions, QuestJumpCondition edited)
    {
        foreach (var condition in conditions)
        {
            if (condition.ParameterNumber == edited.ParameterNumber)
            {
                condition.CopyFrom(edited);
                return;
            }
        }
        conditions.Add(edited.Clone());
    }
}
