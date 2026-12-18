using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// <see cref="Tooltip.ShowWhenDisabled"/>, driven through the real <see cref="InputRouter"/>: a disabled target still
/// gets no hover, only a tooltip that asks hears the pointer on it, and the tip follows the target's state under a
/// pointer that does not move.
/// </summary>
[Collection("ThemeManager")]
public sealed class TooltipShowWhenDisabledTests : IDisposable
{
    private const float Dwell = 500f;

    private readonly Window _window;
    private readonly Panel _panel;
    private readonly Button _button;
    private readonly InputRouter _router;

    public TooltipShowWhenDisabledTests()
    {
        ThemeManager.Initialize();
        Tooltip.ResetWarmChainForTest();
        _window = new Window { Width = 400, Height = 200 };
        _panel = new Panel
        {
            Width = 200,
            Height = 100,
            IsVisualNode = true, // a window without a handle does not make its children visual
        };
        _button = new Button
        {
            Text = "Continue",
            Variant = ButtonVariant.Primary,
            Enabled = false,
        };
        _window.SetFrameSchedulerForTest(new FrameScheduler(_window));
        _window.Add(_panel);
        _panel.ArrangeOverride(new Rectangle(0, 0, 200, 100));
        _panel.Add(_button);
        _button.ArrangeOverride(new Rectangle(0, 0, 100, 32));
        _router = new InputRouter(_window);
        _window.SetInputRouterForTest(_router);
    }

    public void Dispose() => Tooltip.ResetWarmChainForTest();

    private Tooltip Tip(bool showWhenDisabled = true) =>
        new()
        {
            Target = _button,
            Text = "Resolve 2 conflicts first",
            ShowWhenDisabled = showWhenDisabled,
            HwndFreeOpenForTest = true,
        };

    private void PointAtButton() => _router.HandleMouseMove(50, 16);

