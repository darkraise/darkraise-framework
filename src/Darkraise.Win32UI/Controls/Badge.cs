namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Pill-shaped status indicator. Mirrors the web template's <c>&lt;Badge&gt;</c>
/// with four semantic variants (<c>Default</c>, <c>Secondary</c>,
/// <c>Destructive</c>, <c>Outline</c>) plus 17 fixed-accent variants
/// (<c>Red</c>..<c>Rose</c>) that are independent of the active primary —
/// e.g. a green badge stays green even when the app's accent is Blue.
/// </summary>
public class Badge : Control
{
    public enum BadgeVariant
    {
        Default,
        Secondary,
        Destructive,
        Outline,

        // Fixed accent palette — 17 hues that stay constant regardless of
        // ThemeManager.Accent. Maps to AccentPalette via BadgeVariantToAccent.
        Red,
        Orange,
        Amber,
        Yellow,
        Lime,
        Green,
        Emerald,
        Teal,
        Cyan,
        Sky,
        Blue,
        Indigo,
        Violet,
        Purple,
        Fuchsia,
        Pink,
        Rose,
    }

    public enum BadgeSize
    {
        Sm,
        Md,
        Lg,
    }

    public Badge()
    {
        UsesBoxModel = true;
    }

    public string Text { get; set; } = "";
    public BadgeVariant Variant { get; set; } = BadgeVariant.Default;
    public BadgeSize Size { get; set; } = BadgeSize.Md;

    protected override BoxStyle ComputeBoxStyle()
    {
        var (bg, _, border) = GetColors();
        // Pill shape — radius = half the badge height, capped at 9999 for full
        // capsule on any reasonable height.
        return new BoxStyle
        {
            Background = bg.A > 0 ? bg : null,
            BorderColor = border,
            BorderWidth = border.HasValue ? 1f : 0f,
            Radius = new CornerRadius(9999),
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Text))
            return;
        var (_, fg, _) = GetColors();
        var fontSize = FontSizeFor(Size);
        // SemiBold matches font-semibold in the web spec.
        ctx.DrawText(
            Text,
            Tokens.FontFamily,
            fontSize,
            fontStyle: 1,
            fg,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            hAlign: 1,
            vAlign: 1
        );
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(Width, Height);

        var fontSize = FontSizeFor(Size);
        var (padX, padY) = PaddingFor(Size);

        if (string.IsNullOrEmpty(Text))
            return new Layout.Size(padX * 2, (int)fontSize + padY * 2);

        var (tw, th) = Renderer.MeasureText(Text, fontSize, fontWeight: 600);
        return new Layout.Size(
            HasExplicitWidth ? Width : (int)System.Math.Ceiling(tw) + padX * 2,
            HasExplicitHeight ? Height : (int)System.Math.Ceiling(th) + padY * 2
        );
    }

    private (Color bg, Color fg, Color? border) GetColors() =>
        Variant switch
        {
            BadgeVariant.Default => (Tokens.Primary.Base, Tokens.Primary.Foreground, null),
            BadgeVariant.Secondary => (Tokens.Surface2, Tokens.Foreground, null),
            BadgeVariant.Destructive => (Tokens.Destructive.Base, Tokens.Destructive.Foreground, null),
            BadgeVariant.Outline => (Color.Transparent, Tokens.Foreground, Tokens.Border),
            _ => AccentBadgeColors(Variant),
        };

    private static (Color bg, Color fg, Color? border) AccentBadgeColors(BadgeVariant variant)
    {
        var accent = VariantToAccent(variant);
        var bg = AccentPalette.Shade(accent, 500);
        // Light-luminance hues need a dark on-color text for legibility; the
        // web spec uses *-950 text for amber/yellow/lime and white for the rest.
        bool needsDarkText = variant is BadgeVariant.Amber or BadgeVariant.Yellow or BadgeVariant.Lime;
        var fg = needsDarkText ? AccentPalette.Shade(accent, 950) : new Color(255, 255, 255);
        return (bg, fg, null);
    }

    private static AccentPreset VariantToAccent(BadgeVariant v) =>
        v switch
        {
            BadgeVariant.Red => AccentPreset.Red,
            BadgeVariant.Orange => AccentPreset.Orange,
            BadgeVariant.Amber => AccentPreset.Amber,
            BadgeVariant.Yellow => AccentPreset.Yellow,
            BadgeVariant.Lime => AccentPreset.Lime,
            BadgeVariant.Green => AccentPreset.Green,
            BadgeVariant.Emerald => AccentPreset.Emerald,
            BadgeVariant.Teal => AccentPreset.Teal,
            BadgeVariant.Cyan => AccentPreset.Cyan,
            BadgeVariant.Sky => AccentPreset.Sky,
            BadgeVariant.Blue => AccentPreset.Blue,
            BadgeVariant.Indigo => AccentPreset.Indigo,
            BadgeVariant.Violet => AccentPreset.Violet,
            BadgeVariant.Purple => AccentPreset.Purple,
            BadgeVariant.Fuchsia => AccentPreset.Fuchsia,
            BadgeVariant.Pink => AccentPreset.Pink,
            BadgeVariant.Rose => AccentPreset.Rose,
            _ => AccentPreset.Blue,
        };

    private float FontSizeFor(BadgeSize size) =>
        size switch
        {
            BadgeSize.Sm => 10f,
            BadgeSize.Md => 12f,
            BadgeSize.Lg => 14f,
            _ => 12f,
        };

    private static (int X, int Y) PaddingFor(BadgeSize size) =>
        size switch
        {
            BadgeSize.Sm => (8, 0),
            BadgeSize.Md => (10, 2),
            BadgeSize.Lg => (12, 4),
            _ => (10, 2),
        };
}
