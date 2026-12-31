namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

public record SurfaceTokens
{
    // Raw elevation scale per palette + mode. Background is the page/SurfaceBase step;
    // Surface1/2/3 are the component-internal state steps (hover, press, stripes).
    public Color Background { get; init; }
    public Color Surface1 { get; init; }
    public Color Surface2 { get; init; }
    public Color Surface3 { get; init; }
    public Color Foreground { get; init; }
    public Color ForegroundMuted { get; init; }
    public Color ForegroundSubtle { get; init; }
    public Color Border { get; init; }
    public Color BorderHover { get; init; }

    // Authored per-role surface steps (design-system.md §3.1). A palette that authors these pins the
    // raise ladder exactly (the default Neutral palette does); a palette that leaves a role null (the
    // HSL-built palettes and caller-supplied Custom tokens) has it derived from the raw scale above by
    // SurfaceStyles. Authoring per-role steps — rather than reusing Surface1/2/3 — is what keeps
    // sunken/sidebar recessed BELOW base in dark and gives cards/overlays their own tonal step.
    public Color? SurfaceSunken { get; init; }
    public Color? SurfaceSidebar { get; init; }
    public Color? SurfaceHeader { get; init; }
    public Color? SurfaceRaised { get; init; }
    public Color? SurfaceOverlay { get; init; }

    /// <summary>Authored low-contrast separator (§3.3). Null → derived from Background + Border by SurfaceStyles.</summary>
    public Color? BorderSubtle { get; init; }

    /// <summary>Authored input outline for <see cref="ControlBorderContrast.High"/>, at least 3:1 against the page, card,
    /// well and overlay surfaces. Null → <see cref="Border"/> mixed toward <see cref="Foreground"/> by SurfaceStyles until
    /// it holds. An authored value under the floor is mixed on from there.</summary>
    public Color? ControlBorder { get; init; }

    /// <summary>Authored hovered input outline for <see cref="ControlBorderContrast.High"/>, at least 4:1. Null → derived
    /// as <see cref="ControlBorder"/> is, so a surface that authors a <see cref="ControlBorder"/> past 4:1 authors this
    /// one too.</summary>
    public Color? ControlBorderHover { get; init; }
}
