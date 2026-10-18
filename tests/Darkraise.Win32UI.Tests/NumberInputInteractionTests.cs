namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Phase 7.3 (finding TI-4) — NumberInput interaction model. Mirrors the acceptance list (a)-(i) in
/// docs/superpowers/specs/2026-07-13-numberinput-interaction-design.md. All HWND-free: focus/commit/
/// escape drive through the TextBox event seams (OnGotFocus/OnLostFocus, RaiseSubmittedForTest,
/// HandleEscapeKey — the same idioms TextBoxSeamTests/EscapeDismissalTests already use); keyboard
/// through HandleKeyStepForTest (explicit ctrl, mirroring TreeView/TabControl's *ForTest(vk, ctrl)
/// shape since the production hook reads the real GetKeyState non-deterministically); wheel through
/// the internal HandleScroll; repeat through NumberInputStepper's own IFrameTickable +
/// FrameScheduler test seam (MarqueeTests/CheckBoxRadioTransitionTests establish this idiom).
/// </summary>
[Collection("ThemeManager")]
public class NumberInputInteractionTests
{
    public NumberInputInteractionTests() => ThemeManager.Initialize();

    // ── (a) Commit matrix ──────────────────────────────────────────────────

    [Fact]
    public void Commit_TypeValidInRange_ReformatsAndNoError()
    {
        var ni = new NumberInput
        {
            Value = 1,
            Min = 0,
            Max = 100,
        };
        ni.InputBox.OnGotFocus();
        ni.InputBox.Text = "42";
        ni.InputBox.OnLostFocus(); // blur commits

        Assert.Equal(42d, ni.Value);
        Assert.Equal("42", ni.InputBox.Text);
        Assert.False(ni.HasError);
    }

    [Fact]
    public void Commit_TypeOutOfRange_ClampsOnBlur()
    {
        var ni = new NumberInput
        {
            Value = 1,
            Min = 0,
            Max = 10,
        };
        ni.InputBox.OnGotFocus();
        ni.InputBox.Text = "999";
        ni.InputBox.OnLostFocus();

        Assert.Equal(10d, ni.Value);
        Assert.Equal("10", ni.InputBox.Text);
        Assert.False(ni.HasError);
    }

    [Fact]
    public void Commit_TypeOutOfRange_ClampsOnEnter()
    {
        var ni = new NumberInput
        {
            Value = 1,
            Min = 0,
            Max = 10,
        };
        ni.InputBox.OnGotFocus();
        ni.InputBox.Text = "999";
        ni.InputBox.RaiseSubmittedForTest(); // Enter — NumberInput's internal Commit subscriber fires

        Assert.Equal(10d, ni.Value);
        Assert.False(ni.HasError);
    }

    [Fact]
    public void Commit_TypeNonNumeric_SetsHasErrorAndPreservesText()
    {
        var ni = new NumberInput { Value = 5 };
        ni.InputBox.OnGotFocus();
        ni.InputBox.Text = "abc";
        ni.InputBox.OnLostFocus();

        Assert.True(ni.HasError);
        Assert.Equal("abc", ni.InputBox.Text);
        Assert.Equal(5d, ni.Value); // stays at the last committed value, not 0
    }

    [Fact]
    public void Escape_RestoresSnapshotTextValueAndClearsError()
    {
        var ni = new NumberInput { Value = 10 };
        ni.InputBox.OnGotFocus(); // snapshots (10, "10")
        ni.InputBox.Text = "abc";
        Assert.True(ni.InputBox.HandleEscapeKey()); // Esc — Cancelled always has our internal restore

        Assert.Equal("10", ni.InputBox.Text);
        Assert.Equal(10d, ni.Value);
        Assert.False(ni.HasError);
    }

    [Fact]
    public void Escape_AfterAFailedInSessionCommit_StillRestoresOriginalSnapshot()
    {
        var ni = new NumberInput { Value = 10 };
        ni.InputBox.OnGotFocus();
        ni.InputBox.Text = "abc";
        ni.InputBox.RaiseSubmittedForTest(); // failed Enter-commit while still focused
        Assert.True(ni.HasError);

        ni.InputBox.HandleEscapeKey();

        Assert.Equal("10", ni.InputBox.Text);
        Assert.Equal(10d, ni.Value);
        Assert.False(ni.HasError);
    }

