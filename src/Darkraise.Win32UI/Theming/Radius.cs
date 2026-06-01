namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Border-radius axis. Mirrors the web template's <c>data-radius</c> axis:
/// <see cref="Sharp"/> = 0, <see cref="Subtle"/> = 4px, <see cref="Rounded"/>
/// = 8px (today's default), <see cref="Pill"/> = 16px globally with buttons
/// going fully pill-shaped (9999) so they read as capsules without making
/// cards circular.
/// </summary>
public enum Radius
{
    Sharp,
    Subtle,
    Rounded,
    Pill,
}
