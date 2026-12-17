namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>One frame of an animated image: premultiplied BGRA8 pixels and how long they show.</summary>
public readonly record struct ImageInspectorFrame(byte[] Pixels, TimeSpan Delay);

/// <summary>A pixel of the inspected image with its colour not premultiplied.</summary>
public readonly record struct ImageInspectorPixel(int X, int Y, byte R, byte G, byte B, byte A);

/// <summary>
/// Shows one image for inspection: fitted or at any zoom from the fit up to 6400%, panned by a drag or the arrow keys,
/// over a checkerboard or a solid backdrop, with lines between its pixels at a high zoom, one channel at a time, and a
/// strip naming the pixel under the pointer. An animated image plays and steps frame by frame. The pixels are
/// premultiplied BGRA8, top-down; the host decodes them and supplies any toolbar.
/// </summary>
/// <remarks>
/// Keys while focused: <c>+</c> and <c>-</c> zoom, <c>0</c> fits, <c>1</c> shows actual size, the arrows pan, Space
/// plays or pauses, <c>.</c> and <c>,</c> step a frame. The wheel zooms about the pointer and a double click switches
/// between fit and actual size.
/// </remarks>
public class ImageInspector : Control, IFrameTickable
{
    // A region narrower than this many device pixels has no room for its number.
    private const float MinimumNumberedWidth = 24f;

    [ThemeExempt("The pivot ring marks one point of image content; its size follows the screen, not the theme's radii.")]
    private const float PivotRadius = 5f;

    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int Vk0 = 0x30;
    private const int Vk1 = 0x31;
    private const int VkNumpad0 = 0x60;
    private const int VkNumpad1 = 0x61;
    private const int VkAdd = 0x6B;
    private const int VkSubtract = 0x6D;
    private const int VkOemPlus = 0xBB;
    private const int VkOemComma = 0xBC;
    private const int VkOemMinus = 0xBD;
    private const int VkOemPeriod = 0xBE;

    private const int DefaultWidth = 320;
    private const int DefaultHeight = 240;

    // Browsers show a frame whose delay is 10 ms or less for 100 ms; files rely on it.
    private const float ShortestDelayMs = 10f;
    private const float StandInDelayMs = 100f;

    // A window that was hidden or stalled must not replay the time it missed.
    private const float LongestTickMs = 1000f;

    private IReadOnlyList<ImageInspectorFrame> _frames = [];
    private int _imageWidth;
    private int _imageHeight;
    private int _loopCount;
    private int _loopsDone;
    private int _frameIndex;
    private float _frameElapsedMs;
    private bool _playing;
    private byte[]? _shown;
    private Detail? _detail;
    private bool _fit = true;
    private InspectorViewport _viewport;
    private ImageBackdrop _backdrop;
    private Color _backdropColor = Color.Black;
    private ImageChannel _channel;
    private bool _showPixelGrid = true;
    private IReadOnlyList<RectI> _regions = [];
    private IReadOnlyList<RegionGuide> _guides = [];
    private bool _showReadout = true;
    private string _emptyText = "";
    private ImageInspectorPixel? _pointerPixel;
    private (int X, int Y)? _pointer;
    private bool _dragging;
    private int _dragX;
    private int _dragY;

    public ImageInspector()
    {
        UsesBoxModel = true;
        Focusable = true;
    }

    /// <summary>Raised when the scale, the fit or the position changed.</summary>
    public event EventHandler? ViewChanged;

    /// <summary>Raised when <see cref="PointerPixel"/> changed.</summary>
    public event EventHandler? PointerPixelChanged;

    /// <summary>Raised when the shown frame or <see cref="IsPlaying"/> changed.</summary>
    public event EventHandler? PlaybackChanged;

    public bool HasImage => _frames.Count > 0;
    public int ImageWidth => _imageWidth;
    public int ImageHeight => _imageHeight;

    /// <summary>What is drawn behind the image.</summary>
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

    /// <summary>The colour of <see cref="ImageBackdrop.Custom"/>.</summary>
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

