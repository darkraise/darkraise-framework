namespace Darkraise.Win32UI.Tests;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Alt+letter arrives as WM_SYSKEYDOWN, which never passed through the preview hooks, so an app chord such
/// as Alt+C could not be bound. These pin the rule both arrival paths share.
/// </summary>
// UiZoom: the static app hook swallows keys, so this runs in the collection that never runs beside another.
[Collection("UiZoom")]
public class SystemChordTests : IDisposable
{
    private const int VkC = 0x43;
    private static readonly IntPtr AltContext = new(1 << 29);

    public SystemChordTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        Window.AppPreviewKeyDown = null;
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void AltLetter_IsOfferedToTheAppHook_AsAnAltChord()
    {
        var seen = new List<KeyChord>();
        var window = new Window();
        Window.AppPreviewKeyDown = c =>
        {
            seen.Add(c);
            return true;
        };

        Assert.True(window.DispatchSystemChord(VkC, ctrl: false, shift: false, alt: true));
        Assert.Equal([new KeyChord(VkC, Ctrl: false, Shift: false, Alt: true)], seen);
    }

    [Fact]
    public void AClaimedChord_SwallowsExactlyOneSysChar()
    {
        var window = new Window();
        Window.AppPreviewKeyDown = _ => true;

        window.DispatchSystemChord(VkC, ctrl: false, shift: false, alt: true);

        Assert.True(window.SwallowSysChar());
        Assert.False(window.SwallowSysChar());
    }

    [Fact]
    public void AnUnclaimedChord_LeavesTheSysCharAlone()
    {
        var window = new Window();
        Window.AppPreviewKeyDown = _ => false;

        Assert.False(window.DispatchSystemChord(VkC, ctrl: false, shift: false, alt: true));
        Assert.False(window.SwallowSysChar());
    }

    [Fact]
    public void ANewKeystroke_ClearsAStaleSwallow()
    {
        var window = new Window();
        bool claim = true;
        Window.AppPreviewKeyDown = _ => claim;
        window.DispatchSystemChord(VkC, ctrl: false, shift: false, alt: true);

        claim = false;
        window.DispatchSystemChord(VkC, ctrl: false, shift: false, alt: true);

        Assert.False(window.SwallowSysChar());
    }

    [Theory]
    [InlineData(0x12, true)] // Alt itself
    [InlineData(0x79, true)] // F10
    [InlineData(0x79, false)]
    [InlineData(VkC, false)]
    public void AltItself_F10_AndKeysWithoutAlt_AreNeverOffered(int keyCode, bool alt)
    {
        bool offered = false;
        var window = new Window();
        Window.AppPreviewKeyDown = _ => offered = true;

        Assert.False(window.DispatchSystemChord(keyCode, ctrl: false, shift: false, alt: alt));
        Assert.False(offered);
    }

    [Fact]
    public void TheWmSysKeyDownContextCode_CarriesAlt()
    {
        Assert.True(Window.AltContext(AltContext));
        Assert.False(Window.AltContext(IntPtr.Zero));
    }

    [Fact]
    public void TheTextBoxEditPath_OffersAltLetter_AndSwallowsItsSysChar()
    {
        var seen = new List<KeyChord>();
        var window = new Window();
        window.SetInputRouterForTest(new InputRouter(window));
        Window.AppPreviewKeyDown = c =>
        {
            seen.Add(c);
            return true;
        };

        Assert.True(TextBox.RouteSystemKey(window, NativeConstants.WM_SYSKEYDOWN, VkC, AltContext));
        Assert.True(TextBox.RouteSystemKey(window, NativeConstants.WM_SYSCHAR, 'c', AltContext));
        Assert.False(TextBox.RouteSystemKey(window, NativeConstants.WM_SYSCHAR, 'c', AltContext));
        Assert.Equal([new KeyChord(VkC, Ctrl: false, Shift: false, Alt: true)], seen);
    }

    [Fact]
    public void TheTextBoxEditPath_LeavesAnUnclaimedAltLetterNative()
    {
        var window = new Window();
        window.SetInputRouterForTest(new InputRouter(window));
        Window.AppPreviewKeyDown = _ => false;

        Assert.False(TextBox.RouteSystemKey(window, NativeConstants.WM_SYSKEYDOWN, VkC, AltContext));
        Assert.False(TextBox.RouteSystemKey(window, NativeConstants.WM_SYSCHAR, 'c', AltContext));
    }
}
