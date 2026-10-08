using System.Linq;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

/// <summary>Upstream src/test/12-qmplayer-media.ts.</summary>
public class MediaTests
{
    private readonly UpstreamPlayer _player = UpstreamPlayer.Load("mediatest.qmm");

    public MediaTests()
    {
        _player.Start();
        _player.PerformJump(QuestPlayer.JumpIAgree);
    }

    // it("No media in the beginning")
    [Fact]
    public void No_media_in_the_beginning()
    {
        Assert.Null(_player.GetState().ImageName);
        Assert.Null(_player.GetState().TrackName);
        Assert.Null(_player.GetState().SoundName);
    }

    // it("Media on location")
    [Fact]
    public void Media_on_location()
    {
        var st = _player.JumpTo("locMedia");
        Assert.Equal("Boat_01", st.ImageName);
        Assert.Equal("track1", st.TrackName);
        Assert.Equal("sound1", st.SoundName);
    }

    // it("Media on location and go back")
    [Fact]
    public void Media_on_location_and_go_back()
    {
        _player.JumpTo("locMedia");
        var st = _player.JumpTo("Back");
        Assert.Equal("Boat_01", st.ImageName);
        Assert.Equal("track1", st.TrackName);
        Assert.Null(st.SoundName);
    }

    // it("Media on jump with no description")
    [Fact]
    public void Media_on_jump_with_no_description()
    {
        var st = _player.JumpTo("jumpMediaNoDesc");
        Assert.Equal("Boat_02", st.ImageName);
        Assert.Equal("track02", st.TrackName);
        Assert.Equal("sound02", st.SoundName);
    }

    // it("Media on jump with no description and go back")
    [Fact]
    public void Media_on_jump_with_no_description_and_go_back()
    {
        _player.JumpTo("jumpMediaNoDesc");
        var st = _player.JumpTo("Back");
        Assert.Equal("Boat_02", st.ImageName);
        Assert.Equal("track02", st.TrackName);
        Assert.Null(st.SoundName);
    }

    // it("Media on jump with description")
    [Fact]
    public void Media_on_jump_with_description()
    {
        var st = _player.JumpTo("jumpMediaDesc");
        Assert.Equal("Ministry_02", st.ImageName);
        Assert.Equal("track002", st.TrackName);
        Assert.Equal("sound002", st.SoundName);
    }

    // it("Media on jump with description and go back")
    [Fact]
    public void Media_on_jump_with_description_and_go_back()
    {
        _player.JumpTo("jumpMediaDesc");
        var st0 = _player.JumpTo();
        Assert.Null(st0.SoundName);
        var st = _player.JumpTo("Back");
        Assert.Equal("Ministry_02", st.ImageName);
        Assert.Equal("track002", st.TrackName);
        Assert.Null(st0.SoundName);
    }

    // it("Media on critparam own media on jump")
    [Fact]
    public void Media_on_critparam_own_media_on_jump()
    {
        var st = _player.JumpTo("SuccessParamOnJumpMediaOwn");
        Assert.Equal("boat_03", st.ImageName);
        Assert.Equal("track3", st.TrackName);
        Assert.Equal("sound3", st.SoundName);
    }

    // it("Media on critparam jump override")
    [Fact]
    public void Media_on_critparam_jump_override()
    {
        var st = _player.JumpTo("SuccessParamMediaJumpOverride");
        Assert.Equal("drugs_00", st.ImageName);
        Assert.Equal("track05", st.TrackName);
        Assert.Equal("sound05", st.SoundName);
    }

    // it("Media on critparam location own")
    [Fact]
    public void Media_on_critparam_location_own()
    {
        var st = _player.JumpTo("SuccessParamLocationOwn");
        Assert.Equal("boat_03", st.ImageName);
        Assert.Equal("track3", st.TrackName);
        Assert.Equal("sound3", st.SoundName);
    }

    // it("Media on critparam location override")
    [Fact]
    public void Media_on_critparam_location_override()
    {
        var st = _player.JumpTo("SuccessParamLocationOverride");
        Assert.Equal("drugs_02", st.ImageName);
        Assert.Equal("track06", st.TrackName);
        Assert.Equal("sound06", st.SoundName);
    }

    // it("Media track is cleaned")
    [Fact]
    public void Media_track_is_cleaned()
    {
        var st1 = _player.JumpTo("locMedia");
        Assert.Equal("track1", st1.TrackName);
        var st2 = _player.JumpTo("Back");
        Assert.Equal("track1", st2.TrackName);
        var st3 = _player.JumpTo("cleanTrack");
        Assert.Null(st3.TrackName);
        var st4 = _player.JumpTo("back");
        Assert.Null(st4.TrackName);
    }
}

/// <summary>Upstream src/test/12-saveAndValidation.ts. Its dates are upstream's jump timestamps, which the port drops.</summary>
public class SaveAndValidationSeed1
{
    // it("That seed have 2 jumps"), it("Jumping"), it("Validating game log"), it("Partial game log is not validated"):
    // upstream runs them in order on one state.
    [Fact]
    public void Seed_someseed_plays_validates_and_rejects_a_partial_log()
    {
        var quest = QuestFixtures.LoadQuest("saveAndValidation.qm");
        var state = QuestPlayer.Init(quest, "someseed");
        state = QuestPlayer.Jump(quest, state, QuestPlayer.JumpIAgree);
        Assert.Equal(2, state.PossibleJumps.Length);
        state = QuestPlayer.Jump(quest, state, 2);
        state = QuestPlayer.Jump(quest, state, 3);
        state = QuestPlayer.Jump(quest, state, 6);
        Assert.Equal([8, 5, 1], state.ParamValues.Take(3).ToArray());
        state = QuestPlayer.Jump(quest, state, QuestPlayer.JumpGoBackToShip);
        Assert.Equal(QuestPhase.ReturnedEnding, state.Phase);
        Assert.Equal(QuestOutcome.Won, QuestPlayer.View(quest, state, UpstreamPlayer.Rus).Outcome);
        Assert.True(QuestPlayer.ValidateWinningLog(quest, state.AleaSeed, state.PerformedJumps, UpstreamPlayer.Rus));
        Assert.False(
            QuestPlayer.ValidateWinningLog(quest, state.AleaSeed, state.PerformedJumps.Take(3).ToArray(), UpstreamPlayer.Rus)
        );
    }
}

public class SaveAndValidationSeed2
{
    // it("That seed have 1 jump")
    [Fact]
    public void Seed_someseed3_offers_one_jump()
    {
        var quest = QuestFixtures.LoadQuest("saveAndValidation.qm");
        var state = QuestPlayer.Jump(quest, QuestPlayer.Init(quest, "someseed3"), QuestPlayer.JumpIAgree);
        Assert.Single(state.PossibleJumps);
    }
}
