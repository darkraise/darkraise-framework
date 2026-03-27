namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

public record ThemeTokens
{
    // Surface colors
    public Color Background { get; init; }
    public Color Surface1 { get; init; }
    public Color Surface2 { get; init; }
    public Color Surface3 { get; init; }
    public Color Foreground { get; init; }
    public Color ForegroundMuted { get; init; }
    public Color ForegroundSubtle { get; init; }
    public Color Border { get; init; }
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