    [Fact]
    public void ValueChanged_FiresOnCommitOnly_NotOnTransientText()
    {
        var ni = new NumberInput { Value = 1 };
        var fired = new List<double>();
        ni.ValueChanged += v => fired.Add(v);

        ni.InputBox.OnGotFocus();
        ni.InputBox.Text = "5"; // transient — no commit yet
        Assert.Empty(fired);

        ni.InputBox.OnLostFocus(); // commits
        Assert.Equal([5d], fired);
    }

    // ── (b) Keyboard ────────────────────────────────────────────────────────

    [Fact]
    public void PlainTextBox_KeyInterceptorIsNull_ZeroBehaviorChange() => Assert.Null(new TextBox().KeyInterceptor);

    [Theory]
    [InlineData(VirtualKeys.Left)]
    [InlineData(VirtualKeys.Right)]
    [InlineData(VirtualKeys.Back)]
    [InlineData(VirtualKeys.Delete)]
    public void KeyInterceptor_ReturnsFalse_ForLeftRightBackDelete_CaretEditingUntouched(int vk)
    {
        var ni = new NumberInput();
        Assert.NotNull(ni.InputBox.KeyInterceptor);
        Assert.False(ni.InputBox.KeyInterceptor!(vk));
    }

    [Fact]
    public void KeyStep_Up_StepsByStep1()
    {
        var ni = new NumberInput { Value = 5, Step1 = 2 };
        Assert.True(ni.HandleKeyStepForTest(VirtualKeys.Up, ctrl: false));
        Assert.Equal(7d, ni.Value);
    }

    [Fact]
    public void KeyStep_Down_StepsByStep1Negative()
    {
        var ni = new NumberInput { Value = 5, Step1 = 2 };
        Assert.True(ni.HandleKeyStepForTest(VirtualKeys.Down, ctrl: false));
        Assert.Equal(3d, ni.Value);
    }

    [Fact]
    public void KeyStep_PageUp_StepsBy10xStep1()
    {
        var ni = new NumberInput { Value = 0, Step1 = 1 };
        ni.HandleKeyStepForTest(VirtualKeys.Prior, ctrl: false);
        Assert.Equal(10d, ni.Value);
    }

    [Fact]
    public void KeyStep_PageDown_StepsBy10xStep1Negative()
    {
        var ni = new NumberInput { Value = 20, Step1 = 1 };
        ni.HandleKeyStepForTest(VirtualKeys.Next, ctrl: false);
        Assert.Equal(10d, ni.Value);
    }

    [Fact]
    public void KeyStep_CtrlUp_JumpsToMax()
    {
        var ni = new NumberInput
        {
            Value = 5,
            Step1 = 1,
            Min = 0,
            Max = 100,
        };
        ni.HandleKeyStepForTest(VirtualKeys.Up, ctrl: true);
        Assert.Equal(100d, ni.Value);
    }

    [Fact]
    public void KeyStep_CtrlDown_JumpsToMin()
    {
        var ni = new NumberInput
        {
            Value = 5,
            Step1 = 1,
            Min = -50,
            Max = 100,
        };
        ni.HandleKeyStepForTest(VirtualKeys.Down, ctrl: true);
        Assert.Equal(-50d, ni.Value);
    }

    [Fact]
    public void KeyStep_CtrlUp_NoOpWhenMaxUnset()
    {
        var ni = new NumberInput { Value = 5, Step1 = 1 };
        ni.HandleKeyStepForTest(VirtualKeys.Up, ctrl: true);
        Assert.Equal(5d, ni.Value); // Max unset — no-op
    }

    [Fact]
    public void KeyStep_CommitsTransientTextFirst()
    {
        // typing "5" then Up yields 6, not snapshot+1 (decision 2).
        var ni = new NumberInput { Value = 1, Step1 = 1 };
        ni.InputBox.OnGotFocus();
        ni.InputBox.Text = "5";
        ni.HandleKeyStepForTest(VirtualKeys.Up, ctrl: false);
        Assert.Equal(6d, ni.Value);
    }

    // ── (c) Wheel ───────────────────────────────────────────────────────────

