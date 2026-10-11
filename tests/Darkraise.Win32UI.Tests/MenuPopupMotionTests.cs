namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 5.2a (ON-8 slice): MenuPopup gains the same WM_TIMER-driven Pop entrance/exit mechanism
/// Popover uses (§7 180ms open / 108ms close — the derived 60%-rule value the plan's rounded
/// "~110" resolves to), for visual parity with DropdownMenu. The live WM_TIMER-driven animation
/// itself needs a real popup HWND to observe frame-by-frame and is NOT headless-testable — this
/// suite pins the duration values and confirms the HWND-free test seams (used by every other menu
/// test in this project) stay synchronous/non-animating, per the task's non-regression constraint.
/// </summary>
[Collection("ThemeManager")]
public class MenuPopupMotionTests
{
    public MenuPopupMotionTests() => ThemeManager.Initialize();

    private static MenuItem Leaf(string text) => new() { Text = text };

    private static MenuPopup NewPopup(List<MenuItem> items, System.Action? onDismiss = null) => new(items, onDismiss);

    [Fact]
    public void EnterDuration_MatchesMotionOpenToken()
    {
        var popup = NewPopup([Leaf("A")]);
        var tokens = ThemeManager.Current;
        Assert.Equal(ThemeTokens.MotionOpenMs, popup.EnterDurationMsForTest);
    }

    [Fact]
    public void ExitDuration_MatchesMotionOpenTimesExitFactor()
    {
        var popup = NewPopup([Leaf("A")]);
        var tokens = ThemeManager.Current;
        Assert.Equal(ThemeTokens.MotionOpenMs * ThemeTokens.MotionExitFactor, popup.ExitDurationMsForTest);
    }

    [Fact]
    public void HwndFree_CloseAll_TearsDownSynchronously_NoAnimation()
    {
        // Never Show()'d — Handle stays Zero, mirroring every other headless menu test in this
        // suite (a real popup HWND crashes the parallel test host). CloseAll() must not try to
        // start a timer or defer teardown on this path.
        var popup = NewPopup([Leaf("A")]);

        popup.CloseAll();

        Assert.False(popup.IsAnimatingForTest);
        Assert.Equal(IntPtr.Zero, popup.Handle);

        // Idempotent: a second close (mirrors onDismiss->CloseAll happening twice in some call
        // chains) must not throw.
        popup.CloseAll();
    }

    [Fact]
    public void HwndFree_SubmenuChain_ClosesSynchronously_DeepestFirst_SemanticsUnchanged()
    {
        var root = NewPopup([Leaf("A")]);
        var sub = NewPopup([Leaf("Sub1")]);
        root.AttachSubmenuForTest(sub);

        root.CloseAll();

        Assert.Null(root.SubPopupForTest);
        Assert.False(root.IsAnimatingForTest);
        Assert.False(sub.IsAnimatingForTest);
    }
}
