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
    private SemanticVariant _variant = SemanticVariant.Default;

    public Banner()
    {
        Padding = new Padding(16, 10);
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

    public string Text { get; set; } = "";

    protected override BoxStyle ComputeBoxStyle()
    {
        return new BoxStyle { Background = TintColors().Background, Radius = new CornerRadius(0) };
    }

    // Tinted background + readable foreground per variant. Default is the neutral
    // surface; the fixed status variants use deep/pale palette shades; Accent is
    // derived from the live Tokens.Primary so it tracks a custom accent colour
    // (which the AccentPreset path would miss) and stays consistent with Alert/Dialog.
    private (Color Background, Color Foreground) TintColors()
    {
        bool dark = ThemeManager.Theme == AppTheme.Dark;
        return _variant switch
        {
            SemanticVariant.Default => (Tokens.Surface1, Tokens.Foreground),
            SemanticVariant.Accent => (
                Color.Lerp(Tokens.Primary.Base, Tokens.Surface1, dark ? 0.78f : 0.86f),
                Color.Lerp(Tokens.Primary.Base, dark ? new Color(255, 255, 255) : new Color(0, 0, 0), dark ? 0.5f : 0.35f)
            ),
            _ => (
                AccentPalette.Shade(_variant.Preset()!.Value, dark ? 900 : 100),
                AccentPalette.Shade(_variant.Preset()!.Value, dark ? 200 : 800)
            ),
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Text))
            return;
        var fg = TintColors().Foreground;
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
