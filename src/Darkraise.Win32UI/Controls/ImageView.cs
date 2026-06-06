namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Displays a decoded raster image (premultiplied BGRA8 pixels) scaled to fit,
/// centered, over a checkerboard so transparency is visible. The image is held as
/// raw pixels and blitted via <see cref="IDrawingContext.DrawImageData"/>; callers
/// decode their own formats (PNG, DDS/BC, Klei KTEX, SR GI, …) into BGRA first.
/// </summary>
public class ImageView : Control
{
    private byte[]? _pixels; // premultiplied BGRA8, top-down, stride = width*4
    private int _imgW;
    private int _imgH;

    public ImageView()
    {
        UsesBoxModel = true;
    }

    public int ImageWidth => _imgW;
    public int ImageHeight => _imgH;
    public bool HasImage => _pixels is not null && _imgW > 0 && _imgH > 0;

    /// <summary>Use nearest-neighbour-ish crisp scaling intent (currently informational).</summary>
    public bool PixelPerfect { get; set; }

    /// <summary>Set the image from premultiplied BGRA8 pixels.</summary>
    public void SetImage(byte[] bgraPremultiplied, int width, int height)
    {
        _pixels = bgraPremultiplied;
        _imgW = width;
        _imgH = height;
        Invalidate();
    }

    public void ClearImage()
    {
        _pixels = null;
        _imgW = 0;
        _imgH = 0;
        Invalidate();
    }

    protected override void OnDisposing()
    {
        // Release the (potentially multi-megabyte) pixel buffer promptly on teardown.
        _pixels = null;
        base.OnDisposing();
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        DrawCheckerboard(ctx, area);

        if (_pixels is null || _imgW <= 0 || _imgH <= 0)
            return;

        float aw = area.Width;
        float ah = area.Height;
        float scale = MathF.Min(aw / _imgW, ah / _imgH);
        if (scale <= 0f)
            return;

        float dw = _imgW * scale;
        float dh = _imgH * scale;
        float dx = area.X + (aw - dw) / 2f;
        float dy = area.Y + (ah - dh) / 2f;
        ctx.DrawImageData(_pixels, _imgW, _imgH, dx, dy, dw, dh);
    }

    private static void DrawCheckerboard(IDrawingContext ctx, Rectangle area)
    {
        const int cell = 12;
        var dark = new Color(36, 36, 40);
        var light = new Color(52, 52, 58);
        ctx.FillRectangle(area.X, area.Y, area.Width, area.Height, dark);
        int cols = (area.Width + cell - 1) / cell;
        int rows = (area.Height + cell - 1) / cell;
        for (int row = 0; row < rows; row++)
        {
            for (int col = 0; col < cols; col++)
            {
                if (((row + col) & 1) == 0)
                    continue;
                float cx = area.X + col * cell;
                float cy = area.Y + row * cell;
                float cw = MathF.Min(cell, area.X + area.Width - cx);
                float ch = MathF.Min(cell, area.Y + area.Height - cy);
                ctx.FillRectangle(cx, cy, cw, ch, light);
            }
        }
    }

    public override Size MeasureOverride(Size available) => available;
}
