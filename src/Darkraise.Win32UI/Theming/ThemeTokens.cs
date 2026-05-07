namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

public record ThemeTokens
{
    // Surface colors — numeric elevation scale.
    // Use the role-named tokens (SurfaceBase, SurfaceRaised, etc.) for surface
    // backgrounds. Reserve Surface1/2/3 for component-internal state (hover,
    // press, alternating rows).
    public Color Background { get; init; }
    public Color Surface1 { get; init; }
    public Color Surface2 { get; init; }
    public Color Surface3 { get; init; }

    // Role-named surface tokens.
    // - SurfaceBase: page/window background.
    // - SurfaceRaised: cards, dialogs, raised popup bodies (calendar, date picker, toast).
    // - SurfaceOverlay: floating overlays (combo dropdown, menu popup, multiselect, popover).
    // - SurfaceSunken: recessed wells (tab strips, scroll tracks, search inputs).
    // - SurfaceSidebar: navigation rails.
    // - SurfaceHeader: top/bottom chrome (toolbar, menubar, statusbar).
    public Color SurfaceBase { get; init; }
    public Color SurfaceRaised { get; init; }
    public Color SurfaceOverlay { get; init; }
    public Color SurfaceSunken { get; init; }
    public Color SurfaceSidebar { get; init; }
    public Color SurfaceHeader { get; init; }

    public Color Foreground { get; init; }
    public Color ForegroundMuted { get; init; }
    public Color ForegroundSubtle { get; init; }

    // Structural border for control outlines (inputs, popovers, cards).
    // BorderDefault is a synonym (same value) provided so renderer code can
    // express semantic intent. BorderSubtle is for low-contrast separators
    // (row dividers, chrome separator lines) that should read as "barely
    // there" against the surrounding surface.
    public Color Border { get; init; }
    public Color BorderSubtle { get; init; }
    public Color BorderDefault { get; init; }
    public Color BorderHover { get; init; }
    public Color BorderFocus { get; init; }

    // Semantic color sets
    public ColorSet Primary { get; init; } = null!;
    public ColorSet Destructive { get; init; } = null!;
    public ColorSet Success { get; init; } = null!;
    public ColorSet Warning { get; init; } = null!;

    // Radii
    public int RadiusSm { get; init; }
    public int RadiusMd { get; init; }
    public int RadiusLg { get; init; }
    public int RadiusXl { get; init; }

    // Spacing
    public int SpacingXs { get; init; }
    public int SpacingSm { get; init; }
    public int SpacingMd { get; init; }
    public int SpacingLg { get; init; }
    public int SpacingXl { get; init; }

    // Typography
    public string FontFamily { get; init; } = "Segoe UI";
    public float FontSizeSm { get; init; }
    public float FontSizeMd { get; init; }
    public float FontSizeLg { get; init; }
    public float FontSizeXl { get; init; }
    public int FontWeightNormal { get; init; }
    public int FontWeightMedium { get; init; }
    public int FontWeightBold { get; init; }

    // Control heights
    public int ControlHeight { get; init; }
    public int ControlHeightSm { get; init; }
    public int ControlHeightLg { get; init; }
}
