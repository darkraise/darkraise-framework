namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Displays a decoded raster image (premultiplied BGRA8 pixels) scaled per <see cref="SizeMode"/> and
/// centered, over a checkerboard so transparency is visible. The image is held as raw pixels and blitted
/// via <see cref="IDrawingContext.DrawImageData(byte[], int, int, float, float, float, float, float)"/>; callers decode their own formats (PNG, DDS/BC, Klei
/// KTEX, SR GI, …) into BGRA first.
/// </summary>
public class ImageView : Control
{
    internal override bool AllowsPaintCulling => false;

    private byte[]? _pixels; // premultiplied BGRA8, top-down, stride = width*4
    private byte[]? _alphaPixels; // alpha channel as opaque grayscale, lazily built
    private int _imgW;
    private int _imgH;
    private float _zoom = 1f; // multiplier on SizeMode's base scale (1 = that mode's base fit)
    private float _panX;
    private float _panY;
    private bool _alphaOnly;
    private bool _dragging;
    private int _dragX;
    private int _dragY;
    private ImageSampling _sampling;
    private (int X0, int Y0, int X1, int Y1)? _pendingRegion;
    private DrawRect _paintedRect;
    private int _paintedImageWidth;
    private int _paintedImageHeight;

    public ImageView()
    {
        UsesBoxModel = true;
    }

    public int ImageWidth => _imgW;
    public int ImageHeight => _imgH;
    public bool HasImage => _pixels is not null && _imgW > 0 && _imgH > 0;

    /// <summary>
    /// The scale <see cref="ImageSizeMode.None"/> draws with: the owning window's UI scale (monitor scale ×
    /// applied app zoom), or 1 with no window. One image pixel then covers one physical screen pixel, so
    /// the image occupies its pixel size divided by this in logical units.
    /// </summary>
    public float UiScale => (OwnerWindow ?? FindOwnerWindow()) is { DpiScale: > 0f } window ? window.DpiScale : 1f;

    /// <summary>When false, the transparency checkerboard is not drawn (e.g. a title-bar brand logo).</summary>
    public bool ShowCheckerboard
    {
        get => _showCheckerboard;
        set
        {
            if (_showCheckerboard == value)
                return;
            _showCheckerboard = value;
            Invalidate();
        }
    }

    private bool _showCheckerboard = true;
    private ImageBackdrop _backdrop;
    private Color _backdropColor = Color.Black;

