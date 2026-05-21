namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// A single color stop in a gradient. <see cref="Position"/> is in [0, 1].
/// </summary>
public readonly record struct GradientStop(float Position, Color Color);

/// <summary>
/// Linear gradient definition. <see cref="Start"/> and <see cref="End"/> are
/// normalized [0,1] points within the painted rect — (0,0) is top-left,
/// (1,1) is bottom-right. Stops are sorted by position.
/// </summary>
public readonly record struct LinearGradient(
    (float X, float Y) Start,
    (float X, float Y) End,
    System.ReadOnlyMemory<GradientStop> Stops)
{
    /// <summary>
    /// Convenience: vertical top-to-bottom gradient between two colors.
    /// </summary>
    public static LinearGradient Vertical(Color top, Color bottom) => new(
        Start: (0.5f, 0f),
        End: (0.5f, 1f),
        Stops: new[] { new GradientStop(0f, top), new GradientStop(1f, bottom) });

    /// <summary>
    /// Convenience: 135deg diagonal gradient (top-left → bottom-right).
    /// </summary>
    public static LinearGradient Diagonal(Color start, Color end) => new(
        Start: (0f, 0f),
        End: (1f, 1f),
        Stops: new[] { new GradientStop(0f, start), new GradientStop(1f, end) });
}
