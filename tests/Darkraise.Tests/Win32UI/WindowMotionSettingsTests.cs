namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 5.3 (M-27): WM_SETTINGCHANGE refreshes <see cref="MotionSettings"/>. A bare (never-Shown)
/// <see cref="Window"/> has no HWND, so these drive <c>HandleMessage</c> directly — the constraint
/// against a real popup/window HWND in tests is about never calling <c>Show()</c>/CreateHandle, not
/// about calling the internal message handler on a handle-less instance (mirrors WindowLifetimeTests).
/// </summary>
[Collection("ThemeManager")]
public class WindowMotionSettingsTests
{
    public WindowMotionSettingsTests() => ThemeManager.Initialize();

    [Fact]
    public void WM_SETTINGCHANGE_RefreshesAStaleMotionSettingsValue()
    {
        using var scope = new MotionSettingsScope(true);
        Assert.True(MotionSettings.AnimationsEnabled); // warms the cache to true

        // Raw seam mutation (not scope.Set, which would also drop the cache) — simulates the OS
        // flipping the preference before anything has told MotionSettings to refresh.
        MotionSettings.AnimationsEnabledForTests = false;
        Assert.True(MotionSettings.AnimationsEnabled); // still stale

        var window = new Window();
        window.HandleMessage(NativeConstants.WM_SETTINGCHANGE, IntPtr.Zero, IntPtr.Zero);

        Assert.False(MotionSettings.AnimationsEnabled);
    }

    [Fact]
    public void WM_SETTINGCHANGE_RaisesChangedExactlyOnceOnAnActualFlip_NotOnARedundantBroadcast()
    {
        using var scope = new MotionSettingsScope(true);
        Assert.True(MotionSettings.AnimationsEnabled);

        int raised = 0;
        void OnChanged() => raised++;
        MotionSettings.Changed += OnChanged;
        try
        {
            MotionSettings.AnimationsEnabledForTests = false;
            var window = new Window();
            window.HandleMessage(NativeConstants.WM_SETTINGCHANGE, IntPtr.Zero, IntPtr.Zero);
            Assert.Equal(1, raised);

            // A second window receiving its own copy of the OS broadcast (or the same window
            // receiving a redundant message) must not double-fire once the value has settled.
            window.HandleMessage(NativeConstants.WM_SETTINGCHANGE, IntPtr.Zero, IntPtr.Zero);
            Assert.Equal(1, raised);
        }
        finally
        {
            MotionSettings.Changed -= OnChanged;
        }
    }
}
