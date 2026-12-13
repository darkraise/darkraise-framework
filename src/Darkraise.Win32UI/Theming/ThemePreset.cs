namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Visual preset — a coordinated bundle of surface treatment, typography,
/// corner language and elevation/glow recipes. Mirrors the darkraise-ui web
/// template's preset axis (<c>data-preset</c>).
/// </summary>
public enum ThemePreset
{
    /// <summary>Clean, flat surfaces with soft neutral shadows. The baseline look.</summary>
    Default,

    /// <summary>
    /// Fork-style flat look: no shadows, subtle corners, type two pixels larger at every step, and list rows
    /// sized from the cell. The Radius axis has no effect under Flat, because its radius override wins.
    /// </summary>
    Flat,

    /// <summary>Windows-inspired surfaces, field indicators and system colorization by default.</summary>
    Windows,
}
