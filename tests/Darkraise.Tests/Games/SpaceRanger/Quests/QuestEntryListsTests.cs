using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests;

public sealed class QuestEntryListsTests
{
    [Fact]
    public void SetChange_updates_the_first_entry_for_the_parameter_in_place()
    {
        var other = new QuestParameterChange { ParameterNumber = 2, Change = 1 };
        var first = new QuestParameterChange { ParameterNumber = 1, Change = 3 };
        var duplicate = new QuestParameterChange { ParameterNumber = 1, Change = 9 };
        var changes = new List<QuestParameterChange> { other, first, duplicate };

        QuestEntryLists.SetChange(
            changes,
            new QuestParameterChange
            {
                ParameterNumber = 1,
                Change = 5,
                Formula = "x",
            }
        );

        Assert.Equal(3, changes.Count);
        Assert.Same(other, changes[0]);
        Assert.Same(first, changes[1]);
        Assert.Same(duplicate, changes[2]);
        Assert.Equal(5, first.Change);
        Assert.Equal("x", first.Formula);
        Assert.Equal(9, duplicate.Change);
        Assert.Equal(1, other.Change);
    }

    [Fact]
    public void SetChange_appends_a_copy_when_the_parameter_has_no_entry()
    {
        var existing = new QuestParameterChange { ParameterNumber = 3 };
        var changes = new List<QuestParameterChange> { existing };
        var edited = new QuestParameterChange { ParameterNumber = 1, Change = 4 };

        QuestEntryLists.SetChange(changes, edited);

        Assert.Equal(2, changes.Count);
        Assert.Same(existing, changes[0]);
        Assert.NotSame(edited, changes[1]);
        Assert.Equal(1, changes[1].ParameterNumber);
        Assert.Equal(4, changes[1].Change);
    }

    [Fact]
    public void SetCondition_updates_the_first_entry_in_place_and_copies_its_lists()
    {
        var first = new QuestJumpCondition
        {
            ParameterNumber = 1,
            MustFrom = 0,
            MustTo = 10,
        };
        var duplicate = new QuestJumpCondition { ParameterNumber = 1, MustFrom = 5 };
        var conditions = new List<QuestJumpCondition> { first, duplicate };
        var edited = new QuestJumpCondition
        {
            ParameterNumber = 1,
            MustFrom = 2,
            MustTo = 8,
            MustEqualValuesEqual = 1,
        };
        edited.MustEqualValues.AddRange([3, 4]);

        QuestEntryLists.SetCondition(conditions, edited);

        Assert.Equal(2, conditions.Count);
        Assert.Same(first, conditions[0]);
        Assert.Equal(2, first.MustFrom);
        Assert.Equal(8, first.MustTo);
        Assert.Equal(new[] { 3, 4 }, first.MustEqualValues);
        Assert.NotSame(edited.MustEqualValues, first.MustEqualValues);
        Assert.Equal(5, duplicate.MustFrom);
    }

    [Fact]
    public void SetCondition_appends_a_copy_when_the_parameter_has_no_entry()
    {
        var conditions = new List<QuestJumpCondition> { new() { ParameterNumber = 4 } };
        var edited = new QuestJumpCondition { ParameterNumber = 2, MustTo = 6 };

        QuestEntryLists.SetCondition(conditions, edited);

        Assert.Equal(2, conditions.Count);
        Assert.Equal(4, conditions[0].ParameterNumber);
        Assert.NotSame(edited, conditions[1]);
        Assert.Equal(2, conditions[1].ParameterNumber);
        Assert.Equal(6, conditions[1].MustTo);
    }
}
