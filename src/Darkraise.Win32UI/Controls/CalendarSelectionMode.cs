namespace Darkraise.Win32UI.Controls;

/// <summary>How <see cref="Calendar"/> days are selected: a single date, a start/end range
/// (two-press pending-endpoint machine), or not at all (display/browse only).</summary>
public enum CalendarSelectionMode
{
    Single,
    Range,
    None,
}
