namespace Darkraise.Win32UI.Theming;

/// <summary>
/// The type ramp (design-system.md §4). <see cref="Sm"/>/<see cref="Md"/>/<see cref="Lg"/>/<see cref="Xl"/> are
/// legacy aliases kept for existing call sites — <see cref="Darkraise.Win32UI.Controls.Control.ResolveFontSize"/>
/// resolves them to the same token as their matching step (Small/Body/Title/Heading respectively). New call sites
/// should reach for a step member directly.
/// </summary>
public enum FontSize
{
    Sm,
    Md,
    Lg,
    Xl,

    /// <summary>11px / 400 — timestamps, axis ticks, dense-grid metadata.</summary>
    Caption,

    /// <summary>12px / 400 — secondary UI text, badges, table headers (at 600).</summary>
    Small,

    /// <summary>13px / 400 — default for all controls and content.</summary>
    Body,

    /// <summary>14px / 600 — field labels in forms, list titles.</summary>
    Emphasis,

    /// <summary>16px / 600 — card titles, dialog titles, section headings.</summary>
    Title,

    /// <summary>20px / 600 — page titles.</summary>
    Heading,

    /// <summary>28px / 700 — stats, empty-state numerals. Pairs exclusively with <see cref="ThemeTokens.FontWeightDisplay"/>.</summary>
    Display,
}
