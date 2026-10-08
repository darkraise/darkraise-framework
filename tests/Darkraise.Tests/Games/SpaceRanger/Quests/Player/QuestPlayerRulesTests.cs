using System.Linq;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

/// <summary>The rules the spec says the port must state, each on a quest built in memory.</summary>
public class QuestPlayerRulesTests
{
    private static QuestGameState Agree(QuestDocument doc, string seed = "s") =>
        QuestPlayer.Jump(doc, QuestPlayer.Init(doc, seed), QuestPlayer.JumpIAgree);

    [Fact]
    public void Disabled_parameter_reads_as_zero_in_formulas()
    {
        var doc = Q.Doc(Q.Param("[9]", active: 0), Q.Param("[0]"));
        var start = Q.Loc(doc, 1, QuestLocationType.Start, "a");
        start.Changes.Add(Q.Change(2, QuestChangeKind.Formula, formula: "[p1] + 5"));
        Assert.Equal(5, Agree(doc).ParamValues[1]);
    }

    [Fact]
    public void Last_entry_for_a_slot_wins_and_a_missing_slot_is_ignored()
    {
        var doc = Q.Doc(Q.Param("[0]"));
        var start = Q.Loc(doc, 1, QuestLocationType.Start, "a");
        start.Changes.Add(Q.Change(1, QuestChangeKind.Value, 3));
        start.Changes.Add(Q.Change(1, QuestChangeKind.Value, 7));
        start.Changes.Add(Q.Change(9, QuestChangeKind.Value, 1));
        Assert.Equal(7, Agree(doc).ParamValues[0]);
    }

    [Fact]
    public void Last_condition_for_a_slot_wins_and_inactive_parameters_skip_conditions()
    {
        var doc = Q.Doc(Q.Param("[5]"), Q.Param("[5]", active: 0));
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        Q.Loc(doc, 2, QuestLocationType.Ordinary, "b");
        var jump = Q.Jump(doc, 10, 1, 2);
        jump.Conditions.Add(
            new QuestJumpCondition
            {
                ParameterNumber = 1,
                MustFrom = 0,
                MustTo = 1,
            }
        );
        jump.Conditions.Add(
            new QuestJumpCondition
            {
                ParameterNumber = 1,
                MustFrom = 0,
                MustTo = 9,
            }
        );
        jump.Conditions.Add(
            new QuestJumpCondition
            {
                ParameterNumber = 2,
                MustFrom = 90,
                MustTo = 99,
            }
        );
        Assert.Equal([new QuestPossibleJump(10, true)], Agree(doc).PossibleJumps.ToArray());
    }

    [Fact]
    public void A_text_formula_landing_on_an_empty_text_shows_text_zero()
    {
        var doc = Q.Doc();
        var start = Q.Loc(doc, 1, QuestLocationType.Start, "first", "");
        start.IsTextByFormula = 1;
        start.TextSelectFormula = "2";
        Q.Loc(doc, 2, QuestLocationType.Ordinary, "b");
        Q.Jump(doc, 10, 1, 2);
        Assert.Equal("first", QuestPlayer.View(doc, Agree(doc), Q.Subs).Text);
    }

    [Fact]
    public void Every_parameter_is_clamped_on_arrival_even_without_a_change()
    {
        var doc = Q.Doc(Q.Param("[50]", max: 10));
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        Assert.Equal(10, Agree(doc).ParamValues[0]);
    }

    [Fact]
    public void Percentage_changes_round_halves_up()
    {
        var doc = Q.Doc(Q.Param("[5]"));
        Q.Loc(doc, 1, QuestLocationType.Start, "a").Changes.Add(Q.Change(1, QuestChangeKind.Percentage, 10));
        Assert.Equal(6, Agree(doc).ParamValues[0]);
    }

    [Fact]
    public void A_never_visited_location_is_entered_whatever_its_visit_limit()
    {
        var doc = Q.Doc();
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        Q.Loc(doc, 2, QuestLocationType.Ordinary, "b").MaxVisits = 1;
        Q.Jump(doc, 10, 1, 2);
        var state = Agree(doc);
        Assert.Equal([new QuestPossibleJump(10, true)], state.PossibleJumps.ToArray());
        Assert.Equal(0, state.LocationVisitCount[1]);
    }

    [Fact]
    public void An_empty_choice_text_reads_as_next()
    {
        var doc = Q.Doc();
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        Q.Loc(doc, 2, QuestLocationType.Ordinary, "b");
        Q.Jump(doc, 10, 1, 2, text: "");
        var view = QuestPlayer.View(doc, Agree(doc), Q.Subs);
        Assert.Equal([new QuestChoice("Next", 10, true)], view.Choices);
    }

    [Fact]
    public void A_blank_question_beside_a_labelled_one_is_not_offered()
    {
        var doc = Q.Doc();
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        Q.Loc(doc, 2, QuestLocationType.Ordinary, "b");
        Q.Jump(doc, 10, 1, 2, text: "");
        Q.Jump(doc, 11, 1, 2, text: "Other");
        Assert.Equal(["Other"], QuestPlayer.View(doc, Agree(doc), Q.Subs).Choices.Select(c => c.Text));
    }

