namespace Darkraise.Win32UI.Tests;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A focused TextBox holds OS focus on its native EDIT, so its WM_KEYDOWN never reaches the window's own
/// preview. These pin the EDIT path offering the same chord to the preview hooks the window path does.
/// </summary>
// UiZoom: the static app hook swallows keys, so this runs in the collection that never runs beside another.
[Collection("UiZoom")]
public class TextBoxPreviewKeyTests : IDisposable
{
    private const int VkS = 0x53;
    private const int VkControl = 0x11;
    private const int VkF5 = 0x74;
    private const char CtrlSChar = (char)0x13;

    public TextBoxPreviewKeyTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        Window.AppPreviewKeyDown = null;
        InputState.KeyDownOverrideForTest = _ => false;
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void ACtrlChordInTheEdit_ReachesTheWindowPreview_AndSwallowsItsChar()
    {
        var seen = new List<KeyChord>();
        var window = new Window();
        window.PreviewKeyDown += c =>
        {
            seen.Add(c);
            return true;
        };
        InputState.KeyDownOverrideForTest = vk => vk == VkControl;

        Assert.True(TextBox.RoutePreviewKey(window, NativeConstants.WM_KEYDOWN, VkS));
        Assert.True(TextBox.RoutePreviewKey(window, NativeConstants.WM_CHAR, CtrlSChar));
        Assert.False(TextBox.RoutePreviewKey(window, NativeConstants.WM_CHAR, CtrlSChar));
        Assert.Equal([new KeyChord(VkS, Ctrl: true, Shift: false, Alt: false)], seen);
    }

    [Fact]
    public void TheAppHook_SeesChordsFromTheEdit()
    {
        var window = new Window();
        Window.AppPreviewKeyDown = c => c.KeyCode == VkF5;

        Assert.True(TextBox.RoutePreviewKey(window, NativeConstants.WM_KEYDOWN, VkF5));
    }

    [Fact]
    public void AnUnclaimedKey_IsLeftForTheEdit_WithItsChar()
    {
        int offered = 0;
        var window = new Window();
        window.PreviewKeyDown += _ =>
        {
            offered++;
            return false;
        };

        Assert.False(TextBox.RoutePreviewKey(window, NativeConstants.WM_KEYDOWN, 'A'));
        Assert.False(TextBox.RoutePreviewKey(window, NativeConstants.WM_CHAR, 'a'));
        Assert.Equal(1, offered);
    }

    [Fact]
    public void ANewKeystroke_ClearsAStaleCharSwallow()
    {
        var window = new Window();
        bool claim = true;
        window.PreviewKeyDown += _ => claim;
        TextBox.RoutePreviewKey(window, NativeConstants.WM_KEYDOWN, VkS);

        claim = false;
        TextBox.RoutePreviewKey(window, NativeConstants.WM_KEYDOWN, 'A');

        Assert.False(TextBox.RoutePreviewKey(window, NativeConstants.WM_CHAR, 'a'));
    }

    [Fact]
    public void AKeyTheWindowForwardsToTheEdit_IsNotOfferedTwice()
    {
        int offered = 0;
        var window = new Window();
        window.PreviewKeyDown += _ =>
        {
            offered++;
            return false;
        };

        window.WithKeyDivertedToEdit(() => TextBox.RoutePreviewKey(window, NativeConstants.WM_KEYDOWN, 'A'));

        Assert.Equal(0, offered);
    }

    [Fact]
    public void AnEditWithNoWindow_LeavesEveryKeyNative()
    {
        Assert.False(TextBox.RoutePreviewKey(null, NativeConstants.WM_KEYDOWN, VkS));
        Assert.False(TextBox.RoutePreviewKey(null, NativeConstants.WM_CHAR, 's'));
    }
}