    /// <summary>Which channels are shown; one channel shows as opaque grey.</summary>
    public ImageChannel Channel
    {
        get => _channel;
        set
        {
            if (!Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            if (_channel == value)
                return;
            _channel = value;
            _shown = null;
            if (_detail is not null)
                _detail.Shown = null;
            Invalidate();
        }
    }

    /// <summary>Whether lines are drawn between the image's pixels once one covers eight device pixels.</summary>
    public bool ShowPixelGrid
    {
        get => _showPixelGrid;
        set
        {
            if (_showPixelGrid == value)
                return;
            _showPixelGrid = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Rectangles of the image, in its pixels, outlined over it and numbered in their order where they are wide enough on
    /// screen: the cuts of a sprite sheet, for one.
    /// </summary>
    public IReadOnlyList<RectI> Regions
    {
        get => _regions;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _regions = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Pivots and nine-slice border lines drawn over the image, in its pixels: the marks of a sprite sheet's sprites, for
    /// one. They are drawn over <see cref="Regions"/>.
    /// </summary>
    public IReadOnlyList<RegionGuide> Guides
    {
        get => _guides;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _guides = value;
            Invalidate();
        }
    }

    /// <summary>Whether the strip with <see cref="ReadoutText"/> and <see cref="ZoomText"/> is shown below the image.</summary>
    public bool ShowReadout
    {
        get => _showReadout;
        set
        {
            if (_showReadout == value)
                return;
            float before = Scale;
            _showReadout = value;
            AfterCanvasChanged(before);
        }
    }

    /// <summary>The text shown while there is no image.</summary>
    public string EmptyText
    {
        get => _emptyText;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_emptyText == value)
                return;
            _emptyText = value;
            Invalidate();
        }
    }

    /// <summary>Whether the whole image is shown and follows the size of the control.</summary>
    public bool IsFit => _fit;

    /// <summary>
    /// Device pixels per image pixel: 1 is actual size. Setting it ends the fit and keeps the centre; the value is held
    /// between the fit (or 6.25% when the fit is larger) and 64.
    /// </summary>
    public float Scale
    {
        get => HasImage ? CurrentViewport(CanvasBox()).Scale : 1f;
        set
        {
            if (!HasImage)
                return;
            ApplyView(fit: false, CurrentViewport(CanvasBox()) with { Scale = HoldScale(value) });
        }
    }

    /// <summary>The scale as a percentage of actual size, such as "50%"; empty without an image.</summary>
    public string ZoomText
    {
        get
        {
            if (!HasImage)
                return "";
            float percent = Scale * 100f;
            bool fraction = percent < 10f && MathF.Abs(percent - MathF.Round(percent)) > 0.05f;
            return percent.ToString(fraction ? "0.#" : "0", CultureInfo.InvariantCulture) + "%";
        }
    }

    /// <summary>The pixel under the pointer, or null when the pointer is not over the image.</summary>
    public ImageInspectorPixel? PointerPixel => _pointerPixel;

    /// <summary>The pixel under the pointer with its colour, or the image's size and frame; empty without an image.</summary>
    public string ReadoutText
    {
        get
        {
            if (!HasImage)
                return "";
            if (_pointerPixel is { } p)
                return string.Create(CultureInfo.InvariantCulture, $"{p.X}, {p.Y} · R {p.R} G {p.G} B {p.B} A {p.A}");
            string size = string.Create(CultureInfo.InvariantCulture, $"{_imageWidth} × {_imageHeight}");
            return FrameCount > 1
                ? string.Create(CultureInfo.InvariantCulture, $"{size} · frame {_frameIndex + 1} of {FrameCount}")
                : size;
        }
    }

    public int FrameCount => _frames.Count;

    /// <summary>The shown frame. Setting it does not pause.</summary>
    public int FrameIndex
    {
        get => _frameIndex;
        set
        {
            if (!HasImage)
                return;
            int index = Math.Clamp(value, 0, FrameCount - 1);
            if (index == _frameIndex)
                return;
            ShowFrame(index);
            PlaybackChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Whether the frames advance by their delays. An image of one frame never plays.</summary>
    public bool IsPlaying
    {
        get => _playing;
        set
        {
            if (_playing == value || (value && FrameCount <= 1))
                return;
            _playing = value;
            if (value)
            {
                // Playing again after the last loop ended starts the loops over.
                _loopsDone = 0;
                RegisterTick();
            }

            PlaybackChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal byte[]? ShownPixelsForTest => HasImage ? Shown : null;

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    // ── Image ──

    /// <summary>Shows a still image, fitted.</summary>
    public void SetImage(byte[] bgraPremultiplied, int width, int height) =>
        SetFrames([new ImageInspectorFrame(bgraPremultiplied, TimeSpan.Zero)], width, height);

    /// <summary>
    /// Shows an image of one or more frames of the same size, fitted; more than one frame starts playing, the loop
    /// count times or for ever when it is 0.
    /// </summary>
    public void SetFrames(IReadOnlyList<ImageInspectorFrame> frames, int width, int height, int loopCount = 0)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (frames.Count == 0)
            throw new ArgumentException("An image has at least one frame.", nameof(frames));
        long needed = (long)width * height * 4;
        foreach (var frame in frames)
        {
            if (frame.Pixels is null || frame.Pixels.Length < needed)
                throw new ArgumentException("A frame holds fewer pixels than the image's size.", nameof(frames));
        }

        _frames = [.. frames];
        _imageWidth = width;
        _imageHeight = height;
        _loopCount = Math.Max(0, loopCount);
        _loopsDone = 0;
        _frameIndex = 0;
        _frameElapsedMs = 0f;
        _playing = _frames.Count > 1;
        _shown = null;
        _detail = null;
        _fit = true;
        _viewport = default;
        if (_playing)
            RegisterTick();
        UpdatePointer();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearImage()
    {
        if (!HasImage)
            return;
        _frames = [];
        _imageWidth = 0;
        _imageHeight = 0;
        _playing = false;
        _frameIndex = 0;
        _shown = null;
        _detail = null;
        _fit = true;
        UpdatePointer();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    private byte[] Shown => _shown ??= ImageChannelView.Extract(_frames[_frameIndex].Pixels, _channel);

    /// <summary>
    /// The part of the image inside the canvas, in image pixels; empty without an image. A host that renders the image
    /// again at <see cref="Scale"/>, such as a vector document, renders this part for <see cref="SetDetail"/>.
    /// </summary>
    public RectD VisibleImageRect
    {
        get
        {
            if (!HasImage)
                return default;
            var canvas = CanvasBox();
            var rect = CurrentViewport(canvas).DrawRect(_imageWidth, _imageHeight, canvas, UiScale);
            if (rect.Width <= 0f || rect.Height <= 0f)
                return default;
            float unit = rect.Width / _imageWidth;
            double left = Math.Clamp((canvas.X - rect.X) / unit, 0, _imageWidth);
            double top = Math.Clamp((canvas.Y - rect.Y) / unit, 0, _imageHeight);
            double right = Math.Clamp((canvas.X + canvas.Width - rect.X) / unit, 0, _imageWidth);
            double bottom = Math.Clamp((canvas.Y + canvas.Height - rect.Y) / unit, 0, _imageHeight);
            return new RectD(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }
    }

    /// <summary>Whether a detail from <see cref="SetDetail"/> is held.</summary>
    public bool HasDetail => _detail is not null;

    /// <summary>The part of the image the held detail covers, in image pixels; null without one.</summary>
    public RectD? DetailRect => _detail?.ImageRect;

    /// <summary>
    /// Draws <paramref name="imageRect"/> of the still image from these pixels instead of the image's own, while that
    /// part covers everything visible: a rendering of the same picture at a finer scale, such as a vector document
    /// rasterised again at the zoom shown. The pixel readout, the grid and the image's size are unchanged. Replaced by
    /// the next detail and dropped by <see cref="SetImage"/>, <see cref="SetFrames"/>, <see cref="ClearImage"/> and
    /// <see cref="ClearDetail"/>.
    /// </summary>
    /// <param name="bgraPremultiplied">Premultiplied BGRA8 rows, top-down, with no padding.</param>
    /// <param name="width">The width of the pixels.</param>
    /// <param name="height">The height of the pixels.</param>
    /// <param name="imageRect">The part of the image they show, in image pixels.</param>
    public void SetDetail(byte[] bgraPremultiplied, int width, int height, RectD imageRect)
    {
        ArgumentNullException.ThrowIfNull(bgraPremultiplied);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (bgraPremultiplied.Length < (long)width * height * 4)
            throw new ArgumentException("The detail holds fewer pixels than its size.", nameof(bgraPremultiplied));
        if (!(imageRect.Width > 0) || !(imageRect.Height > 0))
            throw new ArgumentOutOfRangeException(nameof(imageRect), imageRect, "The detail covers no part of the image.");
        if (!HasImage)
            return;
        _detail = new Detail(bgraPremultiplied, width, height, imageRect);
        Invalidate();
    }

    /// <summary>Drops the detail of <see cref="SetDetail"/>, drawing the image's own pixels again.</summary>
    public void ClearDetail()
    {
        if (_detail is null)
            return;
        _detail = null;
        Invalidate();
    }

    // The held detail is drawn only where it covers the whole visible part: half of it over the scaled image would
    // show a seam, and over a transparent image the two would add up.
    private bool DetailCovers(RectD visible) =>
        _detail is { ImageRect: var cover }
        && visible.Width > 0
        && cover.X <= visible.X + 1e-3
        && cover.Y <= visible.Y + 1e-3
        && cover.X + cover.Width >= visible.X + visible.Width - 1e-3
        && cover.Y + cover.Height >= visible.Y + visible.Height - 1e-3;

    // ── View ──

    public void ZoomToFit()
    {
        if (HasImage)
            ApplyView(fit: true, default);
    }

    public void ZoomToActualSize()
    {
        if (HasImage)
            ApplyView(fit: false, CurrentViewport(CanvasBox()) with { Scale = HoldScale(1f) });
    }

    public void ZoomIn() => StepZoom(larger: true, pointer: false);

    public void ZoomOut() => StepZoom(larger: false, pointer: false);

    /// <summary>Moves the image by logical units; an axis the image does not overflow stays centred.</summary>
    public void PanBy(float dx, float dy)
    {
        if (!HasImage || _fit)
            return;
        var viewport = CurrentViewport(CanvasBox());
        float unit = viewport.Scale / UiScale;
        ApplyView(fit: false, viewport with { CenterX = viewport.CenterX - dx / unit, CenterY = viewport.CenterY - dy / unit });
    }

    /// <summary>Control-local point to image pixel coordinates; false when the point is not over the image.</summary>
    public bool TryViewToImage(float x, float y, out float px, out float py)
    {
        px = 0f;
        py = 0f;
        if (!HasImage)
            return false;
        var box = CanvasBox();
        (px, py) = CurrentViewport(box).ViewToImage(x, y, box, UiScale);
        bool inCanvas = x >= box.X && y >= box.Y && x < box.X + box.Width && y < box.Y + box.Height;
        return inCanvas && px >= 0f && py >= 0f && px < _imageWidth && py < _imageHeight;
    }

    private float UiScale => (OwnerWindow ?? FindOwnerWindow()) is { DpiScale: > 0f } window ? window.DpiScale : 1f;

    private int StripHeight => _showReadout && HasImage ? Tokens.CellSm : 0;

    private Rectangle CanvasBox() => CanvasOf(LocalContentBox());

    private Rectangle CanvasOf(Rectangle content) =>
        new(content.X, content.Y, content.Width, Math.Max(0, content.Height - StripHeight));

    private InspectorViewport CurrentViewport(Rectangle canvas)
    {
        float uiScale = UiScale;
        if (_fit)
        {
            float fit = InspectorViewport.FitScale(_imageWidth, _imageHeight, canvas.Width, canvas.Height, uiScale);
            return new InspectorViewport(fit, _imageWidth / 2f, _imageHeight / 2f);
        }

        return _viewport.Clamp(_imageWidth, _imageHeight, canvas, uiScale);
    }

    private float SmallestScale
    {
        get
        {
            var canvas = CanvasBox();
            float fit = InspectorViewport.FitScale(_imageWidth, _imageHeight, canvas.Width, canvas.Height, UiScale);
            return Math.Min(fit, InspectorViewport.SmallestStep);
        }
    }

    private float HoldScale(float scale) => Math.Clamp(scale, SmallestScale, InspectorViewport.LargestScale);

    private bool CanPan
    {
        get
        {
            if (!HasImage || _fit)
                return false;
            var canvas = CanvasBox();
            float unit = _viewport.Scale / UiScale;
            return _imageWidth * unit > canvas.Width + 0.5f || _imageHeight * unit > canvas.Height + 0.5f;
        }
    }

    private void ApplyView(bool fit, InspectorViewport viewport)
    {
        if (!fit)
            viewport = viewport.Clamp(_imageWidth, _imageHeight, CanvasBox(), UiScale);
        if (fit == _fit && (fit || viewport == _viewport))
            return;
        _fit = fit;
        _viewport = fit ? default : viewport;
        UpdatePointer();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void StepZoom(bool larger, bool pointer)
    {
        if (!HasImage)
            return;
        var canvas = CanvasBox();
        var current = CurrentViewport(canvas);
        float scale = HoldScale(InspectorViewport.NextScale(current.Scale, larger, SmallestScale));
        (float x, float y) =
            pointer && _pointer is { } p ? (p.X, p.Y) : (canvas.X + canvas.Width / 2f, canvas.Y + canvas.Height / 2f);
        ApplyView(fit: false, current.ZoomAt(scale, x, y, _imageWidth, _imageHeight, canvas, UiScale));
    }

    private void AfterCanvasChanged(float scaleBefore)
    {
        if (HasImage && !_fit)
            _viewport = _viewport.Clamp(_imageWidth, _imageHeight, CanvasBox(), UiScale);
        UpdatePointer();
        Invalidate();
        if (HasImage && Scale != scaleBefore)
            ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    // ── Pointer ──

    private void UpdatePointer()
    {
        Cursor = CanPan ? CursorType.SizeAll : CursorType.Arrow;
        ImageInspectorPixel? pixel = null;
        if (_pointer is { } p && TryViewToImage(p.X, p.Y, out float px, out float py))
            pixel = ReadPixel((int)px, (int)py);
        if (pixel == _pointerPixel)
            return;
        _pointerPixel = pixel;
        if (_showReadout)
            Invalidate();
        PointerPixelChanged?.Invoke(this, EventArgs.Empty);
    }

    private ImageInspectorPixel ReadPixel(int x, int y)
    {
        byte[] pixels = _frames[_frameIndex].Pixels;
        int i = (y * _imageWidth + x) * 4;
        byte alpha = pixels[i + 3];
        return new ImageInspectorPixel(
            x,
            y,
            ImageChannelView.Straight(pixels[i + 2], alpha),
            ImageChannelView.Straight(pixels[i + 1], alpha),
            ImageChannelView.Straight(pixels[i], alpha),
            alpha
        );
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && CanPan)
        {
            _dragging = true;
            _dragX = x;
            _dragY = y;
            // A release outside the control must still end the drag.
            if (IsVisualNode)
                CaptureMouse();
        }
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        _pointer = (x, y);
        if (_dragging)
        {
            PanBy(x - _dragX, y - _dragY);
            _dragX = x;
            _dragY = y;
        }

        UpdatePointer();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (_dragging && IsVisualNode)
            ReleaseMouseCapture();
        _dragging = false;
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        _dragging = false;
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        _pointer = null;
        UpdatePointer();
    }

    protected internal override void OnMouseDoubleClick(MouseButton button, int x, int y)
    {
        base.OnMouseDoubleClick(button, x, y);
        if (button != MouseButton.Left || !HasImage)
            return;
        if (_fit)
            ZoomToActualSize();
        else
            ZoomToFit();
    }

    protected internal override bool OnMouseWheel(in MouseWheelInput e)
    {
        if (!HasImage || e.Horizontal || e.Delta == 0)
            return false;
        StepZoom(larger: e.Delta > 0, pointer: true);
        return true;
    }

    // ── Keys ──

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (!HasImage)
            return base.OnKeyDown(keyCode);

        int step = Tokens.CellLg;
        switch (keyCode)
        {
            case VkOemPlus or VkAdd:
                ZoomIn();
                return true;
            case VkOemMinus or VkSubtract:
                ZoomOut();
                return true;
            case Vk0 or VkNumpad0:
                ZoomToFit();
                return true;
            case Vk1 or VkNumpad1:
                ZoomToActualSize();
                return true;
            case VkLeft:
                return PanByKey(step, 0);
            case VkRight:
                return PanByKey(-step, 0);
            case VkUp:
                return PanByKey(0, step);
            case VkDown:
                return PanByKey(0, -step);
            case VkSpace when FrameCount > 1:
                IsPlaying = !IsPlaying;
                return true;
            case VkOemPeriod when FrameCount > 1:
                StepFrame(1);
                return true;
            case VkOemComma when FrameCount > 1:
                StepFrame(-1);
                return true;
            default:
                return base.OnKeyDown(keyCode);
        }
    }

    // An image that fits leaves the arrows to whoever handles them next.
    private bool PanByKey(int dx, int dy)
    {
        if (!CanPan)
            return false;
        PanBy(dx, dy);
        return true;
    }

    // ── Frames ──

    /// <summary>Pauses and shows the frame <paramref name="delta"/> after the shown one, around the ends.</summary>
    public void StepFrame(int delta)
    {
        if (FrameCount <= 1)
            return;
        _playing = false;
        ShowFrame((((_frameIndex + delta) % FrameCount) + FrameCount) % FrameCount);
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowFrame(int index)
    {
        _frameIndex = index;
        _frameElapsedMs = 0f;
        _shown = null;
        UpdatePointer();
        Invalidate();
    }

    private float DelayMs(int index)
    {
        float delay = (float)_frames[index].Delay.TotalMilliseconds;
        return delay <= ShortestDelayMs ? StandInDelayMs : delay;
    }

    private void RegisterTick() => (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (!_playing || FrameCount <= 1)
        {
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
            return;
        }

        float elapsed = _frameElapsedMs + Math.Min(deltaMs, LongestTickMs);
        int index = _frameIndex;
        bool ended = false;
        while (elapsed >= DelayMs(index))
        {
            if (index == FrameCount - 1)
            {
                if (_loopCount > 0 && _loopsDone + 1 >= _loopCount)
                {
                    ended = true;
                    break;
                }

                _loopsDone++;
            }

            elapsed -= DelayMs(index);
            index = (index + 1) % FrameCount;
        }

        bool advanced = index != _frameIndex;
        if (advanced)
            ShowFrame(index);
        _frameElapsedMs = ended ? 0f : elapsed;
        if (ended)
        {
            _playing = false;
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
        }

        if (ended || advanced)
            PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    // ── Paint ──

    protected override BoxStyle ComputeBoxStyle() =>
        new() { ClipContent = true, FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var canvas = CanvasOf(contentArea);
        if (ResolveBackdrop() is { } solid)
            ctx.FillRectangle(canvas.X, canvas.Y, canvas.Width, canvas.Height, solid);
        else
            ColorCheckerboard.Draw(ctx, canvas, Tokens);

        if (!HasImage)
        {
            if (_emptyText.Length > 0)
            {
                ThemeRenderer.DrawText(
                    ctx,
                    _emptyText,
                    Tokens.ForegroundMuted,
                    canvas.X,
                    canvas.Y,
                    canvas.Width,
                    canvas.Height,
                    Tokens.FontSizeMd,
                    Tokens.FontWeightNormal,
                    hAlign: 1,
                    vAlign: 1,
                    wordWrap: true
                );
            }

            return;
        }

        if (_playing)
            RegisterTick();

        float uiScale = UiScale;
        var viewport = CurrentViewport(canvas);
        var rect = viewport.DrawRect(_imageWidth, _imageHeight, canvas, uiScale);
        if (_detail is { } detail && DetailCovers(VisibleImageRect))
        {
            float unit = rect.Width / _imageWidth;
            detail.Shown ??= ImageChannelView.Extract(detail.Pixels, _channel);
            ctx.DrawImageData(
                detail.Shown,
                detail.Width,
                detail.Height,
                rect.X + (float)detail.ImageRect.X * unit,
                rect.Y + (float)detail.ImageRect.Y * unit,
                (float)detail.ImageRect.Width * unit,
                (float)detail.ImageRect.Height * unit,
                BitmapInterpolation.Linear
            );
        }
        else
        {
            var sampling = viewport.Scale > 1f ? BitmapInterpolation.NearestNeighbor : BitmapInterpolation.Linear;
            ctx.DrawImageData(Shown, _imageWidth, _imageHeight, rect.X, rect.Y, rect.Width, rect.Height, sampling);
        }

        if (_showPixelGrid && viewport.Scale >= InspectorViewport.GridScale)
            PaintGrid(ctx, canvas, rect, viewport.Scale / uiScale, 1f / uiScale);

        if (_regions.Count > 0)
            PaintRegions(ctx, canvas, rect, viewport.Scale / uiScale, uiScale, numbers: false);

        if (_guides.Count > 0)
            PaintGuides(ctx, canvas, rect, viewport.Scale / uiScale, uiScale);

        // The numbers go over the guides: a sprite's border line must not run through its number.
        if (_regions.Count > 0)
            PaintRegions(ctx, canvas, rect, viewport.Scale / uiScale, uiScale, numbers: true);

        // Painted after the image and the regions, the strip covers whatever of them reaches below the canvas.
        int strip = contentArea.Height - canvas.Height;
        if (strip > 0)
            PaintStrip(ctx, new Rectangle(contentArea.X, canvas.Y + canvas.Height, contentArea.Width, strip));
    }

    private static void PaintGrid(
        IDrawingContext ctx,
        Rectangle canvas,
        (float X, float Y, float Width, float Height) rect,
        float unit,
        float thickness
    )
    {
        Color line = GridLine();
        float left = Math.Max(rect.X, canvas.X);
        float right = Math.Min(rect.X + rect.Width, canvas.X + canvas.Width);
        float top = Math.Max(rect.Y, canvas.Y);
        float bottom = Math.Min(rect.Y + rect.Height, canvas.Y + canvas.Height);
        if (right <= left || bottom <= top)
            return;

        // Only the pixel edges inside the canvas: the count follows the canvas, not the image.
        const float Slack = 0.001f;
        int lastColumn = (int)MathF.Floor((right - rect.X) / unit + Slack);
        for (int column = (int)MathF.Ceiling((left - rect.X) / unit - Slack); column <= lastColumn; column++)
        {
            float x = rect.X + column * unit;
            ctx.DrawLine(x, top, x, bottom, line, thickness);
        }

        int lastRow = (int)MathF.Floor((bottom - rect.Y) / unit + Slack);
        for (int row = (int)MathF.Ceiling((top - rect.Y) / unit - Slack); row <= lastRow; row++)
        {
            float y = rect.Y + row * unit;
            ctx.DrawLine(left, y, right, y, line, thickness);
        }
    }

    /// <summary>The regions' outlines (<paramref name="numbers"/> false), or their numbers on their plates (true).</summary>
    private void PaintRegions(
        IDrawingContext ctx,
        Rectangle canvas,
        (float X, float Y, float Width, float Height) rect,
        float unit,
        float uiScale,
        bool numbers
    )
    {
        (Color line, Color halo, Color label) = RegionColors();
        float thin = 1f / uiScale;
        float labelHeight = Tokens.FontSizeSm + 4f;
        for (int i = 0; i < _regions.Count; i++)
        {
            RectI region = _regions[i];
            float x = rect.X + region.X * unit;
            float y = rect.Y + region.Y * unit;
            float width = region.Width * unit;
            float height = region.Height * unit;
            // A sheet can hold tens of thousands of cuts: only those reaching into the canvas are drawn.
            if (x >= canvas.X + canvas.Width || y >= canvas.Y + canvas.Height || x + width <= canvas.X || y + height <= canvas.Y)
                continue;

            if (!numbers)
            {
                ctx.DrawRectangle(x, y, width, height, halo, 3f * thin);
                ctx.DrawRectangle(x, y, width, height, line, thin);
                continue;
            }

            if (width * uiScale < MinimumNumberedWidth)
                continue;

            string number = i.ToString(CultureInfo.InvariantCulture);
            float labelWidth = Math.Min(width, number.Length * Tokens.FontSizeSm * 0.6f + 6f);
            ctx.FillRectangle(x, y, labelWidth, Math.Min(labelHeight, height), halo);
            ThemeRenderer.DrawText(
                ctx,
                number,
                label,
                x,
                y,
                labelWidth,
                Math.Min(labelHeight, height),
                Tokens.FontSizeSm,
                Tokens.FontWeightNormal,
                hAlign: 1,
                vAlign: 1
            );
        }
    }

    private void PaintGuides(
        IDrawingContext ctx,
        Rectangle canvas,
        (float X, float Y, float Width, float Height) rect,
        float unit,
        float uiScale
    )
    {
        (Color line, Color halo) = GuideColors();
        float thin = 1f / uiScale;
        float radius = PivotRadius / uiScale;
        foreach (RegionGuide guide in _guides)
        {
            RectI bounds = guide.Bounds;
            float x = rect.X + bounds.X * unit;
            float y = rect.Y + bounds.Y * unit;
            float width = bounds.Width * unit;
            float height = bounds.Height * unit;
            if (x - radius >= canvas.X + canvas.Width || y - radius >= canvas.Y + canvas.Height)
                continue;
            if (x + width + radius <= canvas.X || y + height + radius <= canvas.Y)
                continue;

            float bottom = y + height;
            float right = x + width;
            if (guide.BorderLeft > 0)
                GuideLine(
                    ctx,
                    x + (float)guide.BorderLeft * unit,
                    y,
                    x + (float)guide.BorderLeft * unit,
                    bottom,
                    line,
                    halo,
                    thin
                );
            if (guide.BorderRight > 0)
                GuideLine(
                    ctx,
                    right - (float)guide.BorderRight * unit,
                    y,
                    right - (float)guide.BorderRight * unit,
                    bottom,
                    line,
                    halo,
                    thin
                );
            if (guide.BorderTop > 0)
                GuideLine(ctx, x, y + (float)guide.BorderTop * unit, right, y + (float)guide.BorderTop * unit, line, halo, thin);
            if (guide.BorderBottom > 0)
                GuideLine(
                    ctx,
                    x,
                    bottom - (float)guide.BorderBottom * unit,
                    right,
                    bottom - (float)guide.BorderBottom * unit,
                    line,
                    halo,
                    thin
                );

            if (guide.Pivot is not { } pivot)
                continue;
            float px = rect.X + (float)pivot.X * unit;
            float py = rect.Y + (float)pivot.Y * unit;
            if (
                px + radius <= canvas.X
                || py + radius <= canvas.Y
                || px - radius >= canvas.X + canvas.Width
                || py - radius >= canvas.Y + canvas.Height
            )
                continue;
            ctx.DrawEllipse(px - radius, py - radius, radius * 2f, radius * 2f, halo, 3f * thin);
            ctx.DrawEllipse(px - radius, py - radius, radius * 2f, radius * 2f, line, thin);
            ctx.FillEllipse(px - thin, py - thin, thin * 2f, thin * 2f, line);
        }
    }

    private static void GuideLine(IDrawingContext ctx, float x1, float y1, float x2, float y2, Color line, Color halo, float thin)
    {
        ctx.DrawLine(x1, y1, x2, y2, halo, 3f * thin);
        ctx.DrawLine(x1, y1, x2, y2, line, thin);
    }

    private void PaintStrip(IDrawingContext ctx, Rectangle strip)
    {
        ctx.FillRectangle(strip.X, strip.Y, strip.Width, strip.Height, Tokens.Surface1);
        ctx.FillRectangle(strip.X, strip.Y, strip.Width, 1f, Tokens.Border);

        int pad = Tokens.SpacingSm;
        int zoomWidth = Tokens.Cell * 2;
        int width = strip.Width - pad * 2;
        if (width <= 0)
            return;

        ThemeRenderer.DrawText(
            ctx,
            ZoomText,
            Tokens.ForegroundMuted,
            strip.X + pad,
            strip.Y,
            width,
            strip.Height,
            Tokens.FontSizeSm,
            Tokens.FontWeightNormal,
            hAlign: 2,
            vAlign: 1
        );
        if (width - zoomWidth <= 0)
            return;
        ThemeRenderer.DrawText(
            ctx,
            ReadoutText,
            Tokens.Foreground,
            strip.X + pad,
            strip.Y,
            width - zoomWidth,
            strip.Height,
            Tokens.FontSizeSm,
            Tokens.FontWeightNormal,
            hAlign: 0,
            vAlign: 1,
            trim: true
        );
    }

    [ThemeExempt("Image inspection backgrounds represent exact RGB channels independently of the application theme.")]
    private Color? ResolveBackdrop() =>
        _backdrop switch
        {
            ImageBackdrop.Black => Color.Black,
            ImageBackdrop.White => Color.White,
            ImageBackdrop.Red => new Color(255, 0, 0),
            ImageBackdrop.Green => new Color(0, 255, 0),
            ImageBackdrop.Blue => new Color(0, 0, 255),
            ImageBackdrop.Custom => _backdropColor,
            _ => null,
        };

    [ThemeExempt("The lines between pixels sit on image content, so one mid grey serves every theme and every image.")]
    private static Color GridLine() => new Color(128, 128, 128).WithAlpha(160);

    [ThemeExempt("Guides sit on image content: an amber line over a dark halo reads on any image in any theme.")]
    private static (Color Line, Color Halo) GuideColors() => (new Color(255, 200, 0), new Color(0, 0, 0).WithAlpha(170));

    [ThemeExempt("Region outlines sit on image content: a bright line over a dark halo reads on any image in any theme.")]
    private static (Color Line, Color Halo, Color Label) RegionColors() =>
        (new Color(0, 220, 255), new Color(0, 0, 0).WithAlpha(170), Color.White);

    // ── Focus, layout, theme ──

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        float before = Scale;
        base.ArrangeOverride(bounds);
        AfterCanvasChanged(before);
    }

    public override Size MeasureOverride(Size available) =>
        new(
            HasExplicitWidth ? AuthoredWidth : Math.Min(DefaultWidth, available.Width),
            HasExplicitHeight ? AuthoredHeight : Math.Min(DefaultHeight, available.Height)
        );

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
        Invalidate();
    }

    protected override void OnDisposing()
    {
        _frames = [];
        _shown = null;
        _detail = null;
        base.OnDisposing();
    }

    private sealed class Detail(byte[] pixels, int width, int height, RectD imageRect)
    {
        public byte[] Pixels { get; } = pixels;

        public int Width { get; } = width;

        public int Height { get; } = height;

        public RectD ImageRect { get; } = imageRect;

        // The pixels through the channel shown; null until drawn, and after the channel changes.
        public byte[]? Shown { get; set; }
    }
}
