namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Zoom's place in a window's key preview: ahead of the app hook, so an app that turns zoom on keeps
/// <see cref="Window.AppPreviewKeyDown"/> for itself.
/// </summary>
[Collection("UiZoom")]
public sealed class WindowZoomChordTests : IDisposable
{
    private static readonly KeyChord ZoomInChord = KeyChord.Parse("Ctrl+=");

    private bool _appSaw;

    public WindowZoomChordTests()
    {
        ThemeManager.Initialize();
        AppZoom.ResetForTest();
        Window.AppPreviewKeyDown = _ =>
        {
            _appSaw = true;
            return false;
        };
    }

    public void Dispose()
    {
        Window.AppPreviewKeyDown = null;
        AppZoom.ResetForTest();
    }

    [Fact]
    public void Enabled_ZoomChordIsClaimedBeforeTheAppHook()
    {
        AppZoom.Enable(true);
        var window = new Window();

        Assert.True(window.DispatchPreviewChord(ZoomInChord));
        Assert.False(_appSaw);
        Assert.Equal(1, AppZoom.Level);
    }

    [Fact]
    public void Enabled_OtherChordsStillReachTheAppHook()
    {
        AppZoom.Enable(true);
        var window = new Window();

        Assert.False(window.DispatchPreviewChord(KeyChord.Parse("Ctrl+Shift+P")));
        Assert.True(_appSaw);
    }

    [Fact]
    public void NotEnabled_ZoomChordReachesTheAppHook()
    {
        var window = new Window();

        Assert.False(window.DispatchPreviewChord(ZoomInChord));
        Assert.True(_appSaw);
        Assert.Equal(0, AppZoom.Level);
    }

    [Fact]
    public void Suspended_ZoomChordReachesTheAppHook()
    {
        AppZoom.Enable(true);
        AppZoom.ChordsSuspended = true;
        var window = new Window();

        Assert.False(window.DispatchPreviewChord(ZoomInChord));
        Assert.True(_appSaw);
        Assert.Equal(0, AppZoom.Level);
    }

    [Fact]
    public void Enabled_WithNoHooksAtAll_StillZooms()
    {
        Window.AppPreviewKeyDown = null;
        AppZoom.Enable(true);
        var window = new Window();

        Assert.True(window.DispatchPreviewChord(ZoomInChord));
        Assert.Equal(1, AppZoom.Level);
    }
}