    public ImageBackdrop Backdrop
    {
        get => _backdrop;
        set
        {
            if (!Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            if (_backdrop == value)
                return;
            _backdrop = value;
            Invalidate();
        }
    }

    public Color BackdropColor
    {
        get => _backdropColor;
        set
        {
            if (_backdropColor == value)
                return;
            _backdropColor = value;
            Invalidate();
        }
    }

    private ImageSizeMode _sizeMode = ImageSizeMode.Fit;

    /// <summary>
    /// How the BASE fit (before <see cref="Zoom"/> and pan) is computed — the CSS <c>object-fit</c> axis
    /// shared with <see cref="Image"/>, via <see cref="ImageFit.Compute"/>. Defaults to
    /// <see cref="ImageSizeMode.Fit"/>, which reproduces ImageView's original (pre-<c>SizeMode</c>)
    /// contain-fit behaviour exactly. <see cref="ImageSizeMode.Fill"/> crops the image to cover the box;
    /// since <see cref="IDrawingContext.DrawImageData(byte[], int, int, float, float, float, float, float)"/> has no source rectangle, ImageView renders that
    /// crop as an overflowing destination over the full image instead (bounded by <c>ClipContent</c>) —
    /// see <see cref="OnPaintContent"/>.
    /// </summary>
    public ImageSizeMode SizeMode
    {
        get => _sizeMode;
        set
        {
            if (_sizeMode == value)
                return;
            _sizeMode = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Zoom factor relative to the current <see cref="SizeMode"/>'s base scale (1 = that mode's base fit,
    /// unzoomed) — changing <see cref="SizeMode"/> does not change what "1" means relative to the box, only
    /// which base geometry it is relative to. Clamped to [0.1, 16].
    /// </summary>
    public float Zoom
    {
        get => _zoom;
        set
        {
            var z = Math.Clamp(value, 0.1f, 16f);
            if (Math.Abs(z - _zoom) < 0.0001f)
                return;
            _zoom = z;
            // When the rendered image no longer overflows the control, pan is unreachable, so recentre.
            if (!CanPan)
            {
                _panX = 0f;
                _panY = 0f;
            }
            Invalidate();
        }
    }

    /// <summary>
    /// Whether the rendered image overflows this control on either axis, and therefore has somewhere to
    /// pan to. Gating drag on this rather than on <see cref="Zoom"/> is what makes
    /// <see cref="ImageSizeMode.None"/> usable: at native size the zoom is 1, but an image larger than
    /// the box still needs panning to be reachable.
    /// </summary>
    public bool CanPan
    {
        get
        {
            if (!HasImage)
                return false;
            var box = LocalContentBox();
            if (box.Width <= 0 || box.Height <= 0)
                return false;
            var (dest, _) = ImageFit.Compute(SizeMode, _imgW, _imgH, box.Width, box.Height);
            float native = SizeMode == ImageSizeMode.None ? UiScale : 1f;
            return dest.Width * _zoom / native > box.Width + 0.5f || dest.Height * _zoom / native > box.Height + 0.5f;
        }
    }

    // Test seam: expose pan offset for verifying drag behaviour.
    internal (float X, float Y) TestGetPanOffset() => (_panX, _panY);

    internal bool HasPendingPixelsForTest => _pendingRegion is not null;

    /// <summary>Multiply the current zoom (e.g. 1.25 to zoom in, 0.8 to zoom out).</summary>
    public void ZoomBy(float factor) => Zoom = _zoom * factor;

    /// <summary>Zoom around a logical window-client point. Recenter once the image fits the viewport.</summary>
    public void ZoomByAtWindowPoint(float factor, int windowX, int windowY)
    {
        var (x, y) = Core.CoordinateMapper.FromWindow(this, windowX, windowY);
        float previous = _zoom;
        float previousPanX = _panX;
        float previousPanY = _panY;
        ZoomBy(factor);
        if (_zoom == previous || !CanPan)
            return;
        float ratio = _zoom / previous;
        // ComputeDrawRect centres the image on the content box, so the anchor is measured from its centre.
        var box = LocalContentBox();
        _panX = previousPanX * ratio + (x - (box.X + box.Width / 2f)) * (1f - ratio);
        _panY = previousPanY * ratio + (y - (box.Y + box.Height / 2f)) * (1f - ratio);
        Invalidate();
    }

    /// <summary>Reset zoom to fit and clear any pan offset.</summary>
    public void ResetView()
    {
        _zoom = 1f;
        _panX = 0f;
        _panY = 0f;
        Invalidate();
    }

    /// <summary>Whether a left-button drag pans. An editor turns it off while a painting tool owns the left button.</summary>
    public bool LeftDragPans { get; set; } = true;

    public void PanBy(float dx, float dy)
    {
        if (!CanPan)
            return;
        _panX += dx;
        _panY += dy;
        Invalidate();
    }

    /// <summary>Control-local point to image pixel coordinates, through the rectangle the last paint drew.
    /// False before the first paint and when the point is outside the image; the out values are then still
    /// the (out-of-range) coordinates, or zero before any paint.</summary>
    public bool TryViewToImage(float x, float y, out float px, out float py)
    {
        px = 0f;
        py = 0f;
        if (_paintedImageWidth <= 0 || _paintedRect.Width <= 0f || _paintedRect.Height <= 0f)
            return false;
        (px, py) = ViewToImage(_paintedRect, _paintedImageWidth, _paintedImageHeight, x, y);
        return px >= 0f && py >= 0f && px < _paintedImageWidth && py < _paintedImageHeight;
    }

    /// <summary>Where a rectangle of image pixels was drawn by the last paint, in control-local coordinates;
    /// empty before the first paint.</summary>
    public RectangleF ImageToView(RectangleF pixels)
    {
        if (_paintedImageWidth <= 0 || _paintedRect.Width <= 0f || _paintedRect.Height <= 0f)
            return default;
        float sx = _paintedRect.Width / _paintedImageWidth;
        float sy = _paintedRect.Height / _paintedImageHeight;
        return new RectangleF(
            _paintedRect.X + pixels.X * sx,
            _paintedRect.Y + pixels.Y * sy,
            pixels.Width * sx,
            pixels.Height * sy
        );
    }

    internal static (float X, float Y) ViewToImage(DrawRect rect, int imageWidth, int imageHeight, float x, float y) =>
        ((x - rect.X) * imageWidth / rect.Width, (y - rect.Y) * imageHeight / rect.Height);

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        _dragging = false;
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

    public ImageSampling Sampling
    {
        get => _sampling;
        set
        {
            if (_sampling == value)
                return;
            _sampling = value;
            Invalidate();
        }
    }

    /// <summary>
    /// The caller changed this region of the array it last passed to <see cref="SetImage"/>. The next paint
    /// copies just that region into the drawing context's cached bitmap instead of uploading the whole image.
    /// </summary>
    public void UpdatePixels(int x, int y, int width, int height)
    {
        if (_pixels is null)
            return;
        int x0 = Math.Max(0, x);
        int y0 = Math.Max(0, y);
        int x1 = Math.Min(_imgW, x + width);
        int y1 = Math.Min(_imgH, y + height);
        if (x1 <= x0 || y1 <= y0)
            return;
        if (_pendingRegion is { } p)
            (x0, y0, x1, y1) = (Math.Min(x0, p.X0), Math.Min(y0, p.Y0), Math.Max(x1, p.X1), Math.Max(y1, p.Y1));
        _pendingRegion = (x0, y0, x1, y1);
        if (_alphaOnly && _alphaPixels is not null)
            RebuildAlpha(x0, y0, x1, y1);
        else
            _alphaPixels = null; // stale now; rebuilt whole the next time the alpha view is shown
        Invalidate();
    }

    private void RebuildAlpha(int x0, int y0, int x1, int y1)
    {
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                int i = (y * _imgW + x) * 4;
                byte al = _pixels![i + 3];
                _alphaPixels![i] = al;
                _alphaPixels[i + 1] = al;
                _alphaPixels[i + 2] = al;
                _alphaPixels[i + 3] = 255;
            }
        }
    }

    /// <summary>Null means "use the linear eight-parameter draw", which keeps a Smooth view byte-identical to before.</summary>
    internal static BitmapInterpolation? ResolveInterpolation(
        ImageSampling sampling,
        float drawWidth,
        int imageWidth,
        float uiScale
    ) =>
        sampling switch
        {
            ImageSampling.Smooth => null,
            ImageSampling.Nearest => BitmapInterpolation.NearestNeighbor,
            _ => drawWidth * uiScale > imageWidth + 0.01f ? BitmapInterpolation.NearestNeighbor : BitmapInterpolation.Linear,
        };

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
        _pendingRegion = null;
        _paintedImageWidth = 0;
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
        _paintedImageWidth = 0;
        Invalidate();
    }

