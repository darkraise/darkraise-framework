namespace Darkraise.Win32UI.Core;

using Darkraise.Win32UI.Controls;

/// <summary>
/// App-wide zoom on VS Code's ladder: an integer level clamped to −8..+8 with factor 1.2^level, applied
/// through <see cref="UiZoom"/>, and the eight chords that step it. Turned on by
/// <c>ApplicationConfiguration.EnableZoom</c>; saving is <c>ZoomBootstrap</c>'s job, so nothing here
/// touches a file. UI thread only.
/// </summary>
public static class AppZoom
{
    public const int MinLevel = -8;
    public const int MaxLevel = 8;

    public static int Level { get; private set; }

    public static float Factor => MathF.Pow(1.2f, Level);

    /// <summary>The factor as a whole-percent label: "100%", "120%", "23%".</summary>
    public static string Percent => $"{Math.Round(Factor * 100)}%";

    /// <summary>Raised after <see cref="Level"/> changes, with <see cref="UiZoom"/> already at the new
    /// factor, so a subscriber reading either sees the new value.</summary>
    public static event Action? Changed;

    /// <summary>Whether the chords act. Set once at startup from <c>ApplicationConfiguration.EnableZoom</c>.</summary>
    public static bool Enabled { get; private set; }

    /// <summary>While true, the chords are not acted on. A shortcut recorder sets it, so pressing Ctrl+= to
    /// bind it records the chord instead of zooming.</summary>
    public static bool ChordsSuspended { get; set; }

    internal static void Enable(bool enabled) => Enabled = enabled;

    public static void SetLevel(int level)
    {
        int clamped = Math.Clamp(level, MinLevel, MaxLevel);
        if (clamped == Level)
            return;

        Level = clamped;
        UiZoom.SetFactor(Factor);
        Changed?.Invoke();
    }

    public static void ZoomIn() => SetLevel(Level + 1);

    public static void ZoomOut() => SetLevel(Level - 1);

    public static void Reset() => SetLevel(0);

    /// <summary>
    /// Whether a chord is one of the eight, WITHOUT acting on it, so a shortcuts page can ask which chords
    /// zoom claims without zooming the running app to find out.
    /// <para>
    /// Every one needs Ctrl and must NOT have Alt: on a great many keyboard layouts AltGr arrives as
    /// Ctrl+Alt, and Ctrl+Alt+= is an ordinary character there, not a shortcut. Shift is accepted but
    /// never required, so both Ctrl+= and Ctrl++ zoom in. Suspension and enablement are deliberately NOT
    /// considered here — a chord zoom claims is still claimed while a recorder is listening.
    /// </para>
    /// </summary>
    public static bool ClaimsChord(KeyChord chord) =>
        chord.Ctrl
        && !chord.Alt
        && chord.KeyCode
            is 0xBB // VK_OEM_PLUS — the '=' / '+' key
                or 0x6B // VK_ADD — numpad '+'
                or 0xBD // VK_OEM_MINUS
                or 0x6D // VK_SUBTRACT — numpad '-'
                or 0x30 // '0'
                or 0x60; // VK_NUMPAD0

    /// <summary>Act on one of the eight chords. <see cref="Window"/> asks this before the app's own key
    /// hook, for every key press in every window.</summary>
    public static bool HandleChord(KeyChord chord)
    {
        if (!Enabled || ChordsSuspended || !ClaimsChord(chord))
            return false;

        switch (chord.KeyCode)
        {
            case 0xBB:
            case 0x6B:
                ZoomIn();
                return true;
            case 0xBD:
            case 0x6D:
                ZoomOut();
                return true;
            default:
                Reset();
                return true;
        }
    }

    internal static void ResetForTest()
    {
        Changed = null;
        Enabled = false;
        ChordsSuspended = false;
        Level = 0;
        UiZoom.SetFactor(1f);
    }
}
