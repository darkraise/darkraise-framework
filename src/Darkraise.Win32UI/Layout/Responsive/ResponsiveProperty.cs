namespace Darkraise.Win32UI.Layout.Responsive;

/// <summary>
/// Every property a responsive rule can target. An enum rather than a reflected property handle:
/// the framework is NativeAOT-compatible, so assignment dispatches through a switch.
/// </summary>
public enum ResponsiveProperty
{
    Visible,
    Width,
    Height,
    Margin,
    Padding,
    GridCols,
    GridGap,

    /// <summary>
    /// Replaces a <c>Panel</c>'s whole layout manager. Orientation flips go through here rather than
    /// through a StackOrientation property, because <see cref="StackLayout.Orientation"/> is get-only —
    /// the only way to change a stack's axis is to swap the manager.
    /// </summary>
    LayoutManager,

    /// <summary>
    /// The <c>.At(bp, ...)</c> escape hatch. Its value is a delegate, and running it IS the assignment,
    /// so it bypasses the value-diff path and fires on bucket transitions only.
    /// </summary>
    Callback,
}