    protected override void OnDisposing()
    {
        // Release the (potentially multi-megabyte) pixel buffer promptly on teardown.
        _pixels = null;
        _alphaPixels = null;
        base.OnDisposing();
    }

    // Past contain-fit (or with an overflow-prone SizeMode — Fill's overflow-dest form, FitWidth,
    // FitHeight, None) the blit is larger than the view, so it (and the checkerboard well behind it) must
    // be bounded or the image paints over its siblings.
    protected override BoxStyle ComputeBoxStyle() => new() { ClipContent = true };

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && LeftDragPans && CanPan)
        {
            _dragging = true;
            _dragX = x;
            _dragY = y;
            // Capture so a mouse-up released outside the control still ends the drag
            // (otherwise the pan would get stuck on).
            if (IsVisualNode)
                CaptureMouse();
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
            ReleaseMouseCapture();
        _dragging = false;
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (ShowCheckerboard)
        {
            if (ResolveBackdrop() is { } solid)
                ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, solid);
            else
                DrawCheckerboard(ctx, contentArea);
        }

        if (_pixels is null || _imgW <= 0 || _imgH <= 0)
            return;

        var (originX, originY) = ctx.TransformPoint(0f, 0f);
        var rect = ComputeDrawRect(
            _sizeMode,
            _imgW,
            _imgH,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            _zoom,
            _panX,
            _panY,
            UiScale,
            originX,
            originY
        );
        if (rect.Width <= 0f || rect.Height <= 0f)
            return;
        if (!OffscreenRenderScope.IsGating)
        {
            _paintedRect = rect;
            _paintedImageWidth = _imgW;
            _paintedImageHeight = _imgH;
        }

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
        if (_pendingRegion is { } pending)
        {
            // A capture refreshes its own context's copy; the region stays pending for the on-screen context's.
            if (!OffscreenRenderScope.IsGating)
                _pendingRegion = null;
            int rw = pending.X1 - pending.X0;
            int rh = pending.Y1 - pending.Y0;
            ctx.RefreshImageData(_pixels, _imgW, _imgH, pending.X0, pending.Y0, rw, rh);
            if (_alphaPixels is not null)
                ctx.RefreshImageData(_alphaPixels, _imgW, _imgH, pending.X0, pending.Y0, rw, rh);
        }

        if (ResolveInterpolation(_sampling, rect.Width, _imgW, UiScale) is { } mode)
            ctx.DrawImageData(buffer, _imgW, _imgH, rect.X, rect.Y, rect.Width, rect.Height, mode);
        else
            ctx.DrawImageData(buffer, _imgW, _imgH, rect.X, rect.Y, rect.Width, rect.Height);
    }

    internal readonly record struct DrawRect(float X, float Y, float Width, float Height);

    /// <summary>
    /// Where the image lands inside the box, in the control's local units. <paramref name="originX"/> /
    /// <paramref name="originY"/> are the window-logical position of the local origin, used only to snap
    /// <see cref="ImageSizeMode.None"/> to whole physical pixels.
    /// </summary>
    internal static DrawRect ComputeDrawRect(
        ImageSizeMode mode,
        int imageWidth,
        int imageHeight,
        float boxX,
        float boxY,
        float boxWidth,
        float boxHeight,
        float zoom,
        float panX,
        float panY,
        float uiScale,
        float originX,
        float originY
    )
    {
        var (dest, src) = ImageFit.Compute(mode, imageWidth, imageHeight, boxWidth, boxHeight);
        if (dest.Width <= 0f || dest.Height <= 0f)
            return default;

        // Option (c) (T-1.5 finding, applied in T-3.4): DrawImageData has no source rectangle, so a
        // source-cropped mode (Fill) cannot be expressed by narrowing Src like Image/DrawRetainedBitmap
        // does. Instead, convert to an overflowing DESTINATION over the FULL image — bounded by
        // ClipContent (always on for this control) — using the per-axis scale that maps Src back onto
        // Dest. For every other mode Src is already the full image (X=Y=0, W=imgW, H=imgH), so
        // scaleX/scaleY collapse to dest.Width/imgW and dest.Height/imgH exactly, and (baseX, baseY,
        // baseW, baseH) reduces to (dest.X, dest.Y, dest.Width, dest.Height) with no scale applied twice
        // — a no-op, including for Stretch's independent X/Y scale factors.
        float scaleX = dest.Width / src.Width;
        float scaleY = dest.Height / src.Height;
        float baseW = imageWidth * scaleX;
        float baseH = imageHeight * scaleY;
        float centerX = dest.X - src.X * scaleX + baseW / 2f;
        float centerY = dest.Y - src.Y * scaleY + baseH / 2f;

        // Actual size means one image pixel per PHYSICAL pixel, and one logical unit costs uiScale of those.
        // At exactly 1 nothing changes, which keeps monitor 100% / zoom 0 byte-identical to before (no snap).
        bool native = mode == ImageSizeMode.None && uiScale > 0f && uiScale != 1f;
        if (native)
        {
            baseW /= uiScale;
            baseH /= uiScale;
        }

        // Zoom/pan compose AFTER the conversion above, around the base rect's own centre. ImageFit always
        // centers its result on the box, and the conversion preserves that centre, so this matches the
        // original "recompute centered-in-box at the new zoomed size" behaviour bit-for-bit at Zoom=1.
        float width = baseW * zoom;
        float height = baseH * zoom;
        float x = boxX + centerX - width / 2f + panX;
        float y = boxY + centerY - height / 2f + panY;
        if (native)
        {
            x = SnapToDevice(originX + x, uiScale) - originX;
            y = SnapToDevice(originY + y, uiScale) - originY;
        }
        return new DrawRect(x, y, width, height);
    }

    private static float SnapToDevice(float logical, float scale) => MathF.Round(logical * scale) / scale;

    // Same recipe as ColorCheckerboard (T-5.17): 12px cells alternating Surface1/Surface3 with
    // identical partial-cell clamping — delegated so the two never drift.
    private static void DrawCheckerboard(IDrawingContext ctx, Rectangle area) => ColorCheckerboard.Draw(ctx, area, Tokens);

    [ThemeExempt("Image inspection backgrounds represent exact RGB channels independently of the application theme.")]
    private Color? ResolveBackdrop() =>
        Backdrop switch
        {
            ImageBackdrop.Black => Color.Black,
            ImageBackdrop.White => Color.White,
            ImageBackdrop.Red => new Color(255, 0, 0),
            ImageBackdrop.Green => new Color(0, 255, 0),
            ImageBackdrop.Blue => new Color(0, 0, 255),
            ImageBackdrop.Custom => BackdropColor,
            _ => null,
        };

    public override Size MeasureOverride(Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(AuthoredWidth, AuthoredHeight);

        // The picture is drawn into the content box, so the aspect belongs to it: take the border and Padding off the
        // authored side, scale, and put them back on the free side.
        var insets = InflateByBoxInsets(new Size(0, 0));
        if (HasExplicitWidth)
            return new Size(
                AuthoredWidth,
                HasImage ? Scaled(AuthoredWidth - insets.Width, _imgH, _imgW) + insets.Height : AuthoredWidth
            );
        if (HasExplicitHeight)
            return new Size(
                HasImage ? Scaled(AuthoredHeight - insets.Height, _imgW, _imgH) + insets.Width : AuthoredHeight,
                AuthoredHeight
            );
        return available;
    }

    private static int Scaled(int contentSide, int numerator, int denominator) =>
        (int)MathF.Round(Math.Max(0, contentSide) * numerator / (float)denominator);
}
