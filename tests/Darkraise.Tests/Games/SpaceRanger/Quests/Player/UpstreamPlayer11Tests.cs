using Darkraise.Games.SpaceRanger.Quests.Player;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

/// <summary>Upstream src/test/11-qmplayer.ts, describe by describe.</summary>
public class Test11CritOnLocationQm
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test11-critonlocation.qm");

    public Test11CritOnLocationQm()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
    }

    // it("-> L2")
    [Fact]
    public void To_L2()
    {
        var st = _player.JumpTo("L2");
        Assert.Equal(QuestPlayer.JumpGoBackToShip, st.Choices[0].JumpId);
        Assert.Single(st.Choices);
        _player.PerformJump(QuestPlayer.JumpGoBackToShip);
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("-> L4")
    [Fact]
    public void To_L4()
    {
        var st = _player.JumpTo("L4");
        Assert.Equal(QuestOutcome.Failed, st.Outcome);
        Assert.Empty(st.Choices);
    }

    // it("-> L5")
    [Fact]
    public void To_L5()
    {
        var st = _player.JumpTo("L5");
        Assert.Equal(QuestOutcome.Dead, st.Outcome);
        Assert.Empty(st.Choices);
    }

    // it("-> L6")
    [Fact]
    public void To_L6()
    {
        var st = _player.JumpTo("L6");
        Assert.Equal("L6", st.Text);
        var st2 = _player.JumpTo("");
        Assert.Equal(QuestOutcome.Failed, st2.Outcome);
        Assert.Empty(st2.Choices);
    }

    // it("-> L7")
    [Fact]
    public void To_L7()
    {
        var st = _player.JumpTo("L7");
        Assert.Equal("L7", st.Text);
        var st2 = _player.JumpTo("");
        Assert.Equal(QuestOutcome.Dead, st2.Outcome);
        Assert.Empty(st2.Choices);
    }

    // it("-> L8")
    [Fact]
    public void To_L8()
    {
        var st = _player.JumpTo("L8");
        Assert.Equal(QuestOutcome.Failed, st.Outcome);
        Assert.Empty(st.Choices);
    }

    // it("-> L10")
    [Fact]
    public void To_L10()
    {
        var st = _player.JumpTo("L10");
        Assert.Equal(QuestOutcome.Failed, st.Outcome);
        Assert.Empty(st.Choices);
    }
}

/// <summary>The loop body of upstream's <c>for (const ext of ["qm", "qmm"])</c> describe.</summary>
internal static class Test10LocationTextsWalkthrough
{
    // The describe's its continue from one another, so they run as one fact.
    public static void Run(string fixture)
    {
        // before("Reads and parses quest")
        var player = UpstreamPlayer.Load(fixture);
        player.Start();
        player.PerformJump(QuestPlayer.JumpIAgree);

        // it("First state undefined") only asserts true.

        // it("1nd jump to L2")
        Assert.Equal("L2-1", player.JumpTo("-> L2").Text);
        // it("1nd back to L1")
        Assert.Equal("L1-1", player.JumpTo("-> L1").Text);

        // it("2nd jump to L2")
        Assert.Equal("L2-2", player.JumpTo("-> L2").Text);
        // it("2nd back to L1")
        Assert.Equal("L1-2", player.JumpTo("-> L1").Text);

        // it("3nd jump to L2")
        Assert.Equal("L2-4", player.JumpTo("-> L2").Text);
        // it("3nd back to L1 (no text check here)")
        player.JumpTo("-> L1");
        // qm: L1-1 , qmm : L2-4

        // it("4nd jump to L2")
        Assert.Equal("L2-1", player.JumpTo("-> L2").Text);
        // it("4nd back to L1")
        Assert.Equal("L1-4", player.JumpTo("-> L1").Text);

        // it("5nd jump to L2")
        Assert.Equal("L2-2", player.JumpTo("-> L2").Text);
        // it("5nd back to L1")
        player.JumpTo("-> L1");
        // qm: L1-1 , qmm : L2-4

        // it("6nd jump to L2")
        Assert.Equal("L2-4", player.JumpTo("-> L2").Text);
        // it("6nd back to L1")
        player.JumpTo("-> L1");
        // qm: L1-2 , qmm : L2-4

        // it("7nd jump to L2")
        Assert.Equal("L2-1", player.JumpTo("-> L2").Text);
        // it("7nd back to L1")
        player.JumpTo("-> L1");
        // qm: L1-2

        // qm: 8 -> L1-1 , 9 -> L1-1, 10 -> L1-4 , 11 -> L1-1 ????
    }
}

public class Test10LocationTextsQm
{
    [Fact]
    public void Visits_walk_the_location_texts() => Test10LocationTextsWalkthrough.Run("test10-locationtexts.qm");
}

public class Test10LocationTextsQmm
{
    [Fact]
    public void Visits_walk_the_location_texts() => Test10LocationTextsWalkthrough.Run("test10-locationtexts.qmm");
}

