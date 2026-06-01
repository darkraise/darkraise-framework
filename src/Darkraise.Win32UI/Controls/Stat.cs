namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Numeric KPI display — mirrors the web template's <c>&lt;Stat&gt;</c>
/// (label + large value + optional trend delta). Compact layout suitable
/// for dashboard cards.
/// </summary>
public class Stat : Control
{
    public Stat()
    {
        UsesBoxModel = true;
    }

    public string Label { get; set; } = "";
    public string Value { get; set; } = "";

    /// <summary>Trend delta like "+12.5%". Renders in <see cref="TrendIsPositive"/>-coloured small text below the value.</summary>
    public string Trend { get; set; } = "";
    public bool TrendIsPositive { get; set; } = true;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        float y = contentArea.Y;
        if (!string.IsNullOrEmpty(Label))
        {
            ctx.DrawText(
                Label,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 0,
                Tokens.ForegroundMuted,
                contentArea.X,
                y,
                contentArea.Width,
                18,
                hAlign: 0,
                vAlign: 1
            );
            y += 20;
        }
        if (!string.IsNullOrEmpty(Value))
        {
            ctx.DrawText(
                Value,
                Tokens.FontFamily,
                Tokens.FontSizeXl,
                fontStyle: 1,
                Tokens.Foreground,
                contentArea.X,
                y,
                contentArea.Width,
                32,
                hAlign: 0,
                vAlign: 1
            );
            y += 34;
        }
        if (!string.IsNullOrEmpty(Trend))
        {
            var c = TrendIsPositive ? Tokens.Success.Base : Tokens.Destructive.Base;
            ctx.DrawText(
                Trend,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 1,
                c,
                contentArea.X,
                y,
                contentArea.Width,
                18,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int h =
            (string.IsNullOrEmpty(Label) ? 0 : 20)
            + (string.IsNullOrEmpty(Value) ? 0 : 34)
            + (string.IsNullOrEmpty(Trend) ? 0 : 18);
        return new Layout.Size(HasExplicitWidth ? Width : available.Width, HasExplicitHeight ? Height : h);
    }
}
