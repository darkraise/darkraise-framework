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
    private byte[]? _alphaPixels; // alpha channel as opaque grayscale, lazily built
    private int _imgW;
    private int _imgH;
    private float _zoom = 1f; // multiplier on the contain-fit scale (1 = fit)
    private float _panX;
    private float _panY;
    private bool _alphaOnly;
    private bool _dragging;
    private int _dragX;
    private int _dragY;

    public ImageView()
    {
        UsesBoxModel = true;
    }

    public int ImageWidth => _imgW;
    public int ImageHeight => _imgH;
    public bool HasImage => _pixels is not null && _imgW > 0 && _imgH > 0;

    /// <summary>Use nearest-neighbour-ish crisp scaling intent (currently informational).</summary>
    public bool PixelPerfect { get; set; }

    /// <summary>When false, the transparency checkerboard is not drawn (e.g. a title-bar brand logo).</summary>
    public bool ShowCheckerboard { get; set; } = true;

    /// <summary>Zoom factor relative to contain-fit (1 = fit the view). Clamped to [0.1, 16].</summary>
    public float Zoom
    {
        get => _zoom;
        set
        {
            var z = Math.Clamp(value, 0.1f, 16f);
            if (Math.Abs(z - _zoom) < 0.0001f)
                return;
            _zoom = z;
            // At or below fit, pan is meaningless (and can't be dragged back), so recentre.
            if (_zoom <= 1f)
            {
                _panX = 0f;
                _panY = 0f;
            }
            Invalidate();
        }
    }

    /// <summary>Multiply the current zoom (e.g. 1.25 to zoom in, 0.8 to zoom out).</summary>
    public void ZoomBy(float factor) => Zoom = _zoom * factor;

    /// <summary>Reset zoom to fit and clear any pan offset.</summary>
    public void ResetView()
    {
        _zoom = 1f;
        _panX = 0f;
        _panY = 0f;
        Invalidate();
    }

    /// <summary>Render the alpha channel as opaque grayscale (to inspect transparency).</summary>
    public bool AlphaOnly
    {
        get => _alphaOnly;
        set
        {
            if (_alphaOnly == value)
                return;
            _alphaOnly = value;
            if (value)
                BuildAlpha();
            Invalidate();
        }
    }

    private void BuildAlpha()
    {
        if (_pixels is null)
        {
            _alphaPixels = null;
            return;
        }
        var a = new byte[_pixels.Length];
        for (int i = 0; i + 3 < _pixels.Length; i += 4)
        {
            byte al = _pixels[i + 3];
            a[i] = al;
            a[i + 1] = al;
            a[i + 2] = al;
            a[i + 3] = 255;
        }
        _alphaPixels = a;
    }

    /// <summary>
    /// Load an image FILE into this view, decoding it via GDI+. Supports the common raster formats —
    /// PNG, JPEG, BMP, GIF, TIFF, and ICO. The image is downscaled to fit <paramref name="maxDimension"/>
    /// (never upscaled). Returns <c>false</c> if the file is missing or cannot be decoded (the current
    /// image is left unchanged). Mutates the control, so call it on the UI thread.
    /// </summary>
    public bool LoadFile(string path, int maxDimension = 4096)
    {
        if (maxDimension <= 0)
            maxDimension = 4096;
        if (ImageDecoder.Decode(path, maxDimension) is not { } decoded)
            return false;
        SetImage(decoded.Bgra, decoded.Width, decoded.Height);
        return true;
    }

    /// <summary>Set the image from premultiplied BGRA8 pixels. Preserves the current zoom/pan.</summary>
    public void SetImage(byte[] bgraPremultiplied, int width, int height)
    {
        _pixels = bgraPremultiplied;
        _imgW = width;
        _imgH = height;
        _alphaPixels = null;
        if (_alphaOnly)
            BuildAlpha();
        Invalidate();
    }

    public void ClearImage()
    {
        _pixels = null;
        _alphaPixels = null;
        _imgW = 0;
        _imgH = 0;
        Invalidate();
    }

    protected override void OnDisposing()
    {
        // Release the (potentially multi-megabyte) pixel buffer promptly on teardown.
        _pixels = null;
        _alphaPixels = null;
        base.OnDisposing();
    }

    // Past contain-fit the scaled image is larger than the view, so the blit (and the checkerboard
    // well behind it) must be bounded or a zoomed image paints over its siblings.
    protected override BoxStyle ComputeBoxStyle() => new() { ClipContent = true };

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && _zoom > 1f)
        {
            _dragging = true;
            _dragX = x;
            _dragY = y;
            // Capture so a mouse-up released outside the control still ends the drag
            // (otherwise the pan would get stuck on).
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
        }
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_dragging)
        {
            _panX += x - _dragX;
            _panY += y - _dragY;
            _dragX = x;
            _dragY = y;
            Invalidate();
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (_dragging && IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        _dragging = false;
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        if (ShowCheckerboard)
            DrawCheckerboard(ctx, area);

        if (_pixels is null || _imgW <= 0 || _imgH <= 0)
            return;

        float aw = area.Width;
        float ah = area.Height;
        float fit = MathF.Min(aw / _imgW, ah / _imgH);
        float scale = fit * _zoom;
        if (scale <= 0f)
            return;

        float dw = _imgW * scale;
        float dh = _imgH * scale;
        float dx = area.X + (aw - dw) / 2f + _panX;
        float dy = area.Y + (ah - dh) / 2f + _panY;

        byte[] buffer;
        if (_alphaOnly)
        {
            if (_alphaPixels is null)
                BuildAlpha();
            buffer = _alphaPixels ?? _pixels;
        }
        else
        {
            buffer = _pixels;
        }
        ctx.DrawImageData(buffer, _imgW, _imgH, dx, dy, dw, dh);
    }

    private void DrawCheckerboard(IDrawingContext ctx, Rectangle area)
    {
        const int cell = 12;
        var baseCell = Tokens.Surface1;
        var altCell = Tokens.Surface3;
        ctx.FillRectangle(area.X, area.Y, area.Width, area.Height, baseCell);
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
                ctx.FillRectangle(cx, cy, cw, ch, altCell);
            }
        }
    }

    public override Size MeasureOverride(Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(Width, Height);
        if (HasExplicitWidth)
            return new Size(Width, HasImage ? (int)MathF.Round(Width * _imgH / (float)_imgW) : Width);
        if (HasExplicitHeight)
            return new Size(HasImage ? (int)MathF.Round(Height * _imgW / (float)_imgH) : Height, Height);
        return available;
    }
}
