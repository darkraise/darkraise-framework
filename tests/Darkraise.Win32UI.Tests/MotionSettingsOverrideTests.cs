namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MotionSettingsOverrideTests
{
    [Fact]
    public void Override_IsIgnoredWhileTheTestSeamIsSet()
    {
        var seam = MotionSettings.AnimationsEnabledForTests;
        int raised = 0;
        void OnChanged() => raised++;
        MotionSettings.Changed += OnChanged;
        try
        {
            Assert.True(seam);

            MotionSettings.Override = false;

            Assert.True(MotionSettings.AnimationsEnabled);
            Assert.Equal(0, raised);
        }
        finally
        {
            MotionSettings.Changed -= OnChanged;
            Restore(seam);
        }
    }

    [Fact]
    public void Override_BeatsTheSystemSetting()
    {
        bool system = ReadSystemSetting();
        var seam = MotionSettings.AnimationsEnabledForTests;
        int raised = 0;
        void OnChanged() => raised++;
        try
        {
            MotionSettings.AnimationsEnabledForTests = null;
            MotionSettings.InvalidateCacheForTests();
            MotionSettings.Changed += OnChanged;

            MotionSettings.Override = !system;
            Assert.Equal(!system, MotionSettings.AnimationsEnabled);
            Assert.Equal(1, raised);

            MotionSettings.Override = !system;
            Assert.Equal(1, raised);

            MotionSettings.Override = null;
            Assert.Equal(system, MotionSettings.AnimationsEnabled);
            Assert.Equal(2, raised);

            MotionSettings.Override = system;
            Assert.Equal(system, MotionSettings.AnimationsEnabled);
            Assert.Equal(2, raised);
        }
        finally
        {
            MotionSettings.Changed -= OnChanged;
            Restore(seam);
        }
    }

    [Fact]
    public void Refresh_RaisesNothingUnderAnOverride_AndStillUpdatesTheCache()
    {
        bool system = ReadSystemSetting();
        var seam = MotionSettings.AnimationsEnabledForTests;
        int raised = 0;
        void OnChanged() => raised++;
        try
        {
            MotionSettings.AnimationsEnabledForTests = !system;
            MotionSettings.InvalidateCacheForTests();
            Assert.Equal(!system, MotionSettings.AnimationsEnabled);
            MotionSettings.AnimationsEnabledForTests = null;
            MotionSettings.Override = true;
            MotionSettings.Changed += OnChanged;

            MotionSettings.Refresh();

            Assert.Equal(0, raised);
            Assert.True(MotionSettings.AnimationsEnabled);

            MotionSettings.Override = null;
            Assert.Equal(system, MotionSettings.AnimationsEnabled);
        }
        finally
        {
            MotionSettings.Changed -= OnChanged;
            Restore(seam);
        }
    }

    private static bool ReadSystemSetting()
    {
        int enabled = 0;
        NativeMethods.SystemParametersInfo(NativeConstants.SPI_GETCLIENTAREAANIMATION, 0, ref enabled, 0);
        return enabled != 0;
    }

    // The seam goes back first: with it set, clearing the override reads no system value and raises nothing.
    private static void Restore(bool? seam)
    {
        MotionSettings.AnimationsEnabledForTests = seam;
        MotionSettings.Override = null;
        MotionSettings.InvalidateCacheForTests();
    }
}
