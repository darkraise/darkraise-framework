namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The tooltip of a control that points one tip at its parts (a row, a trimmed message). It closes without the leave
/// fade: a tooltip opened again while its window fades out would reuse that window, at the previous part's place and
/// width.
/// </summary>
internal sealed class UnfadedTooltip : Tooltip
{
    protected override bool AnimateTransitions => false;

    /// <summary>Closes the tip, or stops its dwell, and leaves it attached: it waits for its next hover.</summary>
    internal void Dismiss() => Close();
}
