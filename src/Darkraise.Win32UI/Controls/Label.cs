namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Label : Control
{
    public Label()
    {
        UsesBoxModel = true;
    }

    private string _text = "";
    private ThemeColor _textColor = ThemeColor.Default;
    private FontSize _fontSizeKind = FontSize.Md;
    private int? _fontWeight;
    private bool _mono;
    private bool _wrap;
    private int _hAlign;
    private int _vAlign;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _lastText = null;
            _text = value;
            InvalidateAndRelayout();
        }
    }

    public ThemeColor TextColor
    {
        get => _textColor;
        set
        {
            if (_textColor == value)
                return;
            _textColor = value;
            Invalidate();
        }
    }

    public FontSize FontSizeKind
    {
        get => _fontSizeKind;
        set
        {
            if (_fontSizeKind == value)
                return;
            _fontSizeKind = value;
            InvalidateAndRelayout();
        }
    }

    public int FontWeight
    {
        get => _fontWeight ?? Tokens.FontWeightNormal;
        set
        {
            if (_fontWeight == value)
                return;
            _fontWeight = value;
            InvalidateAndRelayout();
        }
    }

    /// <summary>
    /// Renders the text in the theme's monospace family (<see cref="Theming.ThemeTokens.FontFamilyMono"/>)
    /// instead of the UI font — for numeric status cells and other width-stable values.
    /// </summary>
    public bool Mono
    {
        get => _mono;
        set
        {
            if (_mono == value)
                return;
            _mono = value;
            InvalidateAndRelayout();
        }
    }

    public bool Wrap
    {
        get => _wrap;
        set
        {
            if (_wrap == value)
                return;
            _lastText = null;
            _wrap = value;
            InvalidateAndRelayout(naturalSizeMayHold: false);
        }
    }

    public int HAlign
    {
        get => _hAlign;
        set
        {
            if (_hAlign == value)
                return;
            _hAlign = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Vertical alignment within the content box: 0 = top (default), 1 = center, 2 = bottom. Purely a
    /// paint-time flag — it does not affect <see cref="MeasureOverride"/> — so a repaint alone (no
    /// relayout) is enough to apply a change.
    /// </summary>
    public int VAlign
    {
        get => _vAlign;
        set
        {
            if (_vAlign == value)
                return;
            _vAlign = value;
            Invalidate();
        }
    }

    // Text, font size, weight, and wrapping all drive the measured size of an
    // auto-sized label, so a bare Invalidate (repaint only) would draw into a
    // stale arranged box — e.g. a sidebar label clips when selection bolds it,
    // because bold glyphs need more width than the regular-weight measure
    // reserved. A non-wrapping label's height is font-driven (constant), so a
    // pinned width already fixes its footprint — repaint only, no full-tree
    // relayout on every bound update (e.g. a live drag value). An unpinned,
    // non-wrapping label whose new content keeps its natural size (a mono
    // counter ticking "00" -> "11") also skips the relayout: nothing it
    // occupies can move.
    private void InvalidateAndRelayout(bool naturalSizeMayHold = true)
    {
        Invalidate();
        bool sizePinned = HasExplicitWidth && (HasExplicitHeight || !Wrap);
        if (sizePinned)
            return;
        if (naturalSizeMayHold && !Wrap && _naturalSize is { } natural && natural == MeasureUnclamped(int.MaxValue))
            return;
        RequestHostLayout();
    }

    // Recorded only by MeasureOverride, so it is null until the label is first measured, and
    // null while wrapping, where the size depends on the offered width.
    private Size? _naturalSize;

    // Intrinsic metrics can be updated by a setter. Only MeasureOverride commits the natural size above.
    private readonly record struct MeasureKey(string Text, string Family, float Size, int Weight, float Scale, IntPtr Collection);

    private (MeasureKey Key, float Width, float Height)? _lastText;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    private string ResolvedFontFamily => Mono ? ThemeTokens.FontFamilyMono : Tokens.FontFamily;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Text))
            return;

        var color = ResolveColor(TextColor);
        var fontSize = ResolveFontSize(FontSizeKind);
        var fontStyle = FontWeight >= 600 ? 1 : 0; // 1 = Bold

        ctx.DrawText(
            Text,
            ResolvedFontFamily,
            fontSize,
            fontStyle,
            color,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            hAlign: HAlign,
            vAlign: VAlign,
            wordWrap: Wrap,
            trim: !Wrap
        );
    }

    public override Size MeasureOverride(Size available)
    {
        // A wrapping label is drawn no wider than its MaxWidth, so its lines are counted at that width.
        var size = MeasureUnclamped(Wrap && MaxWidth > 0 ? Math.Min(available.Width, MaxWidth) : available.Width);
        _naturalSize = Wrap ? null : size;
        return HasExplicitWidth || string.IsNullOrEmpty(Text)
            ? size
            : size with
            {
                Width = Math.Min(size.Width, available.Width),
            };
    }

    [ThreadStatic]
    internal static Action<Label>? NativeLayoutObserved;

    [ThreadStatic]
    internal static bool BypassMeasureCache;

    private (float Width, float Height) MeasureNative(float size, float width)
    {
        var observer = NativeLayoutObserved;
        if (observer is null)
            return ThemeRenderer.MeasureText(Text, ResolvedFontFamily, size, FontWeight, width, wordWrap: Wrap);
        var previous = DWriteTextMeasurer.LayoutCreatedForTest;
        DWriteTextMeasurer.LayoutCreatedForTest = () => observer(this);
        try
        {
            return ThemeRenderer.MeasureText(Text, ResolvedFontFamily, size, FontWeight, width, wordWrap: Wrap);
        }
        finally
        {
            DWriteTextMeasurer.LayoutCreatedForTest = previous;
        }
    }

    // Only unwrapped text has a constant layout width (10000). Resolve the collection even on a hit
    // because late font registration can change it without changing the family name.
    private (float Width, float Height) IntrinsicText(float size, float width)
    {
        if (Wrap || BypassMeasureCache)
            return MeasureNative(size, width);
        var family = FontRegistry.ResolveMonoFallback(ResolvedFontFamily);
        var key = new MeasureKey(Text, family, size, FontWeight, OwnerWindow?.DpiScale ?? 1f, FontRegistry.CollectionFor(family));
        if (_lastText is { } hit && hit.Key == key)
            return (hit.Width, hit.Height);
        var result = MeasureNative(size, width);
        _lastText = (key, result.Width, result.Height);
        return result;
    }

    private Size MeasureUnclamped(int availableWidth)
    {
        var fontSize = ResolveFontSize(FontSizeKind);
        var insets = InflateByBoxInsets(Size.Empty);

        if (string.IsNullOrEmpty(Text))
            return new Size(insets.Width, (int)(fontSize + 4) + insets.Height);

        // Wrap at the explicit width when one is set — that is the width the label
        // will actually be arranged/rendered at, so the measured line count (and
        // height) matches what's drawn. Measuring at the parent's offered width
        // instead under-counts lines whenever the offered width exceeds the
        // explicit width, leaving the rendered text taller than its reserved box.
        // The text paints inside the padding and border, so it wraps there too.
        float maxWidth = Wrap ? Math.Max((HasExplicitWidth ? AuthoredWidth : availableWidth) - insets.Width, 1) : 10000f;
        // Pass the real FontWeight — ThemeRenderer.MeasureText derives bold from a
        // weight (>=600), so handing it the 0/1 style flag would always measure
        // as regular and clip the wider bold glyphs on the trailing edge. The
        // family must match the draw for the same reason: measuring a mono label
        // with the proportional UI font under-measures the wider mono glyphs.
        var (tw, th) = IntrinsicText(fontSize, maxWidth);

        return new Size(
            HasExplicitWidth ? AuthoredWidth : (int)Math.Ceiling(tw) + 2 + insets.Width,
            HasExplicitHeight ? AuthoredHeight : Math.Max((int)Math.Ceiling(th) + 2, (int)(fontSize + 4)) + insets.Height
        );
    }
}
