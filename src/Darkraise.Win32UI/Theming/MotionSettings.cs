namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Core;

/// <summary>
/// Reduced-motion (M-27, design-system.md:299-300): mirrors the OS "Show animations" preference
/// (<c>SPI_GETCLIENTAREAANIMATION</c>) so every §7 duration can snap to 0 when the user has turned
/// system animations off. Shaped like <see cref="ThemeManager"/> — a static, process-wide cache with
/// an explicit refresh entry point rather than a live subscription per reader.
/// </summary>
public static class MotionSettings
{
    private static bool? _animationsEnabled;
    private static bool? _override;

    /// <summary>Test seam: when set, stands in for the OS read everywhere <see cref="AnimationsEnabled"/>
    /// or <see cref="Refresh"/> would otherwise call the real SPI. Always null in production.</summary>
    internal static bool? AnimationsEnabledForTests { get; set; }

    /// <summary>Whether animations run: <see cref="Override"/> when it is set, otherwise the OS preference,
    /// read lazily on first access and cached until <see cref="Refresh"/> runs — cheap to read from every
    /// §7 duration's hot path.</summary>
    public static bool AnimationsEnabled => ActiveOverride ?? (_animationsEnabled ??= ReadFromOs());

    /// <summary>
    /// Replaces the system setting for this process. <c>null</c>, the default, follows the system's
    /// "Show animations" setting; a value is what <see cref="AnimationsEnabled"/> returns instead, whatever
    /// the system says. It exists so that a run on a machine with animations switched off (a Windows Server
    /// runner) does the same work as a desktop. Setting it raises <see cref="Changed"/> when
    /// <see cref="AnimationsEnabled"/> changes.
    /// </summary>
    public static bool? Override
    {
        get => _override;
        set
        {
            bool previous = AnimationsEnabled;
            _override = value;
            if (previous != AnimationsEnabled)
                Changed?.Invoke();
        }
    }

    /// <summary>Raised when <see cref="AnimationsEnabled"/> actually flips: by <see cref="Refresh"/> and by
    /// setting <see cref="Override"/>.</summary>
    public static event Action? Changed;

    /// <summary>Re-read the OS preference. Raises <see cref="Changed"/> only when
    /// <see cref="AnimationsEnabled"/> actually flipped since the last read, which it never does under an
    /// <see cref="Override"/> — call from <c>WM_SETTINGCHANGE</c>.</summary>
    public static void Refresh()
    {
        bool next = ReadFromOs();
        bool previous = ActiveOverride ?? _animationsEnabled ?? next;
        _animationsEnabled = next;
        if (previous != (ActiveOverride ?? next))
            Changed?.Invoke();
    }

    // The test assembly pins the seam for every test, so the seam wins: an override one test sets never
    // changes what the others read.
    private static bool? ActiveOverride => AnimationsEnabledForTests is null ? _override : null;

    private static bool ReadFromOs()
    {
        if (AnimationsEnabledForTests is { } test)
            return test;
        int enabled = 0;
        NativeMethods.SystemParametersInfo(NativeConstants.SPI_GETCLIENTAREAANIMATION, 0, ref enabled, 0);
        return enabled != 0;
    }

    /// <summary>Test seam companion: drop the cached value so the next <see cref="AnimationsEnabled"/>
    /// read (or <see cref="Refresh"/> call) re-resolves through <see cref="AnimationsEnabledForTests"/>
    /// immediately instead of returning a value cached before the test armed the seam.</summary>
    internal static void InvalidateCacheForTests() => _animationsEnabled = null;

    /// <summary>Zero a §7-scale duration (ms) when OS animations are disabled; unchanged otherwise. The
    /// shared read-point clamp for every non-token duration literal — the token properties themselves
    /// clamp directly in <see cref="ThemeTokens"/>.</summary>
    public static float Clamp(float durationMs) => AnimationsEnabled ? durationMs : 0f;
}
