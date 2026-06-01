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
            _text = value;
            Invalidate();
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

        float maxWidth = Wrap ? Math.Max(available.Width, 1) : 10000f;
        int fontStyle = FontWeight >= 600 ? 1 : 0;
        var (tw, th) = Renderer.MeasureText(Text, fontSize, fontStyle, maxWidth, wordWrap: Wrap);

        return new Size(
            HasExplicitWidth ? Width : Math.Min((int)Math.Ceiling(tw) + 2, available.Width),
            HasExplicitHeight ? Height : Math.Max((int)Math.Ceiling(th) + 2, (int)(fontSize + 4))
        );
    }
}
