namespace Darkraise.Win32UI.Core;

/// <summary>
/// How far the pointer may wander after a press before the gesture counts as a drag rather than a
/// click. Windows models this as a rectangle <c>SM_CXDRAG</c> by <c>SM_CYDRAG</c> <em>centred</em>
/// on the press point, so the usable per-axis tolerance is half of each metric — the same reading
/// WinForms' <c>SystemInformation.DragSize</c> gets used with.
/// </summary>
internal static class SystemDragThreshold
{
    /// <summary>
    /// Controls receive mouse coordinates already converted to logical units by
    /// <see cref="Controls.Window"/>, and a logical unit is a pixel at 96 DPI by definition — so
    /// asking for the metric at 96 DPI yields the threshold in the units it will be compared
    /// against, with no further scaling. Reading the plain <c>GetSystemMetrics</c> instead would
    /// return whatever DPI the process's awareness context resolves to, which is not the space
    /// these numbers live in.
    /// </summary>
    private const uint LogicalDpi = 96;

    private static readonly int _x = HalfOf(NativeConstants.SM_CXDRAG);

    private static readonly int _y = HalfOf(NativeConstants.SM_CYDRAG);

    /// <summary>Horizontal tolerance in logical units. Typically 2.</summary>
    internal static int X => _x;

    /// <summary>Vertical tolerance in logical units. Typically 2.</summary>
    internal static int Y => _y;

    /// <summary>Whether a press-to-pointer delta has left the tolerance rectangle.</summary>
    internal static bool Exceeds(int dx, int dy) => Exceeds(dx, dy, X, Y);

    /// <summary>
    /// The same test against caller-supplied bounds, so a control that lets a test pin its
    /// threshold still compares the same way the system-valued callers do.
    /// </summary>
    internal static bool Exceeds(int dx, int dy, int toleranceX, int toleranceY) =>
        Math.Abs(dx) > toleranceX || Math.Abs(dy) > toleranceY;

    private static int HalfOf(int metric)
    {
        int value = NativeMethods.GetSystemMetricsForDpi(metric, LogicalDpi);

        // GetSystemMetricsForDpi answers 0 when it cannot resolve the metric; the un-scaled call
        // is the documented fallback and still beats inventing a number.
        if (value <= 0)
            value = NativeMethods.GetSystemMetrics(metric);

        // A zero tolerance would make the faintest jitter a drag, which is the whole thing this
        // guards against.
        return Math.Max(1, value / 2);
    }
}
