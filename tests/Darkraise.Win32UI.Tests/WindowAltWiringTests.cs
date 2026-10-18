namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The window-proc half of Alt-on-release: which messages arm, enter and disarm. The router's own state
/// machine is covered by <see cref="AltMenuModeTests"/>; these drive the real message switch.
/// </summary>
[Collection("ThemeManager")]
public class WindowAltWiringTests
{
    public WindowAltWiringTests() => ThemeManager.Initialize();

    private const long AltDown = 0x20380001L;
    private const long AltUp = 0xC0380001L;
    private static readonly IntPtr VkMenu = (IntPtr)0x12;

    private sealed class Recorder : Control
    {
        public readonly List<int> KeyUps = [];

        public Recorder() => Focusable = true;

        internal override bool YieldsPreviewChords => true;

        protected internal override void OnKeyUp(int keyCode) => KeyUps.Add(keyCode);
    }

    private static (Window Window, InputRouter Router) Wire()
    {
        var window = new Window { Width = 800, Height = 600 };
        var menu = new Menu { Width = 400, Height = 32 };
        var top = new MenuItem { Text = "File" };
        top.Children.Add(new MenuItem { Text = "Item" });
        menu.Items.Add(top);
        window.Add(menu);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    [Fact]
    public void SysKeyDown_ArmsWithoutEntering()
    {
        var (window, router) = Wire();

        var result = window.HandleMessageForTest(NativeConstants.WM_SYSKEYDOWN, VkMenu, (nint)AltDown);

        Assert.Equal(IntPtr.Zero, result);
        Assert.True(router.IsAltArmedForTest);
        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void SysKeyUp_EntersMenuBar()
    {
        var (window, router) = Wire();
        window.HandleMessageForTest(NativeConstants.WM_SYSKEYDOWN, VkMenu, (nint)AltDown);

        var result = window.HandleMessageForTest(NativeConstants.WM_SYSKEYUP, VkMenu, unchecked((nint)AltUp));

        Assert.Equal(IntPtr.Zero, result);
        Assert.True(router.IsMenuBarActive);
    }

    [Fact]
    public void PlainKeyUp_AlsoEntersMenuBar()
    {
        var (window, router) = Wire();
        window.HandleMessageForTest(NativeConstants.WM_SYSKEYDOWN, VkMenu, (nint)AltDown);

        var result = window.HandleMessageForTest(NativeConstants.WM_KEYUP, VkMenu, unchecked((nint)AltUp));

        Assert.Equal(IntPtr.Zero, result);
        Assert.True(router.IsMenuBarActive);
    }

    [Fact]
    public void KeyUpWithoutAPress_DoesNotEnter()
    {
        var (window, router) = Wire();

        window.HandleMessageForTest(NativeConstants.WM_SYSKEYUP, VkMenu, unchecked((nint)AltUp));

        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void Deactivation_DisarmsAPendingAlt()
    {
        var (window, router) = Wire();
        window.HandleMessageForTest(NativeConstants.WM_SYSKEYDOWN, VkMenu, (nint)AltDown);

        window.HandleMessageForTest(NativeConstants.WM_ACTIVATE, (IntPtr)NativeConstants.WA_INACTIVE, IntPtr.Zero);

        Assert.False(router.IsAltArmedForTest);
        window.HandleMessageForTest(NativeConstants.WM_SYSKEYUP, VkMenu, unchecked((nint)AltUp));
        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void RepeatedSysKeyDown_IsIgnoredButStaysConsumed()
    {
        var (window, router) = Wire();
        window.HandleMessageForTest(NativeConstants.WM_SYSKEYDOWN, VkMenu, (nint)AltDown);

        var result = window.HandleMessageForTest(NativeConstants.WM_SYSKEYDOWN, VkMenu, (nint)0x60380001L);

        Assert.Equal(IntPtr.Zero, result);
        Assert.True(router.IsAltArmedForTest);
        Assert.False(router.IsMenuBarActive);
    }

    [Theory]
    [InlineData(NativeConstants.WM_SYSKEYUP)]
    [InlineData(NativeConstants.WM_KEYUP)]
    public void ARecordingControlTakesTheAltRelease_AndTheMenuBarStaysShut(uint message)
    {
        var (window, router) = Wire();
        var recorder = new Recorder();
        window.Add(recorder);
        router.SetFocus(recorder);
        router.HandleSystemKeyDown(0x12, isRepeat: false, ctrlHeld: false);
        Assert.True(router.IsAltArmedForTest);

        var result = window.HandleMessageForTest(message, VkMenu, unchecked((nint)AltUp));

        Assert.Equal(IntPtr.Zero, result);
        Assert.False(router.IsAltArmedForTest);
        Assert.False(router.IsMenuBarActive);
        Assert.Equal([0x12], recorder.KeyUps);
    }
}
