namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 8.3 Wave 0 (S2): <see cref="InputRouter.SetFocus"/> must reconcile
/// <see cref="Control.IsFocusVisible"/> on a same-control refocus instead of early-returning
/// past it — clicking an already-keyboard-focused control must drop the ring (design-system.md
/// §6: "Mouse/pointer focus shows no ring"), and a Tab that lands on the already-focused control
/// must re-show it.
/// </summary>
[Collection("ThemeManager")]
public class FocusVisibleReconcileTests
{
    public FocusVisibleReconcileTests() => ThemeManager.Initialize();

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    private static (Window Window, InputRouter Router) Wire()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    private static FocusProbe ArrangedProbe(Window window)
    {
        var probe = new FocusProbe { Width = 100, Height = 30 };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 30));
        return probe;
    }

    [Fact]
    public void SetFocus_SameControl_MouseAfterKeyboard_ClearsRing()
    {
        var (window, router) = Wire();
        var probe = ArrangedProbe(window);

        router.SetFocus(probe, focusVisible: true);
        Assert.True(probe.IsFocusVisible);

        router.SetFocus(probe, focusVisible: false); // the mouse path's call, same control

        Assert.False(probe.IsFocusVisible);
        Assert.True(probe.IsFocused); // focus itself is untouched
        Assert.Equal(probe, router.FocusedControl);
    }

    [Fact]
    public void SetFocus_SameControl_KeyboardAfterMouse_ShowsRing()
    {
        var (window, router) = Wire();
        var probe = ArrangedProbe(window);

        router.SetFocus(probe, focusVisible: false);
        Assert.False(probe.IsFocusVisible);

        router.SetFocus(probe, focusVisible: true); // Tab cycling back onto the only focusable

        Assert.True(probe.IsFocusVisible);
    }

    [Fact]
    public void MouseDown_OnAlreadyKeyboardFocusedControl_ClearsRing()
    {
        // The end-to-end bug: HandleMouseDown used to skip SetFocus entirely for an
        // already-focused target, so the keyboard ring survived the click.
        var (window, router) = Wire();
        var probe = ArrangedProbe(window);

        router.SetFocus(probe, focusVisible: true);
        Assert.True(probe.IsFocusVisible);

        router.HandleMouseDown(MouseButton.Left, 10, 10);

        Assert.False(probe.IsFocusVisible);
        Assert.Equal(probe, router.FocusedControl);
    }

    [Fact]
    public void RadioGroup_ClickOptionWhileKeyboardFocused_ClearsOptionRing()
    {
        // RadioGroup used to hand-roll `IsFocusVisible = false` in SelectByMouse (RadioGroup.cs:75)
        // to compensate for the router's early return; with the central reconcile the hand-roll is
        // gone and the ring on the focused option's indicator still clears on a mouse selection.
        var (window, router) = Wire();
        var group = new RadioGroup();
        group.AddOption("One", "1").AddOption("Two", "2");
        window.Add(group);
        group.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(group);
        group.ArrangeOverride(new Rectangle(0, 0, 200, 80));

        router.SetFocus(group, focusVisible: true); // full path: sets the ring, then OnGotFocus → SyncFocusRing
        var first = (RadioButton)group.Children[0];
        Assert.True(first.IsFocusVisible); // SyncFocusRing put the ring on the roving option

        var second = (RadioButton)group.Children[1];
        second.OnClick(); // mouse selection of the other option

        Assert.False(first.IsFocusVisible);
        Assert.False(second.IsFocusVisible);
    }

    [Fact]
    public void PopoverFocusChild_SameControlRefocus_ClearsRing()
    {
        // Popover.FocusChild mirrors InputRouter.SetFocus for mouse-driven focus inside a popup;
        // its same-control early return must reconcile the ring the same way. The popover must be
        // OPEN: FocusChild only takes focus while it is, since production reaches it solely from
        // the popup's WM_LBUTTONDOWN.
        var popover = new Popover();
        popover.MarkOpenForTest();
        var probe = new FocusProbe();
        popover.Add(probe);

        popover.FocusChildForTest(probe);
        probe.IsFocusVisible = true; // a stale keyboard ring, however it arrived

        popover.FocusChildForTest(probe); // mouse refocus of the same child

        Assert.False(probe.IsFocusVisible);
    }
}