    [Fact]
    public void A_disabled_ending_parameter_driven_critical_still_ends_the_quest()
    {
        var doc = Q.Doc(Q.Param("[0]", max: 10, active: 0, type: QuestParameterType.Fail));
        doc.Parameters[0].CritText = "You lost";
        Q.Loc(doc, 1, QuestLocationType.Start, "a").Changes.Add(Q.Change(1, QuestChangeKind.Value, 10));
        var state = Agree(doc);
        Assert.Equal(QuestPhase.CritOnLocation, state.Phase);
        state = QuestPlayer.Jump(doc, state, QuestPlayer.JumpNext);
        var view = QuestPlayer.View(doc, state, Q.Subs);
        Assert.Equal(QuestOutcome.Failed, view.Outcome);
        Assert.Equal("You lost", view.Text);
    }

    [Fact]
    public void A_loop_of_textless_locations_stops_at_the_auto_jump_cap()
    {
        var doc = Q.Doc();
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        Q.Loc(doc, 2, QuestLocationType.Ordinary);
        Q.Loc(doc, 3, QuestLocationType.Ordinary);
        Q.Jump(doc, 10, 1, 2);
        Q.Jump(doc, 11, 2, 3, text: "");
        Q.Jump(doc, 12, 3, 2, text: "");
        var state = Agree(doc);
        var ex = Assert.Throws<QuestPlayException>(() => QuestPlayer.Jump(doc, state, 10));
        Assert.Contains("1000", ex.Message);
    }

    [Fact]
    public void A_failing_pass_formula_is_a_play_error_naming_the_transition()
    {
        var doc = Q.Doc();
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        Q.Loc(doc, 2, QuestLocationType.Ordinary, "b");
        Q.Jump(doc, 10, 1, 2).FormulaToPass = "[p9] > 0";
        var ex = Assert.Throws<QuestPlayException>(() => Agree(doc));
        Assert.Contains("Transition 10 pass formula", ex.Message);
    }

    [Fact]
    public void Jump_leaves_its_input_state_unchanged_and_replays_identically()
    {
        var doc = Q.Doc(Q.Param("[1..50]"));
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        Q.Loc(doc, 2, QuestLocationType.Ordinary, "b");
        Q.Jump(doc, 10, 1, 2, text: "A");
        Q.Jump(doc, 11, 1, 2, text: "B");
        var init = QuestPlayer.Init(doc, "seed");
        string before = init.Digest();
        var a = QuestPlayer.Jump(doc, QuestPlayer.Jump(doc, init, QuestPlayer.JumpIAgree), 11);
        var b = QuestPlayer.Jump(doc, QuestPlayer.Jump(doc, QuestPlayer.Init(doc, "seed"), QuestPlayer.JumpIAgree), 11);
        Assert.Equal(before, init.Digest());
        Assert.Equal(a, b);
        Assert.Equal([QuestPlayer.JumpIAgree, 11], a.PerformedJumps.ToArray());
    }

    [Fact]
    public void WithParameter_clamps_and_recomputes_the_choices()
    {
        var doc = Q.Doc(Q.Param("[0]", max: 10));
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        Q.Loc(doc, 2, QuestLocationType.Ordinary, "b");
        var gated = Q.Jump(doc, 10, 1, 2, text: "Rich");
        gated.Conditions.Add(
            new QuestJumpCondition
            {
                ParameterNumber = 1,
                MustFrom = 5,
                MustTo = 10,
            }
        );
        gated.AlwaysShow = 1;
        var state = Agree(doc);
        Assert.Equal([new QuestPossibleJump(10, false)], state.PossibleJumps.ToArray());
        var edited = QuestPlayer.WithParameter(doc, state, 0, 50);
        Assert.Equal(10, edited.ParamValues[0]);
        Assert.Equal([new QuestPossibleJump(10, true)], edited.PossibleJumps.ToArray());
        Assert.Equal(state.AleaState, edited.AleaState);
        Assert.Equal(state.LocationVisitCount, edited.LocationVisitCount);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void WithParameter_rejects_a_value_that_is_not_a_finite_number(double value)
    {
        var doc = Q.Doc(Q.Param("[3]", max: 10));
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        var state = Agree(doc);
        Assert.Throws<QuestPlayException>(() => QuestPlayer.WithParameter(doc, state, 0, value));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void WithParameter_rejects_a_slot_the_quest_does_not_have(int slot)
    {
        var doc = Q.Doc(Q.Param("[3]", max: 10));
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        var state = Agree(doc);
        Assert.Throws<QuestPlayException>(() => QuestPlayer.WithParameter(doc, state, slot, 5));
    }

    [Fact]
    public void A_winning_log_validates_and_a_partial_one_does_not()
    {
        var doc = Q.Doc();
        Q.Loc(doc, 1, QuestLocationType.Start, "a");
        Q.Loc(doc, 2, QuestLocationType.Success, "won");
        Q.Jump(doc, 10, 1, 2);
        int[] log = [QuestPlayer.JumpIAgree, 10, QuestPlayer.JumpGoBackToShip];
        Assert.True(QuestPlayer.ValidateWinningLog(doc, "s", log, Q.Subs));
        Assert.False(QuestPlayer.ValidateWinningLog(doc, "s", log[..2], Q.Subs));
    }
}