    private Tooltip OpenOnDisabledButton()
    {
        var tip = Tip();
        PointAtButton();
        tip.AdvanceHoverClockForTest(Dwell);
        Assert.True(tip.IsOpen);
        return tip;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADisabledTarget_ShowsItsTip_OnlyWithTheFlag(bool showWhenDisabled)
    {
        Assert.False(new Tooltip().ShowWhenDisabled);
        var tip = Tip(showWhenDisabled);
        int entered = 0;
        _button.MouseEntered += () => entered++;

        PointAtButton();
        Assert.False(tip.IsOpen);
        tip.AdvanceHoverClockForTest(Dwell);

        Assert.Equal(showWhenDisabled, tip.IsOpen);
        Assert.False(_button.IsHovered);
        Assert.Equal(0, entered);
    }

    [Fact]
    public void TheFlag_LeavesAnEnabledTargetsTipAlone()
    {
        _button.Enabled = true;
        var tip = Tip();

        PointAtButton();
        tip.AdvanceHoverClockForTest(Dwell);

        Assert.True(tip.IsOpen);
        Assert.True(_button.IsHovered);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThePointerLeaving_ClosesTheTip(bool leavesTheWindow)
    {
        var tip = OpenOnDisabledButton();

        if (leavesTheWindow)
            _router.HandleMouseLeave();
        else
            _router.HandleMouseMove(150, 80);

        Assert.False(tip.IsOpen);
    }

    [Fact]
    public void ThePointerLeaving_CancelsTheDwell()
    {
        var tip = Tip();
        PointAtButton();

        _router.HandleMouseMove(150, 80);

        Assert.False(tip.IsHoverPendingForTest);
    }

    [Fact]
    public void TheFlag_CanChangeAfterTheTarget_AndTheTargetAfterTheFlag()
    {
        var tip = OpenOnDisabledButton();

        tip.ShowWhenDisabled = false;
        Assert.False(tip.IsOpen);

        _router.HandleMouseMove(150, 80);
        tip.ShowWhenDisabled = true;
        PointAtButton();
        Assert.True(tip.IsHoverPendingForTest);
        tip.Target = null;
        Assert.False(tip.IsHoverPendingForTest);
        tip.Target = _button;
        _router.HandleMouseMove(150, 80);
        PointAtButton();
        Assert.True(tip.IsHoverPendingForTest);
    }

    [Fact]
    public void AClick_DoesNothing()
    {
        var tip = OpenOnDisabledButton();
        int clicks = 0;
        _button.Click += () => clicks++;

        _router.HandleMouseDown(MouseButton.Left, 50, 16);
        _router.HandleMouseUp(MouseButton.Left, 50, 16);

        Assert.Equal(0, clicks);
        Assert.False(_button.IsPressed);
        Assert.True(tip.IsOpen);
    }

    [Fact]
    public void EnablingTheTarget_UnderThePointer_ClosesTheTipAndStartsANormalHover()
    {
        var tip = OpenOnDisabledButton();

        _button.Enabled = true;

        Assert.False(tip.IsOpen); // not brought straight back by the warm chain its own close started
        Assert.True(_button.IsHovered);
        tip.AdvanceHoverClockForTest(Dwell);
        Assert.True(tip.IsOpen); // the enabled button's own tip, after a dwell of its own

        _router.HandleMouseMove(150, 80);
        Assert.False(_button.IsHovered);
        Assert.False(tip.IsOpen);
    }

    [Fact]
    public void DisablingTheTarget_UnderThePointer_EndsTheHoverAndStartsAnotherDwell()
    {
        _button.Enabled = true;
        var tip = Tip();
        PointAtButton();
        tip.AdvanceHoverClockForTest(Dwell);
        Assert.True(tip.IsOpen);

        _button.Enabled = false;

        Assert.False(_button.IsHovered);
        Assert.False(tip.IsOpen);
        tip.AdvanceHoverClockForTest(Dwell);
        Assert.True(tip.IsOpen);
    }

    // Opt-in: every app that never sets the flag keeps the hover it had, until the pointer leaves.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutTheFlag_ChangingTheTargetUnderThePointer_ChangesNoHover(bool enabled)
    {
        _button.Enabled = enabled;
        var tip = Tip(showWhenDisabled: false);
        PointAtButton();
        Assert.Equal(enabled, _button.IsHovered);

        _button.Enabled = !enabled;

        Assert.Equal(enabled, _button.IsHovered);
        Assert.Equal(enabled, tip.IsHoverPendingForTest);
    }

    [Fact]
    public void AClickThatDisablesItsButton_DoesNotPopTheTipAtOnce()
    {
        _button.Enabled = true;
        var tip = Tip();
        PointAtButton();
        tip.AdvanceHoverClockForTest(Dwell);
        _button.Click += () => _button.Enabled = false;

        _router.HandleMouseDown(MouseButton.Left, 50, 16);
        _router.HandleMouseUp(MouseButton.Left, 50, 16);

        Assert.False(tip.IsOpen);
        Assert.True(tip.IsHoverPendingForTest);
    }

    [Theory]
    [InlineData("hide")]
    [InlineData("hide parent")]
    [InlineData("detach parent")]
    [InlineData("remove")]
    public void ATargetThatGoesAway_TakesItsTipWithIt(string how)
    {
        var tip = OpenOnDisabledButton();

        switch (how)
        {
            case "hide":
                _button.Visible = false;
                break;
            case "hide parent":
                _panel.Visible = false;
                break;
            case "detach parent":
                _window.Detach(_panel);
                break;
            default:
                _panel.Remove(_button);
                break;
        }

        Assert.False(tip.IsOpen);
        Assert.False(_window.FrameScheduler!.IsRegisteredContinuousForTest(tip.HoverTickShimForTest));
    }

    [Fact]
    public void EnablingAHiddenTarget_StartsNoHover()
    {
        var tip = OpenOnDisabledButton();

        _panel.Visible = false;
        _button.Enabled = true;

        Assert.False(_button.IsHovered);
        Assert.False(tip.IsHoverPendingForTest);
    }

    [Fact]
    public void ChangingAControlThePointerIsNotOn_ChangesNoHover()
    {
        var tip = Tip();

        _button.Enabled = true;
        _button.Enabled = false;

        Assert.False(_button.IsHovered);
        Assert.False(tip.IsHoverPendingForTest);
    }
}
