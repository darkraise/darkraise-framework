namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Label : Control
{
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

    protected override void OnPaint(PaintEventArgs e)
    {
        var color = ResolveColor(TextColor);
        var fontSize = ResolveFontSize(FontSizeKind);
        Renderer.DrawText(e.Graphics, Text, color,
            0, 0, e.ClipBounds.Width, e.ClipBounds.Height,
            fontSize, FontWeight);
    }

    public override Size MeasureOverride(Size available)
    {
        var fontSize = ResolveFontSize(FontSizeKind);

        if (string.IsNullOrEmpty(Text))
            return new Size(0, (int)(fontSize + 4));

        // Use actual GDI+ measurement when a DC is obtainable.
        if (Handle != IntPtr.Zero)
        {
            var hdc = NativeMethods.GetDC(Handle);
            if (hdc != IntPtr.Zero)
            {
                var graphics = Graphics.GdiPlusRenderer.CreateGraphicsFromHdc(hdc);
                var maxWidth = Wrap ? (float)available.Width : 10000f;
                var (tw, th) = Renderer.MeasureText(graphics, Text, fontSize, FontWeight, maxWidth);
                Graphics.GdiPlusRenderer.DeleteGraphics(graphics);
                NativeMethods.ReleaseDC(Handle, hdc);

                return new Size(
                    Width > 0 ? Width : Math.Min((int)tw, available.Width),
                    Height > 0 ? Height : (int)th);
            }
        }

        // Pre-handle estimation: ~0.6× font-size per character width
        var estWidth = (int)(Text.Length * fontSize * 0.6f);
        var estHeight = (int)(fontSize + 4);
        return new Size(
            Width > 0 ? Width : Math.Min(estWidth, available.Width),
            Height > 0 ? Height : estHeight);
    }
}
