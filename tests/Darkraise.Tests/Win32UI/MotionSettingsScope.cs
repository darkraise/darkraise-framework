namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Theming;

/// <summary>
/// Test seam for <see cref="MotionSettings"/>, mirroring <see cref="ScrollbarFadeClock"/>: arms the
/// <c>AnimationsEnabledForTests</c> override on construction and restores it to null on Dispose. Real
/// production code never touches the seam, so no test using this helper ever reaches the real SPI.
/// </summary>
internal sealed class MotionSettingsScope : IDisposable
{
    public MotionSettingsScope(bool enabled) => Set(enabled);

    /// <summary>Set the seam and immediately drop the cache so the change takes effect on the very
    /// next read (the ergonomic default every test but one wants).</summary>
    public void Set(bool enabled)
    {
        MotionSettings.AnimationsEnabledForTests = enabled;
        MotionSettings.InvalidateCacheForTests();
    }

    public void Dispose()
    {
        MotionSettings.AnimationsEnabledForTests = null;
        MotionSettings.InvalidateCacheForTests();
    }
}
