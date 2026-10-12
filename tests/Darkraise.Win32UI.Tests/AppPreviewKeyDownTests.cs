namespace Darkraise.Win32UI.Tests;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The application-wide key preview every window consults before its own <c>PreviewKeyDown</c>.
/// It exists because an app chord must reach windows the app never constructs — the internal hosts
/// behind the themed dialogs — and because a multicast event lets subscription order disarm a
/// handler.
/// </summary>
// UiZoom, not ThemeManager: this class and WindowZoomChordTests set a static hook that swallows keys,
// so they run in the one collection that never runs beside another.
[Collection("UiZoom")]
public class AppPreviewKeyDownTests : IDisposable
{
    public AppPreviewKeyDownTests() => ThemeManager.Initialize();

    // Process-wide static state: a leaked handler would claim keys in every later test.
    public void Dispose()
    {
        Window.AppPreviewKeyDown = null;
        GC.SuppressFinalize(this);
    }

    private static readonly KeyChord Chord = new(0x50, Ctrl: true, Shift: true, Alt: false);

    [Fact]
    public void AppHook_RunsBeforeTheWindowsOwnPreview()
    {
        var order = new List<string>();
        var window = new Window();
        Window.AppPreviewKeyDown = _ =>
        {
            order.Add("app");
            return false;
        };
        window.PreviewKeyDown += _ =>
        {
            order.Add("window");
            return false;
        };

        bool claimed = window.DispatchPreviewChord(Chord);

        Assert.False(claimed);
        Assert.Equal(["app", "window"], order);
    }

    [Fact]
    public void AppHook_ClaimingTheChord_SwallowsItAndSkipsTheWindow()
    {
        bool windowSaw = false;
        var window = new Window();
        Window.AppPreviewKeyDown = _ => true;
        window.PreviewKeyDown += _ =>
        {
            windowSaw = true;
            return false;
        };

        Assert.True(window.DispatchPreviewChord(Chord));
        Assert.False(windowSaw);
    }

    [Fact]
    public void WithoutAnAppHook_TheWindowsOwnPreviewStillDecides()
    {
        var window = new Window();
        window.PreviewKeyDown += _ => true;

        Assert.True(window.DispatchPreviewChord(Chord));
    }

    [Fact]
    public void WithNoHandlersAtAll_NothingIsClaimed()
    {
        var window = new Window();

        Assert.False(window.DispatchPreviewChord(Chord));
    }

    [Fact]
    public void TheHookSeesTheChordItWasGiven()
    {
        KeyChord seen = default;
        var window = new Window();
        Window.AppPreviewKeyDown = c =>
        {
            seen = c;
            return true;
        };

        window.DispatchPreviewChord(Chord);

        Assert.Equal(Chord, seen);
    }
}
