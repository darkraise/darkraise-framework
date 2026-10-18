using System;
using System.Linq;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

/// <summary>Builds small quests in memory for the player tests.</summary>
internal static class Q
{
    public static readonly QuestSubstitutes Subs = new(
        "Graefe",
        "Graefe",
        "10000",
        "Mokva",
        "Diatar",
        "Bonnasis",
        "Procion",
        new DateOnly(3300, 1, 1),
        [
            "January",
            "February",
            "March",
            "April",
            "May",
            "June",
            "July",
            "August",
            "September",
            "October",
            "November",
            "December",
        ],
        "I'll take the mission",
        "Next",
        "Go back to ship"
    );

    public static QuestDocument Doc(params QuestParameter[] parameters)
    {
        var doc = new QuestDocument { TaskText = "Task for <Ranger>", SuccessText = "Well done" };
        doc.Parameters.AddRange(parameters);
        return doc;
    }

    public static QuestParameter Param(
        string starting = "[0]",
        int min = 0,
        int max = 100,
        byte active = 1,
        QuestParameterType type = QuestParameterType.Normal
    ) =>
        new()
        {
            Starting = starting,
            Min = min,
            Max = max,
            Active = active,
            Type = type,
        };

    public static QuestLocation Loc(QuestDocument doc, int id, QuestLocationType type, params string[] texts)
    {
        var location = new QuestLocation { Id = id, Type = type };
        foreach (string text in texts)
            location.Texts.Add(new QuestLocationText { Text = text });
        doc.Locations.Add(location);
        return location;
    }

    public static QuestJump Jump(QuestDocument doc, int id, int from, int to, string text = "Go", string description = "")
    {
        var jump = new QuestJump
        {
            Id = id,
            FromLocationId = from,
            ToLocationId = to,
            Text = text,
            Description = description,
            Priority = 1,
            ShowingOrder = id,
        };
        doc.Jumps.Add(jump);
        return jump;
    }

    public static QuestParameterChange Change(int number, QuestChangeKind kind, int change = 0, string? formula = null) =>
        new()
        {
            ParameterNumber = number,
            Kind = kind,
            Change = change,
            Formula = formula,
        };
}

public class QuestPlayerViewTests
{
    [Fact]
    public void Init_starts_at_the_first_start_location_with_disabled_and_money_slots()
    {
        var doc = Q.Doc(
            Q.Param("[7]"),
            Q.Param("[5]", active: 0),
            new QuestParameter
            {
                Active = 1,
                IsMoney = 1,
                Min = 0,
                Max = 5000,
                Starting = "[1]",
            }
        );
        Q.Loc(doc, 4, QuestLocationType.Ordinary, "x");
        Q.Loc(doc, 2, QuestLocationType.Start, "a");
        Q.Loc(doc, 3, QuestLocationType.Start, "b");
        var state = QuestPlayer.Init(doc, "seed");
        Assert.Equal(QuestPhase.Starting, state.Phase);
        Assert.Equal(2, state.LocationId);
        Assert.Equal([7, 0, 2000], state.ParamValues.ToArray());
        Assert.All(state.ParamShow, Assert.True);
    }

    [Fact]
    public void Init_rewrites_only_the_first_h_and_does_not_clamp()
    {
        var doc = Q.Doc(Q.Param("[150h150]", max: 100));
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        Assert.Equal(150, QuestPlayer.Init(doc, "s").ParamValues[0]);
    }

    [Fact]
    public void Init_without_a_start_or_with_a_bad_starting_value_is_a_play_error()
    {
        var doc = Q.Doc(Q.Param("["));
        Assert.Throws<QuestPlayException>(() => QuestPlayer.Init(doc, "s"));
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        var ex = Assert.Throws<QuestPlayException>(() => QuestPlayer.Init(doc, "s"));
        Assert.Contains("Parameter 1", ex.Message);
    }

    [Fact]
    public void Starting_view_shows_the_task_and_the_accept_label()
    {
        var doc = Q.Doc();
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        var view = QuestPlayer.View(doc, QuestPlayer.Init(doc, "s"), Q.Subs);
        Assert.Equal("Task for <clr>Graefe<clrEnd>", view.Text);
        Assert.Equal([new QuestChoice("I'll take the mission", QuestPlayer.JumpIAgree, true)], view.Choices);
        Assert.Empty(view.ParameterLines);
        Assert.Equal(QuestOutcome.Running, view.Outcome);
    }

    [Fact]
    public void Dates_follow_the_35_day_rule_and_add_1000_years()
    {
        var doc = Q.Doc();
        doc.TaskText = "<Day> <Date> <CurDate>";
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        var view = QuestPlayer.View(doc, QuestPlayer.Init(doc, "s") with { DaysPassed = 5 }, Q.Subs);
        Assert.Equal("<clr>30<clrEnd> <clr>5 February 4300<clrEnd> <clr>6 January 4300<clrEnd>", view.Text);
    }

    [Fact]
    public void A_date_text_replaces_the_computed_date_but_not_the_current_one()
    {
        var doc = Q.Doc();
        doc.TaskText = "<Date> <CurDate>";
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        var view = QuestPlayer.View(doc, QuestPlayer.Init(doc, "s"), Q.Subs with { DateText = "the deadline" });
        Assert.Equal("<clr>the deadline<clrEnd> <clr>1 January 4300<clrEnd>", view.Text);
    }

    [Fact]
    public void Old_tge_headers_are_the_three_qm_words_and_0x069F6BD7()
    {
        Assert.True(QuestPlayer.IsOldTge(0x423A35D2));
        Assert.True(QuestPlayer.IsOldTge(0x423A35D3));
        Assert.True(QuestPlayer.IsOldTge(0x423A35D4));
        Assert.True(QuestPlayer.IsOldTge(0x069F6BD7));
        Assert.False(QuestPlayer.IsOldTge(0x423A35D7));
        Assert.False(QuestPlayer.IsOldTge(0x423A35D6));
    }

    [Fact]
    public void View_is_pure()
    {
        var doc = Q.Doc();
        doc.TaskText = "{[1..100]}";
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        var state = QuestPlayer.Init(doc, "s");
        var before = state.Digest();
        var first = QuestPlayer.View(doc, state, Q.Subs).Text;
        Assert.Equal(first, QuestPlayer.View(doc, state, Q.Subs).Text);
        Assert.Equal(before, state.Digest());
    }
}
