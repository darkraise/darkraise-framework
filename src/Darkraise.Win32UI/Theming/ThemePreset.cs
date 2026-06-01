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

    /// <summary>Frosted translucent surfaces over a tinted gradient canvas.</summary>
    Glass,

    /// <summary>Dark HUD aesthetic: sharp corners, mono type, primary-color edge glow.</summary>
    SciFi,
}
