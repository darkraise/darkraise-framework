namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Full-width inline status row. Mirrors the web template's
/// <c>&lt;Banner&gt;</c> — visually flatter than <see cref="Alert"/>
/// (no border, just a tinted background) and typically anchored to the
/// top edge of a page or section.
/// </summary>
public class Banner : Panel
{
    public enum BannerVariant
    {
        Default,
        Destructive,
        Success,
        Warning,
        Info,
    }

    private BannerVariant _variant = BannerVariant.Default;

    public Banner()
    {
        Padding = new Padding(16, 10);
    }

    public BannerVariant Variant
    {
        get => _variant;
        set
        {
            _variant = value;
            InvalidateBoxStyle();
        }
    }

    public string Text { get; set; } = "";

    protected override BoxStyle ComputeBoxStyle()
    {
        var bg = _variant switch
        {
            BannerVariant.Destructive => AccentPalette.Shade(
                AccentPreset.Red,
                Theming.ThemeManager.Theme == AppTheme.Dark ? 900 : 100
            ),
            BannerVariant.Success => AccentPalette.Shade(
                AccentPreset.Emerald,
                Theming.ThemeManager.Theme == AppTheme.Dark ? 900 : 100
            ),
            BannerVariant.Warning => AccentPalette.Shade(
                AccentPreset.Amber,
                Theming.ThemeManager.Theme == AppTheme.Dark ? 900 : 100
            ),
            BannerVariant.Info => AccentPalette.Shade(AccentPreset.Blue, Theming.ThemeManager.Theme == AppTheme.Dark ? 900 : 100),
            _ => Tokens.Surface1,
        };
        return new BoxStyle { Background = bg, Radius = new CornerRadius(0) };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Text))
            return;
        var fg = _variant switch
        {
            BannerVariant.Destructive => AccentPalette.Shade(
                AccentPreset.Red,
                Theming.ThemeManager.Theme == AppTheme.Dark ? 200 : 800
            ),
            BannerVariant.Success => AccentPalette.Shade(
                AccentPreset.Emerald,
                Theming.ThemeManager.Theme == AppTheme.Dark ? 200 : 800
            ),
            BannerVariant.Warning => AccentPalette.Shade(
                AccentPreset.Amber,
                Theming.ThemeManager.Theme == AppTheme.Dark ? 200 : 800
            ),
            BannerVariant.Info => AccentPalette.Shade(AccentPreset.Blue, Theming.ThemeManager.Theme == AppTheme.Dark ? 200 : 800),
            _ => Tokens.Foreground,
        };
        ctx.DrawText(
            Text,
            Tokens.FontFamily,
            Tokens.FontSizeSm,
            fontStyle: 0,
            fg,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            hAlign: 0,
            vAlign: 1
        );
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        return new Layout.Size(HasExplicitWidth ? Width : available.Width, HasExplicitHeight ? Height : 40);
    }
}
