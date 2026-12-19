namespace Darkraise.Win32UI.Theming;

/// <summary>
/// The hue of <see cref="ThemeTokens.SelectionFill"/>, the selected row's fill in lists, trees, grids and menus.
/// <see cref="Accent"/> tints it with the accent; <see cref="Neutral"/> greys it from the surface's foreground, a
/// step above the hover fill. Text selection (<see cref="ThemeTokens.TextSelectionFill"/>) keeps the accent either way.
/// </summary>
public enum SelectionTint
{
    Accent,
    Neutral,
}