public class Test10DeadlyLocQmm
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test10-deadly-loc.qmm");
    private readonly QuestGameState _save;

    public Test10DeadlyLocQmm()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
        _save = _player.GetSaving();
    }

    // it("Going to L5")
    [Fact]
    public void Going_to_L5()
    {
        _player.LoadSaving(_save);
        Assert.Equal(4, _player.GetState().Choices.Count);
        _player.JumpTo("-> L5");
        Assert.Single(_player.GetState().Choices);
        Assert.Equal("L5", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
        Assert.Empty(_player.GetState().Choices);
    }

    // it("Going to L4")
    [Fact]
    public void Going_to_L4()
    {
        _player.LoadSaving(_save);
        Assert.Equal(4, _player.GetState().Choices.Count);
        _player.JumpTo("-> L4");
        Assert.Equal("L4fail", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
        Assert.Empty(_player.GetState().Choices);
    }

    // it("Going to L2")
    [Fact]
    public void Going_to_L2()
    {
        _player.LoadSaving(_save);
        Assert.Equal(4, _player.GetState().Choices.Count);
        _player.JumpTo("-> L2");
        Assert.Equal("L2dead", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
        Assert.Empty(_player.GetState().Choices);
    }
}

public class LimitedLocationQmm
{
    // The describe's its continue from one another, so they run as one fact.
    [Fact]
    public void Walking_loop_leaves_one_jump()
    {
        // it("Reads and parses quest")
        var player = UpstreamPlayer.Load("limitedLocation.qmm");
        player.Start();
        player.PerformJump(QuestPlayer.JumpIAgree);

        // it("Have 3 jumps")
        Assert.Equal(3, player.GetState().Choices.Count);

        // it("Performing walking loop")
        player.JumpTo("Start --> LimitedLocation");
        player.JumpTo("LimitedLocation0 --> Start");
        player.JumpTo("Start --> LimitedLocation");
        player.JumpTo("LimitedLocation0 --> Start");

        // it("Have 1 jump")
        Assert.Single(player.GetState().Choices);
        Assert.Equal("Start -> winloc", player.GetState().Choices[0].Text);
    }
}

public class Test4ForQmm
{
    // describe("Old behaviour"): its continue from one another, so they run as one fact.
    [Fact]
    public void Old_behaviour()
    {
        // it("Reads and parses quest")
        var player = UpstreamPlayer.Load("test4-forqmm.qm");
        player.Start();
        player.PerformJump(QuestPlayer.JumpIAgree);

        // it("Performing walking loop")
        player.JumpTo("-> L1");
        player.JumpTo("--> L2");
        player.JumpTo("");
        player.JumpTo("");
        player.JumpTo("--> L2");
        player.JumpTo("");
        player.JumpTo("");

        // it("No jump here")
        Assert.Empty(player.GetState().Choices); // TGE 4 shows not choices here
    }

    // describe("New behaviour"): its continue from one another, so they run as one fact.
    [Fact]
    public void New_behaviour()
    {
        // it("Reads and parses quest")
        var player = UpstreamPlayer.Load("test4-forqmm.qmm");
        player.Start();
        player.PerformJump(QuestPlayer.JumpIAgree);

        // it("Performing walking loop")
        player.JumpTo("-> L1");
        player.JumpTo("--> L2");
        player.JumpTo("");
        player.JumpTo("");
        player.JumpTo("--> L2");
        player.JumpTo("");
        player.JumpTo("");
        // Why? Why is was here?
        // jumpTo('--> L2'); jumpTo(''); assert gameState 'win' ('TGE 5 allows here to win')
        Assert.Empty(player.GetState().Choices); // TGE 5.2.9 shows not choices here
    }
}

public class Test8EmptyLocQmm
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test8-emptyloc.qmm");

    public Test8EmptyLocQmm()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
    }

    // it("-> L2")
    [Fact]
    public void To_L2()
    {
        Assert.Equal("J2desc", _player.JumpTo("-> L2").Text);
        Assert.Equal("j3desc", _player.JumpTo("").Text);
        Assert.Equal("j4desc", _player.JumpTo("").Text);
        Assert.Equal("L4", _player.JumpTo("").Text);
    }

    // it("-> L5")
    [Fact]
    public void To_L5()
    {
        Assert.Equal("J5desc", _player.JumpTo("-> L5").Text);
        Assert.Equal("L4", _player.JumpTo("").Text);
    }

    // it("-> L7")
    [Fact]
    public void To_L7()
    {
        Assert.Equal("J8Desc", _player.JumpTo("-> L7").Text);
        Assert.Equal("L4", _player.JumpTo("").Text);
    }

    // it("-> L9")
    [Fact]
    public void To_L9()
    {
        Assert.Equal("J11Desc", _player.JumpTo("-> L9").Text);
        Assert.Equal("L10", _player.JumpTo("").Text);
        Assert.Equal("L4", _player.JumpTo("").Text);
    }
}

public class Test9LoopQm
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test9-loop-qm.qm");

    public Test9LoopQm()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
    }

    // it("L1 -> L1")
    [Fact]
    public void L1_to_L1()
    {
        Assert.Equal("L1", _player.JumpTo("-> L4").Text);
        Assert.Equal("L1", _player.JumpTo("-> L4").Text);
        Assert.Equal("p1_j6_crit", _player.JumpTo("-> L4").Text);
        Assert.Equal(QuestOutcome.Won, _player.JumpTo("").Outcome);
    }
}

public class Test9LoopQmm
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test9-loop.qmm");

    public Test9LoopQmm()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
    }

    // it("L1 -> L1") the first of two with that name
    [Fact]
    public void L1_to_L1_through_L4()
    {
        Assert.Equal("L1", _player.JumpTo("-> L4").Text);
        Assert.Equal("L1", _player.JumpTo("-> L4").Text);
        Assert.Equal("p1_j6_crit", _player.JumpTo("-> L4").Text);
        Assert.Equal(QuestOutcome.Won, _player.JumpTo("").Outcome);
    }

    // it("L1 -> L1") the second of two with that name
    [Fact]
    public void L1_to_L1_through_L1()
    {
        Assert.Equal("L1", _player.JumpTo("-> L1").Text);
        Assert.Equal("L1", _player.JumpTo("-> L1").Text);
        Assert.Equal("j1crit", _player.JumpTo("-> L1").Text);
        Assert.Equal(QuestOutcome.Won, _player.JumpTo("").Outcome);
    }
}
