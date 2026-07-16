namespace Darkraise.Win32UIGuiVerify;

/// <summary>Assertion failure raised by a check. Carries only a message — the runner prints it.</summary>
internal sealed class GuiCheckFailedException(string message) : Exception(message);

/// <summary>Minimal assertions. No xUnit here — this is a console app, not a test project.</summary>
internal static class Verify
{
    public static void That(bool condition, string message)
    {
        if (!condition)
            throw new GuiCheckFailedException(message);
    }

    /// <summary>Assert two colours are within <paramref name="tolerance"/> per channel.</summary>
    public static void ColorNear(ScreenColor actual, ScreenColor expected, int tolerance, string what)
    {
        int d = actual.MaxChannelDelta(expected);
        That(d <= tolerance, $"{what}: expected ≈{expected} (±{tolerance}/channel), got {actual} — max channel delta {d}");
    }

    /// <summary>
    /// Assert <paramref name="actual"/> sits strictly nearer <paramref name="expected"/> than
    /// <paramref name="other"/>. Preferred over an absolute threshold when the two candidate colours
    /// may be close together: the dark theme's SurfaceOverlay and Background are only 18/channel
    /// apart, so any fixed "must differ by N" bound is either vacuous or wrong.
    /// </summary>
    public static void Nearer(ScreenColor actual, ScreenColor expected, ScreenColor other, string what)
    {
        int de = actual.MaxChannelDelta(expected);
        int doth = actual.MaxChannelDelta(other);
        That(de < doth, $"{what}: sample {actual} is nearer {other} (delta {doth}) than {expected} (delta {de})");
    }

    /// <summary>
    /// Guard against a vacuous check: two reference colours a check discriminates between must be
    /// further apart than twice the tolerance it compares them at, or "is A, not B" proves nothing.
    /// </summary>
    public static void Discriminable(ScreenColor a, ScreenColor b, int tolerance, string what)
    {
        int d = a.MaxChannelDelta(b);
        That(
            d > 2 * tolerance,
            $"{what}: reference colours {a} and {b} are only {d}/channel apart, which is not more than 2×tolerance "
                + $"({2 * tolerance}) — this check cannot tell them apart and would pass vacuously."
        );
    }
}
