namespace Darkraise.Win32UI.Tests;

using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Deterministic animations-ON baseline for the whole test assembly. TransitionEngine.Start and the
/// §7 motion tokens read the live OS "Show animations" preference, so every pre-existing test that
/// expects a non-zero duration would otherwise depend on the dev/CI machine's accessibility setting.
/// Arming the seam before any test runs pins the baseline and keeps the real SPI out of the test
/// process entirely.
/// </summary>
internal static class MotionTestBaseline
{
    [ModuleInitializer]
    internal static void ArmAnimationsOnBaseline()
    {
        MotionSettings.AnimationsEnabledForTests = true;
        MotionSettings.InvalidateCacheForTests();
    }
}

/// <summary>
/// Test seam for <see cref="MotionSettings"/>, mirroring <see cref="ScrollbarFadeClock"/>: arms the
/// <c>AnimationsEnabledForTests</c> override on construction and restores the PREVIOUS override on
/// Dispose — normally the assembly-wide animations-ON baseline above, never the real SPI. Convention:
/// any test class that uses this scope to flip the seam MUST carry <c>[Collection("ThemeManager")]</c>
/// so seam mutations serialize — the assembly-wide module initializer only pins a baseline that
/// uncollected tests may read, never mutate.
/// </summary>
internal sealed class MotionSettingsScope : IDisposable
{
    private readonly bool? _previous;

    public MotionSettingsScope(bool enabled)
    {
        _previous = MotionSettings.AnimationsEnabledForTests;
        Set(enabled);
    }

    /// <summary>Set the seam and immediately drop the cache so the change takes effect on the very
    /// next read (the ergonomic default every test but one wants).</summary>
    public static void Set(bool enabled)
    {
        MotionSettings.AnimationsEnabledForTests = enabled;
        MotionSettings.InvalidateCacheForTests();
    }

    public void Dispose()
    {
        MotionSettings.AnimationsEnabledForTests = _previous;
        MotionSettings.InvalidateCacheForTests();
    }
}
