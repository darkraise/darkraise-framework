namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ComboBoxReadOnlyFocusTests
{
    public ComboBoxReadOnlyFocusTests() => ThemeManager.Initialize();

    private static ComboBox Make()
    {
        var cb = new ComboBox { IsReadOnly = true };
        cb.Items.AddRange(["Alpha", "Beta", "Gamma"]);
        cb.SelectedIndex = 0;
        return cb;
    }

    private static ComboBox MakeEditable()
    {
        var cb = Make();
        cb.IsReadOnly = false;
        return cb;
    }

    [Fact]
    public void ReadOnlyBox_WithFocus_UsesTheReadOnlyColours()
    {
        var unfocused = Make().CurrentBoxStyle;
        var cb = Make();

        cb.IsFocused = true;
        cb.IsFocusVisible = true;
        cb.OnGotFocus();
        var focused = cb.CurrentBoxStyle;

        Assert.Equal(unfocused.BorderColor, focused.BorderColor);
        Assert.Equal(unfocused.Background, focused.Background);
        Assert.NotNull(focused.FocusRing);
    }

    // Read-only comes second here, as when a form is locked under the user: the style is already built and cached.
    [Fact]
    public void TurningReadOnly_WhileFocused_TakesTheCalmBorder_AndGivesTheFocusBorderBack()
    {
        var calm = Make().CurrentBoxStyle.BorderColor;
        var cb = MakeEditable();
        cb.IsFocused = true;
        cb.OnGotFocus();
        Assert.Equal(ThemeManager.Current.BorderFocus, cb.CurrentBoxStyle.BorderColor);

        cb.IsReadOnly = true;
        Assert.Equal(calm, cb.CurrentBoxStyle.BorderColor);

        cb.IsReadOnly = false;
        Assert.Equal(ThemeManager.Current.BorderFocus, cb.CurrentBoxStyle.BorderColor);
    }

    // Without the focus the box style stays as it is, so nothing but the dim changes.
    [Fact]
    public void TurningReadOnly_WithoutTheFocus_StillRepaints_ForTheDim()
    {
        var cb = MakeEditable();
        _ = cb.CurrentBoxStyle;
        int paints = cb.InvalidateCountForTest;

        cb.IsReadOnly = true;

        Assert.Equal(paints + 1, cb.InvalidateCountForTest);
    }

    [Fact]
    public void TurningReadOnly_ClosesAnOpenList_AndTheBorderSnaps()
    {
        var window = new Window();
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        var cb = MakeEditable();
        window.Add(cb);
        _ = cb.CurrentBoxStyle; // painted once, so opening fades from there
        var popover = cb.EnableHwndFreeDropdownForTest();
        cb.OnClick();
        cb.BoxTransition!.Tick(1000f); // the focus border has faded in
        Assert.True(cb.IsOpen);
        Assert.Equal(ThemeManager.Current.BorderFocus, cb.CurrentBoxStyle.BorderColor);

        cb.IsReadOnly = true;

        Assert.False(cb.IsOpen);
        Assert.Equal(ThemeManager.Current.Border, cb.CurrentBoxStyle.BorderColor);
        Assert.Equal(IntPtr.Zero, popover.Handle);
    }
}
