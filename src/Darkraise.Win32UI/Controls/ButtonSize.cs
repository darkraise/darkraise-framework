namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The Button size ramp (actions.md §Button "Variants &amp; sizes"). <see cref="Md"/> is the default and
/// reproduces the framework's pre-ramp Button behavior exactly.
/// </summary>
public enum ButtonSize
{
    /// <summary>Height <c>CellSm</c> (24), Small 12px label.</summary>
    Sm,

    /// <summary>Height <c>Cell</c> (32) — default. Body 13px label.</summary>
    Md,

    /// <summary>Height <c>CellLg</c> (40), Emphasis 14px label.</summary>
    Lg,
}
