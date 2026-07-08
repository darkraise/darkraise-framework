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
    private const int IconGlyph = 24;
    private const int IconTextGap = 10;

    public Stat()
    {
        UsesBoxModel = true;
    }

    private string _label = "";
    private string _value = "";
    private string _trend = "";
    private bool _trendIsPositive = true;
    private string _caption = "";
    private IconKind? _icon;

    public string Label
    {
        get => _label;
        set
        {
            if (_label == value)
                return;
            _label = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    public string Value
    {
        get => _value;
        set
        {
            if (_value == value)
                return;
            _value = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    /// <summary>Trend delta like "+12.5%". Renders in <see cref="TrendIsPositive"/>-coloured small text below the value.</summary>
    public string Trend
    {
        get => _trend;
        set
        {
            if (_trend == value)
                return;
            _trend = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    public bool TrendIsPositive
    {
        get => _trendIsPositive;
        set
        {
            if (_trendIsPositive == value)
                return;
            _trendIsPositive = value;
            Invalidate();
        }
    }

    /// <summary>Neutral context line rendered under the trend in muted text (e.g. "vs last month").</summary>
    public string Caption
    {
        get => _caption;
        set
        {
            if (_caption == value)
                return;
            _caption = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    /// <summary>Optional leading icon rendered to the left of the value.</summary>
    public IconKind? Icon
    {
        get => _icon;
        set
        {
            if (_icon == value)
                return;
            _icon = value;
            Invalidate();
        }
    }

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
            int lead = 0;
            if (_icon is { } icon)
            {
                lead = IconGlyph + IconTextGap;
                float iconY = y + (32 - IconGlyph) / 2f;
                IconPainter.Stroke(ctx, icon, contentArea.X, iconY, IconGlyph, Tokens.Foreground);
            }
            ctx.DrawText(
                Value,
                Tokens.FontFamily,
                Tokens.FontSizeXl,
                fontStyle: 1,
                Tokens.Foreground,
                contentArea.X + lead,
                y,
                System.Math.Max(0, contentArea.Width - lead),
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
            y += 18;
        }
        if (!string.IsNullOrEmpty(Caption))
        {
            ctx.DrawText(
                Caption,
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
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int h =
            (string.IsNullOrEmpty(Label) ? 0 : 20)
            + (string.IsNullOrEmpty(Value) ? 0 : 34)
            + (string.IsNullOrEmpty(Trend) ? 0 : 18)
            + (string.IsNullOrEmpty(Caption) ? 0 : 18);
        return new Layout.Size(HasExplicitWidth ? Width : available.Width, HasExplicitHeight ? Height : h);
    }
}
