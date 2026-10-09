namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class PopoverFocusTests
{
    public PopoverFocusTests() => ThemeManager.Initialize();

    /// <summary>
    /// An OPEN popover with no owner window — the local-bookkeeping fallback. FocusChild only takes
    /// focus while the popover is open (production reaches it solely from WM_LBUTTONDOWN), so these
    /// must open it or they would exercise a state a real click can never produce.
    /// </summary>
    private static Popover NewOpenPopover()
    {
        var pop = new Popover();
        pop.MarkOpenForTest();
        return pop;
    }

    // Records focus callbacks so the tests can assert the popover transfers keyboard focus
    // to a clicked focusable child — the gap that left a hosted TextBox un-typeable.
    private sealed class FocusProbe : Control
    {
        public int GotFocus;
        public int LostFocus;

        public FocusProbe(bool focusable) => Focusable = focusable;

        protected internal override void OnGotFocus()
        {
            base.OnGotFocus();
            GotFocus++;
        }

        protected internal override void OnLostFocus()
        {
            base.OnLostFocus();
            LostFocus++;
        }
    }

    [Fact]
    public void FocusChild_FocusesFocusableControl()
    {
        var pop = NewOpenPopover();
        var field = new FocusProbe(focusable: true);

        pop.FocusChildForTest(field);

        Assert.Same(field, pop.FocusedChildForTest);
        Assert.True(field.IsFocused);
        Assert.False(field.IsFocusVisible); // mouse focus → no focus ring
        Assert.Equal(1, field.GotFocus);
    }

    [Fact]
    public void FocusChild_NonFocusable_DoesNotTakeFocus()
    {
        var pop = NewOpenPopover();
        var label = new FocusProbe(focusable: false);

        pop.FocusChildForTest(label);

        Assert.Null(pop.FocusedChildForTest);
        Assert.Equal(0, label.GotFocus);
    }

    [Fact]
    public void FocusChild_Transfer_NotifiesPreviousAndNew()
    {
        var pop = NewOpenPopover();
        var a = new FocusProbe(focusable: true);
        var b = new FocusProbe(focusable: true);

        pop.FocusChildForTest(a);
        pop.FocusChildForTest(b);

        Assert.Equal(1, a.LostFocus);
        Assert.False(a.IsFocused);
        Assert.Same(b, pop.FocusedChildForTest);
        Assert.True(b.IsFocused);
        Assert.Equal(1, b.GotFocus);
    }

    [Fact]
    public void FocusChild_NonFocusableClick_KeepsCurrentFocus()
    {
        var pop = NewOpenPopover();
        var field = new FocusProbe(focusable: true);
        var label = new FocusProbe(focusable: false);

        pop.FocusChildForTest(field);
        pop.FocusChildForTest(label); // clicking a non-focusable child must not steal focus

        Assert.Same(field, pop.FocusedChildForTest);
        Assert.True(field.IsFocused);
        Assert.Equal(0, field.LostFocus);
    }

    [Fact]
    public void FocusChild_Null_ClearsFocus()
    {
        var pop = NewOpenPopover();
        var field = new FocusProbe(focusable: true);

        pop.FocusChildForTest(field);
        pop.FocusChildForTest(null); // close path

        Assert.Null(pop.FocusedChildForTest);
        Assert.False(field.IsFocused);
        Assert.Equal(1, field.LostFocus);
    }

    [Fact]
    public void FocusChild_WithAnOwnerWindow_DrivesTheRouterNotTheLocalFallback()
    {
        // The five cases above deliberately cover the no-owner-window fallback. Production always
        // has a window (Open() borrows the trigger's), so at least one case must take the router
        // branch or this suite would pin only a path a real click can never reach.
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var trigger = new Button();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;

        var pop = new Popover { Target = trigger };
        pop.MarkOpenForTest();
        var field = new FocusProbe(focusable: true);
        pop.Add(field);

        pop.FocusChildForTest(field);

        Assert.Same(field, router.FocusedControl);
        Assert.Same(field, pop.FocusedChildForTest);
        Assert.Equal(1, field.GotFocus);
    }
}
