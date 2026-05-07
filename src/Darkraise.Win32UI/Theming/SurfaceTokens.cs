namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

public record SurfaceTokens
{
    // Raw elevation scale per palette + mode. Role-named surface tokens
    // (SurfaceBase, SurfaceRaised, etc.) are derived from this scale by
    // ThemeManager and exposed on ThemeTokens.
    public Color Background { get; init; }
    public Color Surface1 { get; init; }
    public Color Surface2 { get; init; }
    public Color Surface3 { get; init; }
    public Color Foreground { get; init; }
    public Color ForegroundMuted { get; init; }
    public Color ForegroundSubtle { get; init; }
    public Color Border { get; init; }
    public Color BorderHover { get; init; }
}
