namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

/// <summary>
/// Task 5.2b: the shared enter/leave state machine behind CodeDisplay's six intelligence popups
/// (completion, hover, signature help, code actions, Go-to-Symbol, diff peek) — one type, six
/// instances, rather than six bespoke copies.
/// </summary>
public class PopupMotionTests
{
    private const float EnterMs = 150f;
    private const float ExitMs = 90f;

    [Fact]
    public void InitialState_IsHidden_NotVisible_NotAnimating()
    {
        var m = new PopupMotion();
        Assert.Equal(PopupMotion.MotionState.Hidden, m.State);
        Assert.Equal(0f, m.Progress);
        Assert.False(m.IsVisible);
        Assert.False(m.IsAnimating);
    }

    [Fact]
    public void Open_FromHidden_TransitionsToEntering()
    {
        var m = new PopupMotion();
        m.Open();
        Assert.Equal(PopupMotion.MotionState.Entering, m.State);
        Assert.True(m.IsVisible);
        Assert.True(m.IsAnimating);
    }

    [Fact]
    public void Tick_EntersFullyAfterEnterDuration_BecomesShown()
    {
        var m = new PopupMotion();
        m.Open();
        bool becameHidden = m.Tick(EnterMs, EnterMs, ExitMs);
        Assert.False(becameHidden);
        Assert.Equal(PopupMotion.MotionState.Shown, m.State);
        Assert.Equal(1f, m.Progress);
        Assert.False(m.IsAnimating);
    }

    [Fact]
    public void Tick_PartialEnter_StaysEntering_ProgressBetweenZeroAndOne()
    {
        var m = new PopupMotion();
        m.Open();
        m.Tick(EnterMs / 2f, EnterMs, ExitMs);
        Assert.Equal(PopupMotion.MotionState.Entering, m.State);
        Assert.InRange(m.Progress, 0.01f, 0.99f);
    }

    [Fact]
    public void Close_FromShown_TransitionsToLeaving_KeepsProgress()
    {
        var m = new PopupMotion();
        m.Open();
        m.Tick(EnterMs, EnterMs, ExitMs); // -> Shown, Progress = 1
        m.Close();
        Assert.Equal(PopupMotion.MotionState.Leaving, m.State);
        Assert.Equal(1f, m.Progress); // Close() must not snap progress — only Tick moves it
    }

    [Fact]
    public void Tick_LeavesFullyAfterExitDuration_BecomesHidden_ReturnsTrueOnThatFrame()
    {
        var m = new PopupMotion();
        m.Open();
        m.Tick(EnterMs, EnterMs, ExitMs);
        m.Close();
        bool becameHiddenEarly = m.Tick(ExitMs / 2f, EnterMs, ExitMs);
        Assert.False(becameHiddenEarly);
        bool becameHidden = m.Tick(ExitMs / 2f, EnterMs, ExitMs);
        Assert.True(becameHidden);
        Assert.Equal(PopupMotion.MotionState.Hidden, m.State);
        Assert.Equal(0f, m.Progress);
        Assert.False(m.IsVisible);
    }

    [Fact]
    public void Close_MidEntrance_ResumesLeaveFromCurrentFraction_NoSnapToOne()
    {
        var m = new PopupMotion();
        m.Open();
        m.Tick(EnterMs / 2f, EnterMs, ExitMs); // Entering, progress ~0.5
        float progressAtClose = m.Progress;
        m.Close();
        Assert.Equal(PopupMotion.MotionState.Leaving, m.State);
        Assert.Equal(progressAtClose, m.Progress, 5); // resumed, not reset to 1 first
    }

    [Fact]
    public void Open_MidLeave_ResumesEnterFromCurrentFraction_NoSnapToZero()
    {
        var m = new PopupMotion();
        m.Open();
        m.Tick(EnterMs, EnterMs, ExitMs); // Shown, progress = 1
        m.Close();
        m.Tick(ExitMs / 2f, EnterMs, ExitMs); // Leaving, progress ~0.5
        float progressAtReopen = m.Progress;
        m.Open();
        Assert.Equal(PopupMotion.MotionState.Entering, m.State);
        Assert.Equal(progressAtReopen, m.Progress, 5); // resumed, not reset to 0 first
    }

    [Fact]
    public void Open_WhileAlreadyEnteringOrShown_IsANoOp_NoRestart()
    {
        var m = new PopupMotion();
        m.Open();
        m.Tick(EnterMs / 2f, EnterMs, ExitMs);
        float progressBefore = m.Progress;
        m.Open(); // content update while already visible — must not restart
        Assert.Equal(PopupMotion.MotionState.Entering, m.State);
        Assert.Equal(progressBefore, m.Progress);

        m.Tick(EnterMs / 2f, EnterMs, ExitMs); // -> Shown
        m.Open(); // no-op while Shown too
        Assert.Equal(PopupMotion.MotionState.Shown, m.State);
        Assert.Equal(1f, m.Progress);
    }

    [Fact]
    public void Close_WhileAlreadyHiddenOrLeaving_IsANoOp()
    {
        var m = new PopupMotion();
        m.Close(); // Hidden -> Close() no-op
        Assert.Equal(PopupMotion.MotionState.Hidden, m.State);

        m.Open();
        m.Tick(EnterMs, EnterMs, ExitMs);
        m.Close();
        m.Tick(ExitMs / 2f, EnterMs, ExitMs);
        float progressBefore = m.Progress;
        m.Close(); // already Leaving -> no-op
        Assert.Equal(PopupMotion.MotionState.Leaving, m.State);
        Assert.Equal(progressBefore, m.Progress);
    }

    [Fact]
    public void Opacity_AtEndpoints_IsZeroAndOne()
    {
        var m = new PopupMotion();
        Assert.Equal(0f, m.Opacity); // Hidden
        m.Open();
        Assert.Equal(0f, m.Opacity, 4); // just-opened, progress 0
        m.Tick(EnterMs, EnterMs, ExitMs);
        Assert.Equal(1f, m.Opacity, 4); // Shown
    }

    [Fact]
    public void Opacity_AtMidpoint_MatchesTheRealEntranceCurve()
    {
        var m = new PopupMotion();
        m.Open();
        m.Tick(EnterMs / 2f, EnterMs, ExitMs);
        Assert.Equal(Easing.Entrance(m.Progress), m.Opacity, 5);
    }

    [Fact]
    public void Scale_AtEndpoints_Is098ThenOne()
    {
        var m = new PopupMotion();
        Assert.Equal(0.98f, m.Scale, 4); // Hidden
        m.Open();
        m.Tick(EnterMs, EnterMs, ExitMs); // Shown
        Assert.Equal(1f, m.Scale, 4);
    }

    [Fact]
    public void Scale_AtMidpoint_MatchesTheRealEntranceCurve()
    {
        var m = new PopupMotion();
        m.Open();
        m.Tick(EnterMs / 2f, EnterMs, ExitMs);
        float expected = 0.98f + 0.02f * Easing.Entrance(m.Progress);
        Assert.Equal(expected, m.Scale, 5);
    }

    [Fact]
    public void Tick_WhileHidden_IsANoOp_ReturnsFalse()
    {
        var m = new PopupMotion();
        Assert.False(m.Tick(16f, EnterMs, ExitMs));
        Assert.Equal(PopupMotion.MotionState.Hidden, m.State);
    }
}
