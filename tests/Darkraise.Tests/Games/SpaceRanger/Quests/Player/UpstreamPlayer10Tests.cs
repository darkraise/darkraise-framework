using System.Globalization;
using System.Linq;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

/// <summary>Upstream src/test/10-qmplayer.ts, describe by describe.</summary>
public class Test6EmptyQmCritParams
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test6-empty.qm");
    private readonly QuestGameState _save;

    public Test6EmptyQmCritParams()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
        _save = _player.GetSaving();
    }

    // it("failonloc_chain")
    [Fact]
    public void failonloc_chain()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("failonloc_chain");
        Assert.Equal("p2_at_l11", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("success_on_loc_jumptext")
    [Fact]
    public void success_on_loc_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_loc_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_loc_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_loc_no_jumptext")
    [Fact]
    public void success_on_loc_no_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_loc_no_jumptext");
        Assert.Equal("success_on_loc_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_locnotext_nojumptext")
    [Fact]
    public void success_on_locnotext_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_locnotext_nojumptext");
        Assert.Equal("p1_at_l10", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_locnotext_jumptext")
    [Fact]
    public void success_on_locnotext_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_locnotext_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("p1_at_l10", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_jump_jumptext")
    [Fact]
    public void success_on_jump_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_jump_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_jump_jumptext_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_jump_nojumptext")
    [Fact]
    public void success_on_jump_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_jump_nojumptext");
        Assert.Equal("success_on_jump_nojumptext_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("fail_on_jump_jumptext")
    [Fact]
    public void fail_on_jump_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_jump_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("fail_jump_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_jump_nojumptext")
    [Fact]
    public void fail_on_jump_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_jump_nojumptext");
        Assert.Equal("fail_jump_text", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_loc_jumptext")
    [Fact]
    public void fail_on_loc_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_loc_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("fail_loc_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_loc_nojumptext")
    [Fact]
    public void fail_on_loc_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_loc_nojumptext");
        Assert.Equal("fail_loc_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_locnotext_jumptext")
    [Fact]
    public void fail_on_locnotext_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_locnotext_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("p2_failed_on_L9", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_locnotext_nojumptext")
    [Fact]
    public void fail_on_locnotext_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_locnotext_nojumptext");
        Assert.Equal("p2_failed_on_L9", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("death_on_jump_jumptext")
    [Fact]
    public void death_on_jump_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("death_on_jump_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("dead_jump_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }

    // it("death_on_jump_nojumptext")
    [Fact]
    public void death_on_jump_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("death_on_jump_nojumptext");
        Assert.Equal("dead_jump_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }

    // it("death_on_loc_jumptext")
    [Fact]
    public void death_on_loc_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("death_on_loc_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("dead_on_loc", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }

    // it("death_on_loc_nojumptext")
    [Fact]
    public void death_on_loc_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("death_on_loc_nojumptext");
        Assert.Equal("dead_on_loc", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }
}

public class Test6QmCritParamsWithActiveJump
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test6.qm");
    private readonly QuestGameState _save;

    public Test6QmCritParamsWithActiveJump()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
        _save = _player.GetSaving();
    }

    // it("success_on_loc_jumptext")
    [Fact]
    public void success_on_loc_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_loc_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_loc_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_loc_no_jumptext")
    [Fact]
    public void success_on_loc_no_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_loc_no_jumptext");
        Assert.Equal("success_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_loc_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_jump_jumptext")
    [Fact]
    public void success_on_jump_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_jump_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_jump_jumptext_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_jump_nojumptext")
    [Fact]
    public void success_on_jump_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_jump_nojumptext");
        Assert.Equal("success_on_jump_nojumptext_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("fail_on_jump_jumptext")
    [Fact]
    public void fail_on_jump_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_jump_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("fail_jump_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_jump_nojumptext")
    [Fact]
    public void fail_on_jump_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_jump_nojumptext");
        Assert.Equal("fail_jump_text", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_loc_jumptext live-after-fail")
    [Fact]
    public void fail_on_loc_jumptext_live_after_fail()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_loc_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("fail_on_loc", _player.GetState().Text);
        // Here is live-after-fail
        _player.JumpTo("");
        Assert.Equal("L3", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Running, _player.GetState().Outcome);
    }

    // it("fail_on_loc_nojumptext")
    [Fact]
    public void fail_on_loc_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_loc_nojumptext");
        Assert.Equal("fail_on_loc", _player.GetState().Text);
        // Here is live-after-fail
        _player.JumpTo("");
        Assert.Equal("L3", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Running, _player.GetState().Outcome);
    }

    // it("death_on_jump_jumptext")
    [Fact]
    public void death_on_jump_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("death_on_jump_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("dead_jump_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }

    // it("death_on_jump_nojumptext")
    [Fact]
    public void death_on_jump_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("death_on_jump_nojumptext");
        Assert.Equal("dead_jump_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }

    // it("death_on_loc_jumptext")
    [Fact]
    public void death_on_loc_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("death_on_loc_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("death_on_loc", _player.GetState().Text);
        // Here is live-after-dead
        _player.JumpTo("");
        Assert.Equal("L3", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Running, _player.GetState().Outcome);
    }

    // it("death_on_loc_nojumptext")
    [Fact]
    public void death_on_loc_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("death_on_loc_nojumptext");
        Assert.Equal("death_on_loc", _player.GetState().Text);
        // Here is live-after-dead
        _player.JumpTo("");
        Assert.Equal("L3", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Running, _player.GetState().Outcome);
    }
}

public class Test6QmCritParamsWithoutActiveJump
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test6.qm");
    private readonly QuestGameState _save;

    public Test6QmCritParamsWithoutActiveJump()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
        _save = _player.GetSaving();
    }

    private void BeforeEach()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("enable_lock");
    }

    // it("success_on_loc_jumptext")
    [Fact]
    public void success_on_loc_jumptext()
    {
        BeforeEach();
        _player.JumpTo("success_on_loc_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_loc_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_loc_no_jumptext")
    [Fact]
    public void success_on_loc_no_jumptext()
    {
        BeforeEach();
        _player.JumpTo("success_on_loc_no_jumptext");
        Assert.Equal("success_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_loc_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_jump_jumptext")
    [Fact]
    public void success_on_jump_jumptext()
    {
        BeforeEach();
        _player.JumpTo("success_on_jump_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_jump_jumptext_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_jump_nojumptext")
    [Fact]
    public void success_on_jump_nojumptext()
    {
        BeforeEach();
        _player.JumpTo("success_on_jump_nojumptext");
        Assert.Equal("success_on_jump_nojumptext_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("fail_on_jump_jumptext")
    [Fact]
    public void fail_on_jump_jumptext()
    {
        BeforeEach();
        _player.JumpTo("fail_on_jump_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("fail_jump_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_jump_nojumptext")
    [Fact]
    public void fail_on_jump_nojumptext()
    {
        BeforeEach();
        _player.JumpTo("fail_on_jump_nojumptext");
        Assert.Equal("fail_jump_text", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_loc_jumptext")
    [Fact]
    public void fail_on_loc_jumptext()
    {
        BeforeEach();
        _player.JumpTo("fail_on_loc_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("fail_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("fail_loc_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_loc_nojumptext")
    [Fact]
    public void fail_on_loc_nojumptext()
    {
        BeforeEach();
        _player.JumpTo("fail_on_loc_nojumptext");
        Assert.Equal("fail_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("fail_loc_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("death_on_jump_jumptext")
    [Fact]
    public void death_on_jump_jumptext()
    {
        BeforeEach();
        _player.JumpTo("death_on_jump_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("dead_jump_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }

    // it("death_on_jump_nojumptext")
    [Fact]
    public void death_on_jump_nojumptext()
    {
        BeforeEach();
        _player.JumpTo("death_on_jump_nojumptext");
        Assert.Equal("dead_jump_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }

    // it("death_on_loc_jumptext")
    [Fact]
    public void death_on_loc_jumptext()
    {
        BeforeEach();
        _player.JumpTo("death_on_loc_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("death_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("dead_on_loc", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }

    // it("death_on_loc_nojumptext")
    [Fact]
    public void death_on_loc_nojumptext()
    {
        BeforeEach();
        _player.JumpTo("death_on_loc_nojumptext");
        Assert.Equal("death_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("dead_on_loc", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }
}

/// <summary>Upstream names this describe "test6.qm with permitLiveAfterDeath=false" and loads test6.qmm.</summary>
public class Test6QmmWithoutLiveAfterDeath
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test6.qmm");
    private readonly QuestGameState _save;

    public Test6QmmWithoutLiveAfterDeath()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
        _save = _player.GetSaving();
    }

    // it("success_on_loc_jumptext")
    [Fact]
    public void success_on_loc_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_loc_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_loc_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_loc_no_jumptext")
    [Fact]
    public void success_on_loc_no_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_loc_no_jumptext");
        Assert.Equal("success_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_loc_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_jump_jumptext")
    [Fact]
    public void success_on_jump_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_jump_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("success_on_jump_jumptext_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("success_on_jump_nojumptext")
    [Fact]
    public void success_on_jump_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("success_on_jump_nojumptext");
        Assert.Equal("success_on_jump_nojumptext_msg", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, _player.GetState().Outcome);
    }

    // it("fail_on_jump_jumptext")
    [Fact]
    public void fail_on_jump_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_jump_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("fail_jump_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_jump_nojumptext")
    [Fact]
    public void fail_on_jump_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_jump_nojumptext");
        Assert.Equal("fail_jump_text", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_loc_jumptext")
    [Fact]
    public void fail_on_loc_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_loc_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("fail_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("fail_loc_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("fail_on_loc_nojumptext")
    [Fact]
    public void fail_on_loc_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("fail_on_loc_nojumptext");
        Assert.Equal("fail_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("fail_loc_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, _player.GetState().Outcome);
    }

    // it("death_on_jump_jumptext")
    [Fact]
    public void death_on_jump_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("death_on_jump_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("dead_jump_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }

    // it("death_on_jump_nojumptext")
    [Fact]
    public void death_on_jump_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("death_on_jump_nojumptext");
        Assert.Equal("dead_jump_msg", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }

    // it("death_on_loc_jumptext")
    [Fact]
    public void death_on_loc_jumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("death_on_loc_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("death_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("dead_on_loc", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }

    // it("death_on_loc_nojumptext")
    [Fact]
    public void death_on_loc_nojumptext()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("death_on_loc_nojumptext");
        Assert.Equal("death_on_loc", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("dead_on_loc", _player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, _player.GetState().Outcome);
    }
}

public class Test5Qm
{
    // The upstream describe's its continue from one another, so they run as one fact.
    [Fact]
    public void Reads_accepts_and_lands_in_L2()
    {
        // it("Reads and parses quest")
        var player = UpstreamPlayer.Load("test5.qm");
        player.Start();
        // it("Accept")
        player.PerformJump(QuestPlayer.JumpIAgree);
        // it("In L2")
        Assert.Equal("L2", player.GetState().Text);
    }
}

public class Test5EmptyStartUsingFormulaQm
{
    [Fact]
    public void Reads_accepts_and_lands_in_L2()
    {
        // it("Reads and parses quest")
        var player = UpstreamPlayer.Load("test5-emptystart-usingformula.qm");
        player.Start();
        // it("Accept")
        player.PerformJump(QuestPlayer.JumpIAgree);
        // it("In L2")
        Assert.Equal("L2", player.GetState().Text);
    }
}

public class Test5EmptyStartUsingOrderQm
{
    [Fact]
    public void Reads_accepts_jumps_and_lands_in_L2()
    {
        // it("Reads and parses quest")
        var player = UpstreamPlayer.Load("test5-emptystart-usingorder.qm");
        player.Start();
        // it("Accept")
        player.PerformJump(QuestPlayer.JumpIAgree);
        // it("have jump")
        player.JumpTo("");
        // it("In L2")
        Assert.Equal("L2", player.GetState().Text);
    }
}

public class Test5EmptyLocTextEmptyLocAutojumpQm
{
    [Fact]
    public void Reads_accepts_and_lands_in_L2()
    {
        // it("Reads and parses quest")
        var player = UpstreamPlayer.Load("test5-emptyloctext-emptyloc-autojump.qm");
        player.Start();
        // it("Accept")
        player.PerformJump(QuestPlayer.JumpIAgree);
        // it("In L2")
        Assert.Equal("L2", player.GetState().Text);
    }
}

public class Test5EmptyLocTextEmptyLocNoAutojumpQmDoing1To8
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test5-emptyloctext-emptyloc-noautojump.qm");

    public Test5EmptyLocTextEmptyLocNoAutojumpQmDoing1To8()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
    }

    // it("1_nojumptext_emptyloc_noloctext_jumptext")
    [Fact]
    public void _1_nojumptext_emptyloc_noloctext_jumptext()
    {
        _player.JumpTo("1_nojumptext_emptyloc_noloctext_jumptext");
        Assert.Equal("", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("2_jumptext_emptyloc_noloctext_jumptext")
    [Fact]
    public void _2_jumptext_emptyloc_noloctext_jumptext()
    {
        _player.JumpTo("2_jumptext_emptyloc_noloctext_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("3_nojumptext_noemptyloc_noloctext_jumptext")
    [Fact]
    public void _3_nojumptext_noemptyloc_noloctext_jumptext()
    {
        _player.JumpTo("3_nojumptext_noemptyloc_noloctext_jumptext");
        Assert.Equal("", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("4_jumptext_noemptyloc_noloctext_jumptext")
    [Fact]
    public void _4_jumptext_noemptyloc_noloctext_jumptext()
    {
        _player.JumpTo("4_jumptext_noemptyloc_noloctext_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("5_nojumptext_emptyloc_loctext_jumptext")
    [Fact]
    public void _5_nojumptext_emptyloc_loctext_jumptext()
    {
        _player.JumpTo("5_nojumptext_emptyloc_loctext_jumptext");
        Assert.Equal("L10", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("6_jumptext_emptyloc_loctext_jumptext")
    [Fact]
    public void _6_jumptext_emptyloc_loctext_jumptext()
    {
        _player.JumpTo("6_jumptext_emptyloc_loctext_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("7_nojumptext_noemptyloc_loctext_jumptext")
    [Fact]
    public void _7_nojumptext_noemptyloc_loctext_jumptext()
    {
        _player.JumpTo("7_nojumptext_noemptyloc_loctext_jumptext");
        Assert.Equal("L11", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("8_jumptext_noemptyloc_loctext_jumptext")
    [Fact]
    public void _8_jumptext_noemptyloc_loctext_jumptext()
    {
        _player.JumpTo("8_jumptext_noemptyloc_loctext_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L13", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }
}

public class Test5EmptyLocTextEmptyLocAutojumpQmDoing9To16
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test5-emptyloctext-emptyloc-autojump.qm");

    public Test5EmptyLocTextEmptyLocAutojumpQmDoing9To16()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
    }

    // it("9_nojumptext_emptyloc_noloctext_nojumptext")
    [Fact]
    public void _9_nojumptext_emptyloc_noloctext_nojumptext()
    {
        _player.JumpTo("9_nojumptext_emptyloc_noloctext_nojumptext");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("10_jumptext_emptyloc_noloctext_nojumptext")
    [Fact]
    public void _10_jumptext_emptyloc_noloctext_nojumptext()
    {
        _player.JumpTo("10_jumptext_emptyloc_noloctext_nojumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("11_nojumptext_noemptyloc_noloctext_nojumptext")
    [Fact]
    public void _11_nojumptext_noemptyloc_noloctext_nojumptext()
    {
        _player.JumpTo("11_nojumptext_noemptyloc_noloctext_nojumptext");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("12_jumptext_noemptyloc_noloctext_nojumptext")
    [Fact]
    public void _12_jumptext_noemptyloc_noloctext_nojumptext()
    {
        _player.JumpTo("12_jumptext_noemptyloc_noloctext_nojumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("13_nojumptext_emptyloc_loctext_nojumptext")
    [Fact]
    public void _13_nojumptext_emptyloc_loctext_nojumptext()
    {
        _player.JumpTo("13_nojumptext_emptyloc_loctext_nojumptext");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("14_jumptext_emptyloc_loctext_nojumptext")
    [Fact]
    public void _14_jumptext_emptyloc_loctext_nojumptext()
    {
        _player.JumpTo("14_jumptext_emptyloc_loctext_nojumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("15_nojumptext_noemptyloc_loctext_nojumptext")
    [Fact]
    public void _15_nojumptext_noemptyloc_loctext_nojumptext()
    {
        _player.JumpTo("15_nojumptext_noemptyloc_loctext_nojumptext");
        Assert.Equal("L11", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("16_jumptext_noemptyloc_loctext_nojumptext")
    [Fact]
    public void _16_jumptext_noemptyloc_loctext_nojumptext()
    {
        _player.JumpTo("16_jumptext_noemptyloc_loctext_nojumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L13", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }
}

public class Test5EmptyLocTextEmptyLocNoAutojumpQmm
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test5-emptyloctext-emptyloc-noautojump.qmm");

    public Test5EmptyLocTextEmptyLocNoAutojumpQmm()
    {
        // it("Loads quest")
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
    }

    // it.skip("Location is empty, but have text, so it is shown")
    [Fact(Skip = "Skipped upstream")]
    public void Location_is_empty_but_have_text_so_it_is_shown()
    {
        Assert.Equal("Empry loc with text", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L2", _player.GetState().Text);
    }
}

public class Test5EmptyLocTextEmptyLocNoAutojumpQmmDoing1To8
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test5-emptyloctext-emptyloc-noautojump.qmm");

    public Test5EmptyLocTextEmptyLocNoAutojumpQmmDoing1To8()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
        _player.JumpTo("");
    }

    // it("1_nojumptext_emptyloc_noloctext_jumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _1_nojumptext_emptyloc_noloctext_jumptext()
    {
        _player.JumpTo("1_nojumptext_emptyloc_noloctext_jumptext");
        Assert.Equal("", _player.GetState().Text); // L2 here in TGE 5.2.9
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("2_jumptext_emptyloc_noloctext_jumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _2_jumptext_emptyloc_noloctext_jumptext()
    {
        _player.JumpTo("2_jumptext_emptyloc_noloctext_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("3_nojumptext_noemptyloc_noloctext_jumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _3_nojumptext_noemptyloc_noloctext_jumptext()
    {
        _player.JumpTo("3_nojumptext_noemptyloc_noloctext_jumptext");
        Assert.Equal("", _player.GetState().Text); // L2 here in TGE 5.2.9
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("4_jumptext_noemptyloc_noloctext_jumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _4_jumptext_noemptyloc_noloctext_jumptext()
    {
        _player.JumpTo("4_jumptext_noemptyloc_noloctext_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("", _player.GetState().Text); // jumptext here in TGE 5.2.9
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("5_nojumptext_emptyloc_loctext_jumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _5_nojumptext_emptyloc_loctext_jumptext()
    {
        _player.JumpTo("5_nojumptext_emptyloc_loctext_jumptext");
        Assert.Equal("L10", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("6_jumptext_emptyloc_loctext_jumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _6_jumptext_emptyloc_loctext_jumptext()
    {
        _player.JumpTo("6_jumptext_emptyloc_loctext_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("7_nojumptext_noemptyloc_loctext_jumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _7_nojumptext_noemptyloc_loctext_jumptext()
    {
        _player.JumpTo("7_nojumptext_noemptyloc_loctext_jumptext");
        Assert.Equal("L11", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("8_jumptext_noemptyloc_loctext_jumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _8_jumptext_noemptyloc_loctext_jumptext()
    {
        _player.JumpTo("8_jumptext_noemptyloc_loctext_jumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L13", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }
}

public class Test5EmptyLocTextEmptyLocAutojumpQmmDoing9To16
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test5-emptyloctext-emptyloc-autojump.qmm");

    public Test5EmptyLocTextEmptyLocAutojumpQmmDoing9To16()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
        _player.JumpTo();
    }

    // it("9_nojumptext_emptyloc_noloctext_nojumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _9_nojumptext_emptyloc_noloctext_nojumptext()
    {
        _player.JumpTo("9_nojumptext_emptyloc_noloctext_nojumptext");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("10_jumptext_emptyloc_noloctext_nojumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _10_jumptext_emptyloc_noloctext_nojumptext()
    {
        _player.JumpTo("10_jumptext_emptyloc_noloctext_nojumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("11_nojumptext_noemptyloc_noloctext_nojumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _11_nojumptext_noemptyloc_noloctext_nojumptext()
    {
        _player.JumpTo("11_nojumptext_noemptyloc_noloctext_nojumptext");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("12_jumptext_noemptyloc_noloctext_nojumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _12_jumptext_noemptyloc_noloctext_nojumptext()
    {
        _player.JumpTo("12_jumptext_noemptyloc_noloctext_nojumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("13_nojumptext_emptyloc_loctext_nojumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _13_nojumptext_emptyloc_loctext_nojumptext()
    {
        _player.JumpTo("13_nojumptext_emptyloc_loctext_nojumptext");
        Assert.Equal("L10", _player.GetState().Text); // Here is difference between tge4 and tge5
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("14_jumptext_emptyloc_loctext_nojumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _14_jumptext_emptyloc_loctext_nojumptext()
    {
        _player.JumpTo("14_jumptext_emptyloc_loctext_nojumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("15_nojumptext_noemptyloc_loctext_nojumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _15_nojumptext_noemptyloc_loctext_nojumptext()
    {
        _player.JumpTo("15_nojumptext_noemptyloc_loctext_nojumptext");
        Assert.Equal("L11", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }

    // it("16_jumptext_noemptyloc_loctext_nojumptext")
    [Fact(Skip = "Skipped upstream")]
    public void _16_jumptext_noemptyloc_loctext_nojumptext()
    {
        _player.JumpTo("16_jumptext_noemptyloc_loctext_nojumptext");
        Assert.Equal("jumptext", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L13", _player.GetState().Text);
        _player.JumpTo("");
        Assert.Equal("L6", _player.GetState().Text);
    }
}

public class Test4Qm
{
    // The upstream describe's its continue from one another, so they run as one fact.
    [Fact]
    public void Available_jumps_walkthrough()
    {
        // it("Reads and parses quest")
        var player = UpstreamPlayer.Load("test4.qm");
        player.Start();
        // it("Accept")
        player.PerformJump(QuestPlayer.JumpIAgree);

        // it("2 jumps available, going first loop")
        player.JumpTo("-> L1");
        Assert.Equal(3, player.GetState().Choices.Count);
        var save = player.GetSaving();
        player.JumpTo("-> L8");
        player.JumpTo("-> L9");
        player.JumpTo("-> Start");
        player.JumpTo("-> L8");
        Assert.Empty(player.GetState().Choices);
        player.LoadSaving(save);

        // it("2 jumps available, going second loop")
        Assert.Equal(3, player.GetState().Choices.Count);
        player.JumpTo("-> L2");
        player.JumpTo("-> L3");
        player.JumpTo("-> Start");
        Assert.Equal(2, player.GetState().Choices.Count);

        // it("2 jumps available, going third loop")
        player.JumpTo("-> L4");
        player.JumpTo("-> L6");
        player.JumpTo("-> L7");
        player.JumpTo("-> L4");
        Assert.Equal("L4", player.GetState().Text);
        Assert.Single(player.GetState().Choices);
        player.JumpTo("");

        // it("L5")
        Assert.Equal("L5", player.GetState().Text);
        player.JumpTo("-> L10");
        player.JumpTo("-> L11");
        player.JumpTo("-> L5");
        player.JumpTo("-> L10");
        player.JumpTo("-> L11");
        player.JumpTo("-> L5");
        Assert.Single(player.GetState().Choices);
        player.JumpTo("-> L13");

        // it("L13")
        Assert.Equal("L13", player.GetState().Text);
        Assert.Equal(4, player.GetState().Choices.Count);
        save = player.GetSaving();
        player.JumpTo("-> L16");
        Assert.Empty(player.GetState().Choices);
        player.LoadSaving(save);
        player.JumpTo("-> L18");
        Assert.Equal(0, player.GetState().Choices.Count(x => x.Active));
        player.LoadSaving(save);
        player.JumpTo("-> L14");
        player.JumpTo("-> L13");
        player.JumpTo("-> L14");
        player.JumpTo("-> L13");
        Assert.Equal(3, player.GetState().Choices.Count);
    }
}

public class Test3QmEmptyLocationsJumps
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("test3.qm");
    private readonly QuestGameState _save;

    public Test3QmEmptyLocationsJumps()
    {
        // it("Reads and parses quest"), it("Accept")
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
        _save = _player.GetSaving();
    }

    // it("loc0text_0empty_jump0text_param=0")
    [Fact]
    public void loc0text_0empty_jump0text_param_0()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("loc0text_0empty_jump0text_param=0");
        Assert.Equal("Main menu", _player.GetState().Text);
    }

    // it("loc0text_0empty_jump0text_param=1")
    [Fact]
    public void loc0text_0empty_jump0text_param_1()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("loc0text_0empty_jump0text_param=1");
        Assert.Single(_player.GetState().Choices);
        Assert.Equal("", _player.GetState().Text);
        Assert.Equal("Win", _player.JumpTo("2win").Text);
    }

    // it("loc1text_0empty_jump0text_param=0")
    [Fact]
    public void loc1text_0empty_jump0text_param_0()
    {
        _player.LoadSaving(_save);
        Assert.False(string.IsNullOrEmpty(_player.JumpTo("loc1text_0empty_jump0text_param=0").Text));
        Assert.Single(_player.GetState().Choices);
    }

    // it("loc1text_0empty_jump0text_param=1")
    [Fact]
    public void loc1text_0empty_jump0text_param_1()
    {
        _player.LoadSaving(_save);
        Assert.False(string.IsNullOrEmpty(_player.JumpTo("loc1text_0empty_jump0text_param=1").Text));
        Assert.Single(_player.GetState().Choices);
        Assert.Equal("Win", _player.JumpTo("2win").Text);
    }

    // it("loc0text_1empty_jump0text_param=0")
    [Fact]
    public void loc0text_1empty_jump0text_param_0()
    {
        _player.LoadSaving(_save);
        Assert.Equal("Main menu", _player.JumpTo("loc0text_1empty_jump0text_param=0").Text);
    }

    // it("loc0loctext1text_1empty_jump0text_param=0")
    [Fact]
    public void loc0loctext1text_1empty_jump0text_param_0()
    {
        _player.LoadSaving(_save);
        Assert.Equal("Main menu", _player.JumpTo("loc0loctext1text_1empty_jump0text_param=0").Text);
    }

    // it("loc1loctext1text_1empty_jump0text_param=0")
    [Fact]
    public void loc1loctext1text_1empty_jump0text_param_0()
    {
        _player.LoadSaving(_save);
        Assert.Equal("some_text_l23", _player.JumpTo("loc1loctext1text_1empty_jump0text_param=0").Text);
        Assert.Equal("Main menu", _player.JumpTo("").Text);
    }

    // it("loc0loctext1jumptext1text_1empty_jump0text_param=0")
    [Fact]
    public void loc0loctext1jumptext1text_1empty_jump0text_param_0()
    {
        _player.LoadSaving(_save);
        Assert.Equal("jump52text", _player.JumpTo("loc0loctext1jumptext1text_1empty_jump0text_param=0").Text);
        Assert.Equal("Main menu", _player.JumpTo("").Text);
    }

    // it("loc1loctext1jumptext1text_1empty_jump0text_param=0")
    [Fact]
    public void loc1loctext1jumptext1text_1empty_jump0text_param_0()
    {
        _player.LoadSaving(_save);
        Assert.Equal("jump53text", _player.JumpTo("loc1loctext1jumptext1text_1empty_jump0text_param=0").Text);
        Assert.Equal("some_text_l23", _player.JumpTo("").Text);
        Assert.Equal("Main menu", _player.JumpTo("").Text);
    }

    // it("loc0text_1empty_jump0text_param=1")
    [Fact]
    public void loc0text_1empty_jump0text_param_1()
    {
        _player.LoadSaving(_save);
        _player.JumpTo("loc0text_1empty_jump0text_param=1");
        Assert.Single(_player.GetState().Choices);
        Assert.Equal("Win", _player.JumpTo("2win").Text);
    }

    // it("loc0text_1empty_jump1text_locparam=0")
    [Fact]
    public void loc0text_1empty_jump1text_locparam_0()
    {
        _player.LoadSaving(_save);
        Assert.Equal("jumpTextX", _player.JumpTo("loc0text_1empty_jump1text_locparam=0").Text);
        Assert.Equal("Main menu", _player.JumpTo("").Text);
    }

    // it("loc0text_1empty_jump1text_locparam=1")
    [Fact]
    public void loc0text_1empty_jump1text_locparam_1()
    {
        _player.LoadSaving(_save);
        Assert.Equal("jumpText", _player.JumpTo("loc0text_1empty_jump1text_locparam=1").Text);
        Assert.Single(_player.GetState().Choices);
        Assert.Equal("Win", _player.JumpTo("2win").Text);
    }

    // describe("Last test") only sets a flag for the upstream after() logging, which is dropped.
}

/// <summary>The setup its of upstream's "Player on test2.qm" describe, run before every nested describe's it.</summary>
public abstract class Test2QmMainMenu
{
    internal readonly UpstreamPlayer Player = UpstreamPlayer.Load("test2.qm");
    internal readonly QuestGameState Save;

    protected Test2QmMainMenu()
    {
        // it("Reads and parses quest")
        Player.Start();
        // it("Accept")
        Player.PerformJump(QuestPlayer.JumpIAgree);
        // it("Main menu")
        Assert.Equal("Main menu", Player.JumpTo("mainmenu").Text);
        // it("To equal")
        Assert.Equal("Here should be 1 jump", Player.JumpTo("To equal").Text);
        // it("Next")
        Assert.Single(Player.GetState().Choices);
        Player.JumpTo("next");
        Assert.Equal("Text2", Player.GetState().Text);
        // it("Next")
        Assert.Single(Player.GetState().Choices);
        Player.JumpTo("next");
        Assert.Equal("Text3", Player.GetState().Text);
        // it("Main menu")
        Assert.Equal("Main menu", Player.JumpTo("mainmenu").Text);
        // it("Save in main menu")
        Save = Player.GetSaving();
    }
}

public class Test2QmEndingLocations : Test2QmMainMenu
{
    public Test2QmEndingLocations()
    {
        Player.LoadSaving(Save);
        Player.JumpTo("ending_locations");
    }

    // it("win0")
    [Fact]
    public void win0()
    {
        Assert.Equal("Winner", Player.JumpTo("win0").Text);
        var st = Player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, st.Outcome);
    }

    // it("win1")
    [Fact]
    public void win1()
    {
        Assert.Equal("text", Player.JumpTo("win1").Text);
        Assert.Equal("Winner", Player.JumpTo("").Text);
        var st = Player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, st.Outcome);
    }

    // it("lose0")
    [Fact]
    public void lose0()
    {
        var st = Player.JumpTo("lose0");
        Assert.Equal(QuestOutcome.Failed, st.Outcome);
        Assert.Equal("Loser", st.Text);
    }

    // it("lose1")
    [Fact]
    public void lose1()
    {
        Assert.Equal("text", Player.JumpTo("lose1").Text);
        var st = Player.JumpTo("");
        Assert.Equal(QuestOutcome.Failed, st.Outcome);
        Assert.Equal("Loser", st.Text);
    }

    // it("zombie0")
    [Fact]
    public void zombie0()
    {
        var st = Player.JumpTo("zombie0");
        Assert.Equal(QuestOutcome.Dead, st.Outcome);
        Assert.Equal("Zombie", st.Text);
    }

    // it("zombie1")
    [Fact]
    public void zombie1()
    {
        Assert.Equal("text", Player.JumpTo("zombie1").Text);
        var st = Player.JumpTo("");
        Assert.Equal(QuestOutcome.Dead, st.Outcome);
        Assert.Equal("Zombie", st.Text);
    }
}

public class Test2QmLocationsWithCritParamsInUpdate : Test2QmMainMenu
{
    public Test2QmLocationsWithCritParamsInUpdate()
    {
        Player.LoadSaving(Save);
        Player.JumpTo("end_by_crit_in_loc");
    }

    // it("Fail no zombie")
    [Fact]
    public void Fail_no_zombie()
    {
        Player.JumpTo("failNoZombie");
        Assert.Equal(QuestOutcome.Dead, Player.JumpTo().Outcome);
    }

    // it("Fail wuth zombie")
    [Fact]
    public void Fail_wuth_zombie()
    {
        Player.JumpTo("failZombie");
        var st = Player.JumpTo();
        Assert.Equal("Zombie", st.Text);
        Assert.Empty(st.Choices);
    }
}

public class Test2QmEmptyLocationsJumps : Test2QmMainMenu
{
    public Test2QmEmptyLocationsJumps()
    {
        Player.LoadSaving(Save);
        Player.JumpTo("empty_loc_empty_jump");
    }

    // it("loc0text_0empty_jump0text_param=0")
    [Fact]
    public void loc0text_0empty_jump0text_param_0()
    {
        Assert.Equal("", Player.JumpTo("loc0text_0empty_jump0text_param=0").Text);
        Assert.Single(Player.GetState().Choices);
        Assert.Equal(0, Player.GetState().Choices.Count(x => x.Active));
        Assert.Equal("neverActive", Player.GetState().Choices[0].Text);
    }

    // it("loc0text_0empty_jump0text_param=1")
    [Fact]
    public void loc0text_0empty_jump0text_param_1()
    {
        Player.JumpTo("loc0text_0empty_jump0text_param=1");
        Assert.Equal(2, Player.GetState().Choices.Count);
        Assert.Equal("Win", Player.JumpTo("2win").Text);
    }

    // it("loc1text_0empty_jump0text_param=0")
    [Fact]
    public void loc1text_0empty_jump0text_param_0()
    {
        Assert.False(string.IsNullOrEmpty(Player.JumpTo("loc1text_0empty_jump0text_param=0").Text));
        Assert.Single(Player.GetState().Choices);
        Assert.Equal(0, Player.GetState().Choices.Count(x => x.Active));
        Assert.Equal("neverActive", Player.GetState().Choices[0].Text);
    }

    // it("loc1text_0empty_jump0text_param=1")
    [Fact]
    public void loc1text_0empty_jump0text_param_1()
    {
        Assert.False(string.IsNullOrEmpty(Player.JumpTo("loc1text_0empty_jump0text_param=1").Text));
        Assert.Equal(2, Player.GetState().Choices.Count);
        Assert.Equal("Win", Player.JumpTo("2win").Text);
    }

    // it("loc0text_1empty_jump0text_param=0")
    [Fact]
    public void loc0text_1empty_jump0text_param_0()
    {
        Assert.Equal("", Player.JumpTo("loc0text_1empty_jump0text_param=0").Text);
        Assert.Single(Player.GetState().Choices);
        Assert.Equal(0, Player.GetState().Choices.Count(x => x.Active));
        Assert.Equal("neverActive", Player.GetState().Choices[0].Text);
    }

    // it("loc0text_1empty_jump0text_param=1")
    [Fact]
    public void loc0text_1empty_jump0text_param_1()
    {
        Player.JumpTo("loc0text_1empty_jump0text_param=1");
        Assert.Equal(2, Player.GetState().Choices.Count);
        Assert.Equal("Win", Player.JumpTo("2win").Text);
    }

    // it("loc0text_1empty_jump1text_locparam=0")
    [Fact]
    public void loc0text_1empty_jump1text_locparam_0()
    {
        Assert.Equal("jumpTextX", Player.JumpTo("loc0text_1empty_jump1text_locparam=0").Text);
        Assert.Single(Player.GetState().Choices);
        Assert.Equal(0, Player.GetState().Choices.Count(x => x.Active));
        Assert.Equal("neverActive", Player.GetState().Choices[0].Text);
    }

    // it("loc0text_1empty_jump1text_locparam=1")
    [Fact]
    public void loc0text_1empty_jump1text_locparam_1()
    {
        Assert.Equal("jumpText", Player.JumpTo("loc0text_1empty_jump1text_locparam=1").Text);
        Assert.Equal(2, Player.GetState().Choices.Count);
        Assert.Equal("Win", Player.JumpTo("2win").Text);
    }

    // describe("Last test") only sets a flag for the upstream after() logging, which is dropped.
}

public class TestQm
{
    // The upstream describe's its continue from one another, so they run as one fact.
    [Fact]
    public void Walkthrough()
    {
        // it("Reads and parses quest")
        var player = UpstreamPlayer.Load("test.qm");
        player.Start();

        // it("Have first state")
        var state1 = player.GetState();
        Assert.False(string.IsNullOrEmpty(state1.Text));
        Assert.Equal(QuestOutcome.Running, state1.Outcome);

        // it("Jumps to accept")
        player.PerformJump(QuestPlayer.JumpIAgree);

        // it("Starting location jumps count")
        var state2 = player.GetState();
        Assert.Equal(2, state2.Choices.Count(x => x.Active));
        Assert.Equal(5, state2.Choices.Count(x => !x.Active));
        Assert.Contains("p2 / 5", state2.Choices[0].Text);
        Assert.Contains("Видно активен по формуле", state2.Choices[6].Text);

        // it("Jumps on jumpid > 2")
        state2 = player.GetState();
        player.PerformJump(state2.Choices.Where(x => x.JumpId > 2).First().JumpId);
        var state3 = player.GetState();
        // На описании P10
        player.PerformJump(state3.Choices[0].JumpId);

        // it("Next jumps, hideme param show/hide")
        var state4 = player.GetState();
        Assert.DoesNotContain("hideme", state4.ParameterLines[5]);
        Assert.Equal("Текст на переходе", state4.Text);
        player.PerformJump(state4.Choices[0].JumpId);
        var state5 = player.GetState();
        Assert.Contains("hideme", state5.ParameterLines[5]);

        // it("Пустая1")
        Assert.Equal("Пустая1", player.JumpTo("Пустая1").Text);

        // it("Пустая 2")
        var st7 = player.JumpTo("Пустая 2");
        Assert.Equal("Пустая 2 замещенный", st7.Text);
        Assert.Equal(4, st7.Choices.Count);

        // it("Пустой проверка")
        var save = player.GetSaving();
        var st8 = player.JumpTo("пустой проверка");
        Assert.Equal("HangsHere", st8.Text);
        Assert.Single(st8.Choices);
        Assert.Equal(0, st8.Choices.Count(x => x.Active));
        player.LoadSaving(save);

        // it("EmptyJumps")
        player.JumpTo("EmptyJumps");
        player.JumpTo("");
        player.JumpTo("");
        Assert.Equal("Пустая 2", player.GetState().Text);

        // it("На тест критичных")
        player.JumpTo("тест");
        Assert.Equal("Тест критичных параметров", player.GetState().Text);

        // it("Делаем сохранение")
        var save1 = player.GetSaving();

        // it("OnJumpWithoutDescription")
        player.JumpTo("OnJumpWithoutDescription");
        Assert.Equal("CritInJump", player.GetState().Text);
        player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, player.GetState().Outcome);
        player.LoadSaving(save1);

        // it("win")
        player.JumpTo("win");
        Assert.Equal("YouAreWinner", player.GetState().Text);
        player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, player.GetState().Outcome);
        player.LoadSaving(save1);

        // it("fail")
        player.JumpTo("fail");
        Assert.Equal("You failed", player.GetState().Text);
        Assert.Equal(QuestOutcome.Failed, player.GetState().Outcome);
        player.LoadSaving(save1);

        // it("dead")
        player.JumpTo("dead");
        Assert.Equal("You are dead", player.GetState().Text);
        Assert.Equal(QuestOutcome.Dead, player.GetState().Outcome);
        player.LoadSaving(save1);

        // it("OnJumpWithDescription")
        player.JumpTo("OnJumpWithDescription");
        Assert.Equal("Blablabla", player.GetState().Text);
        player.JumpTo("");
        player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, player.GetState().Outcome);
        player.LoadSaving(save1);

        // it("Спорные и лимит переходов")
        player.JumpTo("Спорные");
        player.JumpTo("2times");
        player.JumpTo("2times");
        player.JumpTo("2times");
        player.JumpTo("2times");
        Assert.True(player.GetState().Choices.Count <= 2);

        // it("Спорные, проверка вероятнотей")
        // Upstream seeds each start with Math.random; this port pins one seed, so the statistical bounds below hold or fail once.
        int randomJumpCount = 0;
        for (int i = 0; i < 700; i++)
        {
            Assert.Equal(((i + 2) % 3) + 1, int.Parse(player.GetState().Text, CultureInfo.InvariantCulture));
            randomJumpCount += player.GetState().Choices.Count(x => x.Text.Contains("random", System.StringComparison.Ordinal));
            player.JumpTo("oooo");
            Assert.Equal((i % 6) + 3, int.Parse(player.GetState().Text, CultureInfo.InvariantCulture));
            player.JumpTo("back");
        }
        var st10 = player.GetState();
        int n4 = int.Parse(st10.ParameterLines[3].Replace("<clr>", "").Replace("<clrEnd>", ""), CultureInfo.InvariantCulture);
        int n5 = int.Parse(st10.ParameterLines[4].Replace("<clr>", "").Replace("<clrEnd>", ""), CultureInfo.InvariantCulture);
        int n6 = int.Parse(st10.ParameterLines[5].Replace("<clr>", "").Replace("<clrEnd>", ""), CultureInfo.InvariantCulture);
        Assert.True(n4 > 50 && n4 < 150);
        Assert.True(n5 > 350 && n5 < 450);
        Assert.True(n6 > 150 && n6 < 250);
        Assert.True(randomJumpCount > 100 && randomJumpCount < 200);
        player.LoadSaving(save1);

        // it("LocationCritOnEmpty -> ToLocationWhichSetsCritParam-WithoutDesc")
        player.JumpTo("LocationCritOnEmpty");
        player.JumpTo("ToLocationWhichSetsCritParam-WithoutDesc");
        Assert.Equal("That location have crit param", player.GetState().Text);
        Assert.Single(player.GetState().Choices);
        player.JumpTo("");
        Assert.Equal("CritLocationMessage", player.GetState().Text);
        player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, player.GetState().Outcome);
        player.LoadSaving(save1);

        // it("LocationCritOnEmpty -> ToLocationWhichSetsCritParam-WithDesc")
        player.JumpTo("LocationCritOnEmpty");
        player.JumpTo("ToLocationWhichSetsCritParam-WithDesc");
        Assert.Equal("Description", player.GetState().Text);
        Assert.Single(player.GetState().Choices);
        player.JumpTo("");
        Assert.Equal("That location have crit param", player.GetState().Text);
        Assert.Single(player.GetState().Choices);
        player.JumpTo("");
        Assert.Equal("CritLocationMessage", player.GetState().Text);
        player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, player.GetState().Outcome);
        player.LoadSaving(save1);

        // it("LocationCritOnEmpty -> ToEmptyLocationWhichSetsCritParam-WithoutDesc")
        player.JumpTo("LocationCritOnEmpty");
        player.JumpTo("ToEmptyLocationWhichSetsCritParam-WithoutDesc");
        Assert.Equal("CritEmptyLocationMessage", player.GetState().Text);
        player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, player.GetState().Outcome);
        player.LoadSaving(save1);

        // it("LocationCritOnEmpty -> ToEmptyLocationWhichSetsCritParam-WithDesc")
        player.JumpTo("LocationCritOnEmpty");
        player.JumpTo("ToEmptyLocationWhichSetsCritParam-WithDesc");
        Assert.Equal("Description", player.GetState().Text);
        Assert.Single(player.GetState().Choices);
        player.JumpTo("");
        player.JumpTo("");
        Assert.Equal(QuestOutcome.Won, player.GetState().Outcome);
        player.LoadSaving(save1);
    }
}
