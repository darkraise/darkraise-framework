namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 5.3 (M-27): reduced motion. <see cref="MotionSettings"/> mirrors the OS "Show animations"
/// preference behind a cache + explicit <see cref="MotionSettings.Refresh"/>, exactly like
/// <see cref="ThemeManager"/> caches tokens behind an explicit rebuild. Every test here drives the
/// seam (<see cref="MotionSettingsScope"/>) — none ever reach the real SPI.
/// </summary>
[Collection("ThemeManager")]
public class MotionSettingsTests
{
    [Fact]
    public void AnimationsEnabled_ReflectsTheSeam()
    {
        using var scope = new MotionSettingsScope(true);
        Assert.True(MotionSettings.AnimationsEnabled);

        MotionSettingsScope.Set(false);
        Assert.False(MotionSettings.AnimationsEnabled);
    }

    [Fact]
    public void AnimationsEnabled_IsCached_UntilRefresh()
    {
        using var scope = new MotionSettingsScope(true);
        Assert.True(MotionSettings.AnimationsEnabled); // warms the cache to true

        // Raw seam mutation (bypassing the scope's ergonomic Set, which would also drop the cache) —
        // simulates the OS flipping the preference before the app has been told to refresh.
        MotionSettings.AnimationsEnabledForTests = false;
        Assert.True(MotionSettings.AnimationsEnabled); // still stale

        MotionSettings.Refresh();
        Assert.False(MotionSettings.AnimationsEnabled); // now picked up
    }

    [Fact]
    public void Refresh_RaisesChanged_OnlyWhenTheValueActuallyFlips()
    {
        using var scope = new MotionSettingsScope(true);
        Assert.True(MotionSettings.AnimationsEnabled);

        int raised = 0;
        void OnChanged() => raised++;
        MotionSettings.Changed += OnChanged;
        try
        {
            MotionSettings.Refresh(); // no flip — still true
            Assert.Equal(0, raised);

            MotionSettings.AnimationsEnabledForTests = false;
            MotionSettings.Refresh(); // flips true -> false
            Assert.Equal(1, raised);

            MotionSettings.Refresh(); // already false — no further flip
            Assert.Equal(1, raised);
        }
        finally
        {
            MotionSettings.Changed -= OnChanged;
        }
    }

    [Fact]
    public void Clamp_ReturnsZero_WhenReduced_AndThePassedValue_WhenNot()
    {
        using var scope = new MotionSettingsScope(true);
        Assert.Equal(250f, MotionSettings.Clamp(250f));

        MotionSettingsScope.Set(false);
        Assert.Equal(0f, MotionSettings.Clamp(250f));
    }
}