    [Fact]
    public void Wheel_Focused_StepsPerNotchAndConsumes()
    {
        var ni = new NumberInput { Value = 5, Step1 = 1 };
        ni.InputBox.OnGotFocus();
        bool consumed = ni.HandleScroll(NativeConstants.WHEEL_DELTA, horizontal: false);
        Assert.True(consumed);
        Assert.Equal(6d, ni.Value);
    }

    [Fact]
    public void Wheel_Unfocused_ReturnsFalse_FallsThrough()
    {
        var ni = new NumberInput { Value = 5, Step1 = 1 };
        bool consumed = ni.HandleScroll(NativeConstants.WHEEL_DELTA, horizontal: false);
        Assert.False(consumed);
        Assert.Equal(5d, ni.Value); // untouched
    }

    [Fact]
    public void Wheel_MultiNotch_BatchesIntoOneStep()
    {
        var ni = new NumberInput { Value = 5, Step1 = 1 };
        ni.InputBox.OnGotFocus();
        int fireCount = 0;
        ni.ValueChanged += _ => fireCount++;

        ni.HandleScroll(NativeConstants.WHEEL_DELTA * 3, horizontal: false); // 3 notches in one message

        Assert.Equal(8d, ni.Value);
        Assert.Equal(1, fireCount); // one committed change, not three
    }

    [Fact]
    public void Wheel_Horizontal_IsIgnored_EvenWhenFocused()
    {
        var ni = new NumberInput { Value = 5, Step1 = 1 };
        ni.InputBox.OnGotFocus();

        Assert.False(ni.HandleScroll(NativeConstants.WHEEL_DELTA, horizontal: true));
        Assert.Equal(5d, ni.Value);
    }

    // ── Disable mid-edit (ER-T01-2): cancel, never commit ──

    [Fact]
    public void DisablingMidEdit_RestoresTheStartValue_DisablesTheField_AndGivesUpFocus()
    {
        var window = new Window { Width = 400, Height = 300 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var ni = new NumberInput { Value = 10 };
        window.Add(ni);
        ni.Focus();
        Assert.Same(ni.InputBox, router.FocusedControl); // precondition: the edit holds focus
        ni.InputBox.Text = "42";

        ni.Enabled = false;

        Assert.Null(router.FocusedControl);
        Assert.Equal(10d, ni.Value);
        Assert.Equal("10", ni.Text);
        Assert.False(ni.InputBox.Enabled);

        ni.Enabled = true;
        Assert.True(ni.InputBox.Enabled);
    }

    [Fact]
    public void ABlurAfterDisablingMidEdit_DoesNotCommitTheTypedText()
    {
        var ni = new NumberInput { Value = 10 };
        ni.InputBox.OnGotFocus();
        ni.InputBox.Text = "42";

        ni.Enabled = false;
        ni.InputBox.OnLostFocus();

        Assert.Equal(10d, ni.Value);
        Assert.Equal("10", ni.Text);
    }

    // ── (d) Repeat (NumberInputStepper standalone) ─────────────────────────

    private static Window WireWindow()
    {
        var window = new Window { Width = 200, Height = 200 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    private static NumberInputStepper MakeStepper(Window window)
    {
        var stepper = new NumberInputStepper
        {
            Width = 28,
            Height = 24,
            IsVisualNode = true,
            OwnerWindow = window,
        };
        return stepper;
    }

    [Fact]
    public void Repeat_MouseDown_StepsOnceImmediatelyAndRegisters()
    {
        var window = WireWindow();
        var stepper = MakeStepper(window);
        int incCount = 0;
        stepper.IncrementClicked += () => incCount++;

        stepper.OnMouseDown(MouseButton.Left, 5, 2); // top half

        Assert.Equal(1, incCount);
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(stepper));
    }

    [Fact]
    public void Repeat_TickTo399ms_NoRepeatYet()
    {
        var window = WireWindow();
        var stepper = MakeStepper(window);
        int incCount = 0;
        stepper.IncrementClicked += () => incCount++;
        stepper.OnMouseDown(MouseButton.Left, 5, 2);
        Assert.Equal(1, incCount);

        ((IFrameTickable)stepper).OnFrameTick(399f);
        Assert.Equal(1, incCount); // still just the initial step
    }

    [Fact]
    public void Repeat_Tick400ms_FiresOneRepeat_ThenEvery150ms()
    {
        var window = WireWindow();
        var stepper = MakeStepper(window);
        int incCount = 0;
        stepper.IncrementClicked += () => incCount++;
        stepper.OnMouseDown(MouseButton.Left, 5, 2);
        var fx = (IFrameTickable)stepper;

        fx.OnFrameTick(399f);
        Assert.Equal(1, incCount);
        fx.OnFrameTick(1f); // cumulative 400ms
        Assert.Equal(2, incCount);
        fx.OnFrameTick(150f); // +150ms
        Assert.Equal(3, incCount);
        fx.OnFrameTick(150f); // +150ms
        Assert.Equal(4, incCount);
    }

    [Fact]
    public void Repeat_MouseUp_Unregisters()
    {
        var window = WireWindow();
        var stepper = MakeStepper(window);
        stepper.OnMouseDown(MouseButton.Left, 5, 2);
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(stepper));

        stepper.OnMouseUp(MouseButton.Left, 5, 2);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(stepper));
    }

