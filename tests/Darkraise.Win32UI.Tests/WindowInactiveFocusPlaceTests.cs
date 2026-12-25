namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.WindowInactiveTests;

/// <summary>
/// <see cref="Window.KeepsFocusPlace"/> in a window that must leave another program's active: it passes the focus on from
/// the invoke queue, which the whole process shares, so the test that runs that queue keeps to the
/// <see cref="MessageLoop"/> collection.
/// </summary>
[Collection("MessageLoop")]
public class WindowInactiveFocusPlaceTests
{
    public WindowInactiveFocusPlaceTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 1)]
    public void AFieldThatGetsTheFocusOfAButtonThatWentAway_TakesTheKeyboardOnlyWhileTheWindowIsActive(
        bool removed,
        bool active,
        int grabs
    )
    {
        var bar = new Bar { Layout = new StackLayout(Orientation.Vertical), KeepsFocusPlace = true };
        var button = new Button { Text = "Pause", Height = 30 };
        bar.Add(button);
        var box = new TextBox { Height = 30 };
        Host(bar, box);
        Press(bar, button.X + 20, button.Y + 10);
        Assert.Same(button, bar.FocusedControl);
        Assert.Equal(0, bar.NativeFocusGrabsForTest);
        if (active)
            Activate(bar, NativeConstants.WA_ACTIVE);

        if (removed)
            bar.Remove(button);
        else
            button.Visible = false;
        MessageLoop.ProcessInvokeQueue();

        Assert.Same(box, bar.FocusedControl);
        Assert.Equal(grabs, bar.NativeFocusGrabsForTest);
    }
}
