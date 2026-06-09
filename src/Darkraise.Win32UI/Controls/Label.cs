namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Label : Control
{
    public Label()
    {
        UsesBoxModel = true;
    }

    private string _text = "";

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            Invalidate();
            // Text drives the measured size of an auto-sized label, so a bare
            // Invalidate (repaint only) would clip a label whose bound value
            // grows. Re-run host layout when the text can affect the measured
            // size. A non-wrapping label's height is font-driven (constant), so
            // a pinned width already fixes its footprint — repaint only, no
            // full-tree relayout on every bound update (e.g. a live drag value).
            bool sizePinned = HasExplicitWidth && (HasExplicitHeight || !Wrap);
            if (!sizePinned)
                RequestHostLayout();
        }
    }

    public ThemeColor TextColor { get; set; } = ThemeColor.Default;
    public FontSize FontSizeKind { get; set; } = FontSize.Md;
    public int FontWeight { get; set; } = 400;
    public bool Wrap { get; set; }
    public int HAlign { get; set; }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Text))
            return;

        var color = ResolveColor(TextColor);
        var fontSize = ResolveFontSize(FontSizeKind);
        var fontStyle = FontWeight >= 600 ? 1 : 0; // 1 = Bold

        ctx.DrawText(
            Text,
            Tokens.FontFamily,
            fontSize,
            fontStyle,
            color,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            hAlign: HAlign,
            wordWrap: Wrap
        );
    }

    public override Size MeasureOverride(Size available)
    {
        var fontSize = ResolveFontSize(FontSizeKind);

        if (string.IsNullOrEmpty(Text))
            return new Size(0, (int)(fontSize + 4));

        // Wrap at the explicit width when one is set — that is the width the label
        // will actually be arranged/rendered at, so the measured line count (and
        // height) matches what's drawn. Measuring at the parent's offered width
        // instead under-counts lines whenever the offered width exceeds the
        // explicit width, leaving the rendered text taller than its reserved box.
        float maxWidth = Wrap ? Math.Max(HasExplicitWidth ? Width : available.Width, 1) : 10000f;
        // Pass the real FontWeight — Renderer.MeasureText derives bold from a
        // weight (>=600), so handing it the 0/1 style flag would always measure
        // as regular and clip the wider bold glyphs on the trailing edge.
        var (tw, th) = Renderer.MeasureText(Text, fontSize, FontWeight, maxWidth, wordWrap: Wrap);

        return new Size(
            HasExplicitWidth ? Width : Math.Min((int)Math.Ceiling(tw) + 2, available.Width),
            HasExplicitHeight ? Height : Math.Max((int)Math.Ceiling(th) + 2, (int)(fontSize + 4))
        );
    }

    // Walk up to the nearest render host (closest non-visual-node ancestor) and
    // re-run its layout. A visual node's own Invalidate() only repaints; it never
    // re-measures, so a changed text width would otherwise never reach the parent.
    private void RequestHostLayout()
    {
        Control? current = Parent;
        while (current is not null)
        {
            if (!current.IsVisualNode)
            {
                if (current is ContainerControl host)
                    host.PerformLayout();
                return;
            }
            current = current.Parent;
        }
        OwnerWindow?.PerformLayout();
    }
}