    [Fact]
    public void Repeat_PointerLeavesHalf_Unregisters()
    {
        var window = WireWindow();
        var stepper = MakeStepper(window);
        stepper.OnMouseDown(MouseButton.Left, 5, 2); // top half
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(stepper));

        stepper.OnMouseMove(5, 20); // drags into the bottom half without releasing
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(stepper));
    }

    [Fact]
    public void Repeat_PointerLeavesControlEntirely_Unregisters()
    {
        var window = WireWindow();
        var stepper = MakeStepper(window);
        stepper.OnMouseDown(MouseButton.Left, 5, 2);
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(stepper));

        stepper.OnMouseLeave();
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(stepper));
    }

    [Fact]
    public void Repeat_AtBound_StopsAndUnregisters()
    {
        var window = WireWindow();
        var stepper = MakeStepper(window);
        int incCount = 0;
        stepper.IncrementClicked += () =>
        {
            incCount++;
            if (incCount == 2)
                stepper.CanIncrement = false; // the second step reaches the bound
        };
        stepper.OnMouseDown(MouseButton.Left, 5, 2);
        var fx = (IFrameTickable)stepper;

        fx.OnFrameTick(400f); // first repeat -> incCount = 2, CanIncrement now false
        Assert.Equal(2, incCount);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(stepper), "exhausting the bound must stop the repeat");

        fx.OnFrameTick(1000f); // even a huge subsequent tick must not fire again
        Assert.Equal(2, incCount);
    }

    [Fact]
    public void Repeat_AtBound_MouseDownNeverStartsWhenAlreadyExhausted()
    {
        var window = WireWindow();
        var stepper = MakeStepper(window);
        stepper.CanIncrement = false;
        int incCount = 0;
        stepper.IncrementClicked += () => incCount++;

        stepper.OnMouseDown(MouseButton.Left, 5, 2);

        Assert.Equal(0, incCount);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(stepper));
    }

    [Fact]
    public void Repeat_CadenceIsNotReducedMotionClamped()
    {
        // Stepping is interaction, not §7 decoration — the contract requires it keep working with OS
        // animations off (unlike Marquee/Animate's reduced-motion gate).
        using var scope = new MotionSettingsScope(false);
        var window = WireWindow();
        var stepper = MakeStepper(window);
        int incCount = 0;
        stepper.IncrementClicked += () => incCount++;
        stepper.OnMouseDown(MouseButton.Left, 5, 2);

        ((IFrameTickable)stepper).OnFrameTick(400f);

        Assert.Equal(2, incCount);
    }

    // ── (e) Pressed / hover paint ───────────────────────────────────────────

    [Fact]
    public void Paint_PressedHalf_FillsSurface3()
    {
        var window = WireWindow();
        var stepper = MakeStepper(window);
        stepper.OnMouseDown(MouseButton.Left, 5, 2); // top half — begins the press/repeat state

        var ctx = new RecordingDrawingContext();
        stepper.PaintContentForTest(ctx, new Rectangle(0, 0, 28, 24));

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Surface3);
    }

    [Fact]
    public void Paint_HoverHalf_FillsSurface2_WhenNotPressed()
    {
        var window = WireWindow();
        var stepper = MakeStepper(window);
        stepper.OnMouseMove(5, 2); // hover the top half only, no press

        var ctx = new RecordingDrawingContext();
        stepper.PaintContentForTest(ctx, new Rectangle(0, 0, 28, 24));

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Surface2);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Surface3);
    }

    // ── (f) At-bound chevron opacity ────────────────────────────────────────

    [Fact]
    public void Paint_AtBoundChevron_Renders45PercentOpacity_OtherHalfLive()
    {
        var window = WireWindow();
        var stepper = MakeStepper(window);
        stepper.CanIncrement = false; // top half exhausted; bottom stays live

        var ctx = new RecordingDrawingContext();
        stepper.PaintContentForTest(ctx, new Rectangle(0, 0, 28, 24));

        var strokes = ctx.Rects.Where(r => r.Op == "StrokePath").ToList();
        Assert.Equal(2, strokes.Count); // both chevrons still draw

        var expectedDimAlpha = (byte)(255 * ThemeTokens.DisabledOpacity);
        Assert.Contains(strokes, r => r.Color.A == expectedDimAlpha);
        Assert.Contains(strokes, r => r.Color.A == 255); // the live (decrement) chevron stays full alpha
    }

    [Fact]
    public void Paint_WholeControlDisabled_DoesNotDoubleDimTheChevron()
    {
        // A disabled control already rides the automatic per-node opacity wrap (VisualTreeRenderer);
        // the at-bound 45% alpha must not ALSO apply on top of that, or the glyph would read at ~20%.
        var window = WireWindow();
        var stepper = MakeStepper(window);
        stepper.Enabled = false;

        var ctx = new RecordingDrawingContext();
        stepper.PaintContentForTest(ctx, new Rectangle(0, 0, 28, 24));

        var strokes = ctx.Rects.Where(r => r.Op == "StrokePath").ToList();
        Assert.All(strokes, r => Assert.Equal(255, r.Color.A));
    }

    // ── (g) HasError border/ring recipes ─────────────────────────────────────

    [Fact]
    public void HasError_True_SetsDestructiveBorder()
    {
        var ni = new NumberInput { HasError = true };
        Assert.Equal(ThemeManager.Current.Destructive.Base, ni.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void HasError_True_AndKeyboardFocused_HaloGoesDestructive()
    {
        // §6/TI-6: the halo is keyboard-only and destructive-tinted while invalid.
        var ni = new NumberInput();
        ni.InputBox.IsFocusVisible = true;
        ni.HasError = true;

        var t = ThemeManager.Current;
        var ring = ni.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        Assert.Equal(t.Destructive.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring!.Value.Color);
        Assert.Equal(ThemeTokens.FocusHaloWidth, ring.Value.Width);
    }

    [Fact]
    public void PointerFocus_ShowsNoRing_BorderStillRecolors()
    {
        var ni = new NumberInput();
        ni.InputBox.OnGotFocus(); // pointer-style focus: IsFocusVisible stays false

        Assert.Null(ni.CurrentBoxStyle.FocusRing);
        Assert.Equal(ThemeManager.Current.Primary.Base, ni.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void HasError_GuardedSetter_NoOpSkipsRepaint()
    {
        var ni = new NumberInput();
        Assert.False(ni.HasError);
        ni.HasError = false; // no-op set must not throw or misbehave
        Assert.False(ni.HasError);
    }

    // ── (h) Plain variant ─────────────────────────────────────────────────────

    [Fact]
    public void ShowStepper_False_HidesStepperColumn()
    {
        var ni = new NumberInput();
        var stepper = ni.Children.Single(c => c != ni.InputBox);
        Assert.True(stepper.Visible);

        ni.ShowStepper = false;

        Assert.False(stepper.Visible);
        Assert.True(ni.InputBox.Visible);
    }

    [Fact]
    public void ShowStepper_False_KeyboardAndWheelStillStep()
    {
        var ni = new NumberInput
        {
            ShowStepper = false,
            Value = 5,
            Step1 = 1,
        };

        ni.HandleKeyStepForTest(VirtualKeys.Up, ctrl: false);
        Assert.Equal(6d, ni.Value);

        ni.InputBox.OnGotFocus();
        ni.HandleScroll(NativeConstants.WHEEL_DELTA, horizontal: false);
        Assert.Equal(7d, ni.Value);
    }
}
