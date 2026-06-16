namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class PopoverFocusTests
{
    public PopoverFocusTests() => ThemeManager.Initialize();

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
        var pop = new Popover();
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
        var pop = new Popover();
        var label = new FocusProbe(focusable: false);

        pop.FocusChildForTest(label);

        Assert.Null(pop.FocusedChildForTest);
        Assert.Equal(0, label.GotFocus);
    }

    [Fact]
    public void FocusChild_Transfer_NotifiesPreviousAndNew()
    {
        var pop = new Popover();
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
        var pop = new Popover();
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
        var pop = new Popover();
        var field = new FocusProbe(focusable: true);

        pop.FocusChildForTest(field);
        pop.FocusChildForTest(null); // close path

        Assert.Null(pop.FocusedChildForTest);
        Assert.False(field.IsFocused);
        Assert.Equal(1, field.LostFocus);
    }
}
