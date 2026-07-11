namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Inline status banner with a colored border, title, and description.
/// Mirrors the web template's <c>&lt;Alert&gt;</c> with five semantic
/// variants — Default, Destructive, Success, Warning, Info — each
/// resolving its border / icon-tint color from <see cref="ThemeTokens"/>.
/// </summary>
public class Alert : Panel
{
    private SemanticVariant _variant = SemanticVariant.Default;

    public Alert()
    {
        ShowBorder = true;
        Padding = new Padding(Tokens.SpacingLg, Tokens.SpacingMd);
        Layout = new StackLayout(Orientation.Vertical, Tokens.SpacingXs);
    }

    public SemanticVariant Variant
    {
        get => _variant;
        set
        {
            _variant = value;
            InvalidateBoxStyle();
        }
    }

    public string Title { get; set; } = "";
    public string Description { get; set; } = "";

    protected override BoxStyle ComputeBoxStyle()
    {
        var (bg, border) = VariantColors();
        return new BoxStyle
        {
            Background = bg,
            BorderColor = border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusLg),
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var (_, border) = VariantColors();
        // Neutral Default uses the normal foreground for the title (the neutral
        // border colour would be too low-contrast); variants tint it.
        var titleColor = _variant == SemanticVariant.Default ? Tokens.Foreground : border;
        float y = contentArea.Y;
        if (!string.IsNullOrEmpty(Title))
        {
            ctx.DrawText(
                Title,
                Tokens.FontFamily,
                Tokens.FontSizeMd,
                fontStyle: 1,
                titleColor,
                contentArea.X,
                y,
                contentArea.Width,
                20,
                hAlign: 0,
                vAlign: 1
            );
            y += 22;
        }
        if (!string.IsNullOrEmpty(Description))
        {
            ctx.DrawText(
                Description,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 0,
                Tokens.ForegroundMuted,
                contentArea.X,
                y,
                contentArea.Width,
                contentArea.Height - (y - contentArea.Y),
                hAlign: 0,
                wordWrap: true
            );
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(Width, Height);

        int effectiveWidth = HasExplicitWidth ? Width : System.Math.Max(available.Width, 240);
        int titleH = string.IsNullOrEmpty(Title) ? 0 : 22;
        int descH = 0;
        if (!string.IsNullOrEmpty(Description))
        {
            // The description wraps, so reserve its true wrapped height at the
            // content width rather than a fixed single line — otherwise a
            // multi-line description is clipped at the bottom.
            float wrapWidth = System.Math.Max(effectiveWidth - Padding.Horizontal, 1);
            var (_, dh) = Renderer.MeasureText(
                Description,
                Tokens.FontSizeSm,
                fontWeight: 0,
                maxWidth: wrapWidth,
                wordWrap: true
            );
            descH = (int)System.Math.Ceiling(dh);
        }
        int h = titleH + descH + Padding.Vertical;
        return new Layout.Size(effectiveWidth, HasExplicitHeight ? Height : h);
    }

    // Surface background with a variant-tinted border. Default is neutral (Border);
    // Accent tracks the active accent; the rest use their semantic colour set.
    private (Color Background, Color Border) VariantColors() => (Tokens.Surface1, _variant.Colors(Tokens)?.Base ?? Tokens.Border);
}
