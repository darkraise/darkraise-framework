namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Classifies an <see cref="Control.InvalidateBoxStyle"/> call so it can resolve the design-system §7
/// tempo for that specific state change, instead of every box-style fade running at one flat duration.
/// </summary>
public enum StateChangeKind
{
    /// <summary>Pointer entered — §7's 90ms hover-in tempo.</summary>
    HoverIn,

    /// <summary>Pointer left — §7's 140ms hover-out tempo, slower than hover-in so it absorbs transient passes.</summary>
    HoverOut,

    /// <summary>Pressed down — §7's instant (0ms) tempo; the pressed fill must land on the same frame as the click.</summary>
    PressIn,

    /// <summary>Released or cancelled — §7's 90ms tempo.</summary>
    PressOut,

    /// <summary>
    /// §7's 150ms "state" tempo (check marks, switch thumb, toggle fills). Also the default for any
    /// box-style change with no more specific cause.
    /// </summary>
    Toggle,
}
