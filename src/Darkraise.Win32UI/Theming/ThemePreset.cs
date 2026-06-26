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
    /// Windows 11 Fluent material: low-chroma surfaces, soft elevation and borders, with real Mica
    /// on the window frame where the OS supports it (Windows 11+) and an emulated material elsewhere.
    /// </summary>
    Fluent,
}
