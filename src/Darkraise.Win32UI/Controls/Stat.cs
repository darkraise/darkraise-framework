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

    // status.md Stat Anatomy: the icon clears the text block by SpacingMd.
    private static int IconTextGap => Tokens.SpacingMd;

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

    private bool _isActivatable;

    /// <summary>When true the tile acts as a link to its detail: it takes keyboard focus, shows the hand
    /// cursor, and Enter or Space raise <see cref="Control.Click"/> as a pointer click does.</summary>
    public bool IsActivatable
    {
        get => _isActivatable;
        set
        {
            if (_isActivatable == value)
                return;
            _isActivatable = value;
            Focusable = value;
            Cursor = value ? CursorType.Hand : CursorType.Arrow;
            InvalidateBoxStyle(animate: false);
        }
    }

    protected override bool ActivatesOnEnter => _isActivatable;

    protected override bool ActivatesOnSpace => _isActivatable;

    protected override BoxStyle ComputeBoxStyle() =>
        IsFocusVisible ? BoxStyle.Default with { FocusRing = FocusRing.Default(Tokens) } : BoxStyle.Default;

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
        int width =
            HasExplicitWidth ? AuthoredWidth
            : available.Width < int.MaxValue / 2 ? available.Width
            : ContentWidth();
        return new Layout.Size(width, HasExplicitHeight ? AuthoredHeight : h);
    }

    /// <summary>Max text width across Label/Value/Trend/Caption at their painted fonts/weights (mirrors
    /// Label.MeasureOverride's own ThemeRenderer.MeasureText + ceil-plus-2 fudge) plus the row's own padding.</summary>
    private int ContentWidth()
    {
        int max = 0;
        if (!string.IsNullOrEmpty(Label))
            max = System.Math.Max(max, MeasureLine(Label, Tokens.FontSizeSm, Tokens.FontWeightNormal));
        if (!string.IsNullOrEmpty(Value))
        {
            int lead = _icon is null ? 0 : IconGlyph + IconTextGap;
            max = System.Math.Max(max, lead + MeasureLine(Value, Tokens.FontSizeXl, Tokens.FontWeightBold));
        }
        if (!string.IsNullOrEmpty(Trend))
            max = System.Math.Max(max, MeasureLine(Trend, Tokens.FontSizeSm, Tokens.FontWeightBold));
        if (!string.IsNullOrEmpty(Caption))
            max = System.Math.Max(max, MeasureLine(Caption, Tokens.FontSizeSm, Tokens.FontWeightNormal));
        return max + Padding.Horizontal;
    }

    private static int MeasureLine(string text, float fontSize, int fontWeight)
    {
        var (tw, _) = ThemeRenderer.MeasureText(text, fontSize, fontWeight, maxWidth: 10000f);
        return (int)System.Math.Ceiling(tw) + 2;
    }
}
