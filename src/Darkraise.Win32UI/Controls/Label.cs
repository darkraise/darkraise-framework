namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Label : Control
{
    public Label() { UsesBoxModel = true; }

    private string _text = "";

    public string Text
    {
        get => _text;
        set { _text = value; Invalidate(); }
    }

    public ThemeColor TextColor { get; set; } = ThemeColor.Default;
    public FontSize FontSizeKind { get; set; } = FontSize.Md;
    public int FontWeight { get; set; } = 400;
    public bool Wrap { get; set; }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Text)) return;

        var color = ResolveColor(TextColor);
        var fontSize = ResolveFontSize(FontSizeKind);
        var fontStyle = FontWeight >= 600 ? 1 : 0; // 1 = Bold (GDI+ has no medium weight)

        ctx.DrawText(Text, Tokens.FontFamily, fontSize, fontStyle,
            color, contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;
        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));
    }

    public override Size MeasureOverride(Size available)
    {
        var fontSize = ResolveFontSize(FontSizeKind);

        if (string.IsNullOrEmpty(Text))
            return new Size(0, (int)(fontSize + 4));

        // Determine max width for measurement
        float maxWidth = Wrap
            ? Math.Max(available.Width, 1)
            : 10000f;

        // Use actual GDI+ measurement when a DC is obtainable
        if (Handle != IntPtr.Zero)
        {
            var hdc = NativeMethods.GetDC(Handle);
            if (hdc != IntPtr.Zero)
            {
                using var ctx = new GdiPlusDrawingContext(hdc);
                var (tw, th) = ctx.MeasureText(Text,
                    Tokens.FontFamily, fontSize, FontWeight >= 600 ? 1 : 0, maxWidth);
                NativeMethods.ReleaseDC(Handle, hdc);

                return new Size(
                    HasExplicitWidth ? Width : Math.Min((int)Math.Ceiling(tw) + 2, available.Width),
                    HasExplicitHeight ? Height : Math.Max((int)Math.Ceiling(th) + 2, (int)(fontSize + 4)));
            }
        }

        // Pre-handle estimation
        if (Wrap && available.Width > 0)
        {
            var charsPerLine = Math.Max((int)(available.Width / (fontSize * 0.6f)), 1);
            var lines = (int)Math.Ceiling((double)Text.Length / charsPerLine);
            return new Size(
                HasExplicitWidth ? Width : available.Width,
                HasExplicitHeight ? Height : (int)(lines * (fontSize + 4)));
        }

        var estWidth = (int)(Text.Length * fontSize * 0.6f);
        return new Size(
            HasExplicitWidth ? Width : Math.Min(estWidth + 2, available.Width),
            HasExplicitHeight ? Height : (int)(fontSize + 4));
    }
}
