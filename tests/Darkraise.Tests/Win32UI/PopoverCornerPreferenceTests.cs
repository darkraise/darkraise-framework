namespace Darkraise.Tests.Win32UI;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// T-3.11: like <c>MenuPopupThemeTests</c>' border-colour coverage, the popover's DWM corner-rounding
/// call needs a real HWND and is invisible to this parallel suite — but <see cref="Popover.OnThemeChanged"/>
/// resolves and caches the corner preference it WOULD push (<see cref="Popover.PushedCornerPreferenceForTest"/>)
/// ahead of its <c>Handle == IntPtr.Zero</c> guard specifically so that resolution is observable without a
/// live window. These pin that: that a live Radius change while the popover is open is picked up, and that
/// it resolves from the live tokens rather than a value captured at construction. Scoped to the corner
/// preference only — Popover has no equivalent pushed-border-colour test seam to extend, so that push
/// stays MANUAL-VERIFY, same as it was before this task.
/// </summary>
[Collection("ThemeManager")]
public class PopoverCornerPreferenceTests
{
    public PopoverCornerPreferenceTests() => ThemeManager.Initialize();

    [Fact]
    public void RadiusChange_RepushesTheCornerPreferenceWhileOpen()
    {
        ThemeManager.SetRadius(Radius.Rounded);
        var popover = new Popover();
        popover.OnThemeChanged();
        int rounded = popover.PushedCornerPreferenceForTest;

        ThemeManager.SetRadius(Radius.Sharp);
        popover.OnThemeChanged();

        Assert.NotEqual(rounded, popover.PushedCornerPreferenceForTest);
        Assert.Equal(PopupChrome.CornerPreferenceFor(Radius.Sharp), popover.PushedCornerPreferenceForTest);
        Assert.Equal(IntPtr.Zero, popover.Handle); // the HWND-free seam held
    }

    [Fact]
    public void RadiusChange_ResolvesTheCornerPreferenceFromTheLiveTokens()
    {
        var popover = new Popover();

        ThemeManager.SetRadius(Radius.Subtle);
        popover.OnThemeChanged();

        Assert.Equal(PopupChrome.CornerPreferenceFor(ThemeManager.Current.RadiusAxis), popover.PushedCornerPreferenceForTest);
    }

    [Fact]
    public void ThemeChange_AlsoRepushesTheCornerPreference()
    {
        // The RESOLVED value alone can't distinguish a genuine second push from a stale first one here:
        // Radius doesn't move in this scenario, so CornerPreferenceFor(Subtle) is identical before and
        // after. This asserts on the push COUNT instead, which does distinguish them.
        ThemeManager.SetRadius(Radius.Subtle);
        var popover = new Popover();
        popover.OnThemeChanged();
        int pushesAfterFirst = popover.CornerPreferencePushCountForTest;

        // Any theme change re-runs OnThemeChanged, so the corner push must ride along even when the
        // Radius axis itself did not move.
        ThemeManager.SetTheme(AppTheme.Light);
        popover.OnThemeChanged();

        Assert.Equal(pushesAfterFirst + 1, popover.CornerPreferencePushCountForTest);
        Assert.Equal(PopupChrome.CornerPreferenceFor(Radius.Subtle), popover.PushedCornerPreferenceForTest);
    }

    // Open()'s own PushCornerPreference() call (the open-time call site, as opposed to the
    // OnThemeChanged live-reapply exercised above) is NOT covered here: Open()'s HWND-free seam
    // (HwndFreeOpenForTest / MarkOpenForTest) stubs out CreateHandleCore entirely and returns before
    // reaching PushCornerPreference(), by design (see the comment on that branch) — so that call
    // site's OWN resolution is unreachable without a live popup HWND and is MANUAL-VERIFY only.
}
