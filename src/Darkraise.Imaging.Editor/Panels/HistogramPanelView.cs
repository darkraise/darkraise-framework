using System.Globalization;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Primitives;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>The Histogram panel's three pages (spec §6.2).</summary>
public enum HistogramPanelTab
{
    Histogram,
    Navigator,
    Info,
}

/// <summary>
/// The Histogram, Navigator and Info panel (spec §6.2), first in the column. Built once per workspace and following
/// the active document itself, like the Adjustments panel: what it reads is the workspace's canvas, not a document.
/// </summary>
internal static class HistogramPanelView
{
    /// <param name="post">Marshals the engine-thread history notification that refreshes the Navigator.</param>
    /// <param name="delay">The Navigator's 500 ms throttle; a test passes one that completes at once.</param>
    public static HistogramPanelAttachment Attach(
        Panel host,
        CanvasControl canvas,
        IEditorDocuments documents,
        Action<Action> post,
        Func<TimeSpan, CancellationToken, Task>? delay = null
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(post);
        return new HistogramPanelAttachment(host, canvas, documents, post, delay ?? Task.Delay);
    }
}

internal sealed class HistogramPanelAttachment : IDisposable
{
    private static readonly TimeSpan NavigatorThrottle = TimeSpan.FromMilliseconds(500); // metrics-exempt: the spec's refresh interval, a duration not a size

    private readonly Panel _host;
    private readonly CanvasControl _canvas;
    private readonly IEditorDocuments _documents;
    private readonly Action<Action> _post;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly StackPanel _root;
    private readonly Dictionary<HistogramPanelTab, Button> _tabs = [];
    private readonly List<Tooltip> _tooltips = [];
    private readonly StackPanel _histogramPage;
    private readonly HistogramPlot _plot;
    private readonly Label _infoRow;
    private readonly NavigatorView _navigator;
    private readonly StackPanel _infoPage;
    private readonly Label _infoColor;
    private readonly Label _infoSelection;
    private EditorDocument? _document;
    private ColorRgba? _hoverColor;
    private HistogramPanelTab _tab = HistogramPanelTab.Histogram;
    private bool _showing;
    private bool _navigatorPending;
    private bool _navigatorStale = true;
    private bool _disposed;

    public HistogramPanelAttachment(
        Panel host,
        CanvasControl canvas,
        IEditorDocuments documents,
        Action<Action> post,
        Func<TimeSpan, CancellationToken, Task> delay
    )
    {
        _host = host;
        _canvas = canvas;
        _documents = documents;
        _post = post;
        _delay = delay;

        var tabStrip = new Inline { Gap = StackGap.Xs };
        tabStrip.Add(TabButton(HistogramPanelTab.Histogram, IconKind.ChartArea, "Histogram"));
        tabStrip.Add(TabButton(HistogramPanelTab.Navigator, IconKind.Compass, "Navigator"));
        tabStrip.Add(TabButton(HistogramPanelTab.Info, IconKind.Info, "Info"));

        _plot = new HistogramPlot { Height = EditorMetrics.HistogramPlotHeight };
        _infoRow = new Label { FontSizeKind = FontSize.Sm, TextColor = ThemeColor.Muted };
        _histogramPage = new StackPanel { Gap = StackGap.Xs };
        _histogramPage.Add(_plot);
        _histogramPage.Add(_infoRow);

        _navigator = new NavigatorView(canvas, () => _document?.Surface.CanvasSize) { Height = EditorMetrics.NavigatorHeight };

        _infoColor = new Label { FontSizeKind = FontSize.Sm };
        _infoSelection = new Label { FontSizeKind = FontSize.Sm, TextColor = ThemeColor.Muted };
        _infoPage = new StackPanel { Gap = StackGap.Xs };
        _infoPage.Add(_infoColor);
        _infoPage.Add(_infoSelection);

        _root = new StackPanel { Gap = StackGap.Sm };
        _root.Add(tabStrip);
        _root.Add(_histogramPage);
        _root.Add(_navigator);
        _root.Add(_infoPage);

        _canvas.AnalysisUpdated += OnAnalysisUpdated;
        _canvas.HoverChanged += OnHoverChanged;
        _canvas.ViewChanged += OnViewChanged;
        _documents.ActiveChanged += OnActiveChanged;
        _host.Add(_root);
        ShowTab();
        Follow(_documents.Active);
    }

    /// <summary>The page on show. Only the Histogram page asks the canvas to measure frames.</summary>
    public HistogramPanelTab Tab
    {
        get => _tab;
        set
        {
            if (_tab == value)
                return;
            _tab = value;
            ShowTab();
            ApplyRequest();
            UpdateTexts();
            if (value == HistogramPanelTab.Navigator)
                RefreshNavigatorSoon();
        }
    }

    /// <summary>Whether the panel is on screen. The canvas measures frames for it only while it is (spec §6.1).</summary>
    public bool IsShowing
    {
        get => _showing;
        set
        {
            if (_showing == value)
                return;
            _showing = value;
            ApplyRequest();
            if (value)
                RefreshNavigatorSoon();
        }
    }

    /// <summary>The collapsed header's summary (spec §5.3): the colour under the cursor, else the document size.</summary>
    public string Summary { get; private set; } = "";

    public event EventHandler? SummaryChanged;

    internal HistogramPlot PlotForTest => _plot;

    internal NavigatorView NavigatorForTest => _navigator;

    internal string InfoRowForTest => _infoRow.Text;

    internal string InfoColorForTest => _infoColor.Text;

    internal string InfoSelectionForTest => _infoSelection.Text;

    internal Button TabButtonForTest(HistogramPanelTab tab) => _tabs[tab];

    internal bool PageVisibleForTest(HistogramPanelTab tab) =>
        tab switch
        {
            HistogramPanelTab.Histogram => _histogramPage.Visible,
            HistogramPanelTab.Navigator => _navigator.Visible,
            _ => _infoPage.Visible,
        };

    /// <summary>Renders the active document's composite for the Navigator now, without the throttle.</summary>
    internal async Task RefreshNavigatorAsync(CancellationToken ct)
    {
        _navigatorStale = false;
        if (_document?.Surface is not { } surface)
        {
            _navigator.Thumbnail = null;
            return;
        }
        var thumbnail = await surface.RenderCompositeThumbnailAsync(EditorMetrics.NavigatorRender, ct).ConfigureAwait(true);
        if (ct.IsCancellationRequested || !ReferenceEquals(surface, _document?.Surface))
            return;
        _navigator.Thumbnail = thumbnail;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
        _canvas.AnalysisUpdated -= OnAnalysisUpdated;
        _canvas.HoverChanged -= OnHoverChanged;
        _canvas.ViewChanged -= OnViewChanged;
        _documents.ActiveChanged -= OnActiveChanged;
        if (_document is { } document)
            document.Surface.DirtyChanged -= OnDirtyChanged;
        _canvas.RequestAnalysis(this, FrameAnalysisRequest.None);
        _navigator.EndDrag();
        _host.Remove(_root);
    }

    private Button TabButton(HistogramPanelTab tab, IconKind icon, string tip)
    {
        var button = new Button
        {
            Name = "tab:" + tab,
            Icon = icon,
            Variant = ButtonVariant.Ghost,
            Width = EditorMetrics.SmallIconButton,
            Height = EditorMetrics.SmallIconButton,
            IconSize = EditorMetrics.SmallGlyph,
            Command = new RelayCommand(() => Tab = tab),
        };
        _tooltips.Add(new Tooltip { Target = button, Text = tip });
        _tabs[tab] = button;
        return button;
    }

    private void ShowTab()
    {
        foreach (var (tab, button) in _tabs)
            button.Variant = tab == _tab ? ButtonVariant.Secondary : ButtonVariant.Ghost;
        _histogramPage.Visible = _tab == HistogramPanelTab.Histogram;
        _navigator.Visible = _tab == HistogramPanelTab.Navigator;
        _infoPage.Visible = _tab == HistogramPanelTab.Info;
    }

    private void ApplyRequest()
    {
        if (_disposed)
            return;
        // This attachment is its own owner (C13), so the Develop histogram's and the clipping display's requests stay.
        _canvas.RequestAnalysis(
            this,
            _showing && _tab == HistogramPanelTab.Histogram ? FrameAnalysisRequest.Histogram : FrameAnalysisRequest.None
        );
    }

    private void OnAnalysisUpdated(object? sender, EventArgs e) => _plot.CopyFrom(_canvas.LatestAnalysis);

    private void OnHoverChanged(object? sender, EventArgs e)
    {
        _hoverColor = _canvas.HoverDocumentPoint is { } point ? _document?.Surface.Paint.SampleColor(point) : null;
        UpdateTexts();
    }

    private void OnViewChanged(object? sender, EventArgs e) => _navigator.Invalidate();

    private void OnActiveChanged(object? sender, EventArgs e) => Follow(_documents.Active);

    private void Follow(EditorDocument? document)
    {
        if (ReferenceEquals(_document, document))
        {
            UpdateTexts();
            return;
        }
        if (_document is { } previous)
            previous.Surface.DirtyChanged -= OnDirtyChanged;
        _document = document;
        _hoverColor = null;
        _navigator.Thumbnail = null;
        if (document is not null)
            document.Surface.DirtyChanged += OnDirtyChanged;
        UpdateTexts();
        RefreshNavigatorSoon();
    }

    // Engine thread: the history log moved, so the composite the Navigator shows is out of date.
    private void OnDirtyChanged() =>
        _post(() =>
        {
            UpdateTexts();
            RefreshNavigatorSoon();
        });

    private bool NavigatorWanted => _showing && _tab == HistogramPanelTab.Navigator;

    private void RefreshNavigatorSoon()
    {
        _navigatorStale = true;
        if (_disposed || !NavigatorWanted || _navigatorPending)
            return;
        _navigatorPending = true;
        _ = ThrottledNavigatorAsync(_lifetime.Token);
    }

    private async Task ThrottledNavigatorAsync(CancellationToken ct)
    {
        try
        {
            do
            {
                // The first picture is wanted at once; after that, history moves at typing speed and a re-render per
                // move would composite the whole document several times a second.
                if (_navigator.Thumbnail is not null)
                    await _delay(NavigatorThrottle, ct).ConfigureAwait(true);
                await RefreshNavigatorAsync(ct).ConfigureAwait(true);
            } while (_navigatorStale && !_disposed && NavigatorWanted);
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException)
        {
            // A document closing mid-render: the Navigator keeps its last picture and the next move tries again.
        }
        finally
        {
            _navigatorPending = false;
        }
    }

    private void UpdateTexts()
    {
        var surface = _document?.Surface;
        string size = surface is null ? "" : SizeText(surface.CanvasSize);
        string color = _hoverColor is { } c ? Hex(c) : "";
        _infoRow.Text = surface is null ? "" : Join(size, DepthText(surface.Depth), surface.Profile.Name, color);
        _infoColor.Text = _hoverColor is { } hover
            ? string.Create(CultureInfo.InvariantCulture, $"R {hover.R}  G {hover.G}  B {hover.B}  {Hex(hover)}")
            : "Point at the picture to read a color.";
        _infoSelection.Text = surface?.Selection.SelectionBounds is { } bounds
            ? string.Create(CultureInfo.InvariantCulture, $"Selection {bounds.Width} × {bounds.Height} at {bounds.X}, {bounds.Y}")
            : "No selection";

        string summary = color.Length > 0 ? color : size;
        if (summary == Summary)
            return;
        Summary = summary;
        SummaryChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string Join(params string[] parts) => string.Join(" · ", parts.Where(part => part.Length > 0));

    private static string SizeText(SizeI size) => string.Create(CultureInfo.InvariantCulture, $"{size.Width} × {size.Height}");

    private static string DepthText(ColorDepth depth) => depth == ColorDepth.Bpc16 ? "16-bit" : "8-bit";

    private static string Hex(ColorRgba color) =>
        string.Create(CultureInfo.InvariantCulture, $"#{color.R:X2}{color.G:X2}{color.B:X2}");
}

/// <summary>The view's RGB histogram, at view resolution (spec §6.1), captioned "View".</summary>
internal sealed class HistogramPlot : Control
{
    private readonly int[] _red = new int[FrameAnalysisResult.BinCount];
    private readonly int[] _green = new int[FrameAnalysisResult.BinCount];
    private readonly int[] _blue = new int[FrameAnalysisResult.BinCount];
    private readonly int[] _luma = new int[FrameAnalysisResult.BinCount];
    private readonly int[][] _merged =
    [
        new int[FrameAnalysisResult.BinCount],
        new int[FrameAnalysisResult.BinCount],
        new int[FrameAnalysisResult.BinCount],
        new int[FrameAnalysisResult.BinCount],
    ];

    public bool HasData { get; private set; }

    /// <summary>Copies the bins out: the pump reuses the result once a newer one replaces it.</summary>
    public void CopyFrom(FrameAnalysisResult? result)
    {
        HasData = result is { PixelCount: > 0 };
        if (result is not null && HasData)
        {
            result.R.AsSpan().CopyTo(_red);
            result.G.AsSpan().CopyTo(_green);
            result.B.AsSpan().CopyTo(_blue);
            result.Luma.AsSpan().CopyTo(_luma);
        }
        Invalidate();
    }

    internal void PaintForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, Tokens.SurfaceSunken);
        if (HasData)
            PaintBins(ctx, contentArea);
        float inset = Tokens.SpacingXs;
        ThemeRenderer.DrawText(
            ctx,
            "View",
            Tokens.ForegroundSubtle,
            contentArea.X + inset,
            contentArea.Y + inset,
            Math.Max(0, contentArea.Width - (2 * inset)),
            Math.Max(0, contentArea.Height - (2 * inset)),
            Tokens.FontSizeSm
        );
    }

    // Under 256 px wide a bin would be narrower than a pixel and the semi-transparent fills would compound, so
    // neighbouring bins are summed until each drawn bar is at least a pixel wide.
    private void PaintBins(IDrawingContext ctx, Rectangle area)
    {
        int count = Math.Clamp(area.Width, 1, FrameAnalysisResult.BinCount);
        if (count == FrameAnalysisResult.BinCount)
        {
            HistogramPainter.PaintRgb(ctx, area, _red, _green, _blue, _luma, preview: false);
            return;
        }
        Merge(_red, _merged[0], count);
        Merge(_green, _merged[1], count);
        Merge(_blue, _merged[2], count);
        Merge(_luma, _merged[3], count);
        HistogramPainter.PaintRgb(
            ctx,
            area,
            _merged[0].AsSpan(0, count),
            _merged[1].AsSpan(0, count),
            _merged[2].AsSpan(0, count),
            _merged[3].AsSpan(0, count),
            preview: false
        );
    }

    private static void Merge(int[] source, int[] target, int count)
    {
        for (int i = 0; i < count; i++)
        {
            int from = i * source.Length / count;
            int to = (i + 1) * source.Length / count;
            int sum = 0;
            for (int bin = from; bin < to; bin++)
                sum += source[bin];
            target[i] = sum;
        }
    }
}

/// <summary>The document's composite fitted in the box, with the canvas's visible part outlined; dragging pans.</summary>
internal sealed class NavigatorView : Control
{
    private readonly CanvasControl _canvas;
    private readonly Func<SizeI?> _documentSize;
    private ThumbnailBitmap? _thumbnail;
    private byte[]? _premultiplied;
    private bool _dragging;

    public NavigatorView(CanvasControl canvas, Func<SizeI?> documentSize)
    {
        _canvas = canvas;
        _documentSize = documentSize;
        Cursor = CursorType.Hand;
    }

    public ThumbnailBitmap? Thumbnail
    {
        get => _thumbnail;
        set
        {
            _thumbnail = value;
            _premultiplied = value is { HasContent: true } bitmap ? Premultiply(bitmap.Bgra.Span) : null;
            Invalidate();
        }
    }

    internal byte[]? PixelsForTest => _premultiplied;

    /// <summary>Where the document sits inside <paramref name="area"/>: fitted and centred, or null with no document.</summary>
    internal (float X, float Y, float Width, float Height)? ImageRect(Rectangle area)
    {
        if (_documentSize() is not { Width: > 0, Height: > 0 } size || area.Width <= 0 || area.Height <= 0)
            return null;
        float scale = Math.Min((float)area.Width / size.Width, (float)area.Height / size.Height);
        float w = size.Width * scale;
        float h = size.Height * scale;
        return (area.X + ((area.Width - w) / 2f), area.Y + ((area.Height - h) / 2f), w, h);
    }

    /// <summary>The canvas's visible part over the document, clipped to it.</summary>
    internal (float X, float Y, float Width, float Height)? ViewRect(Rectangle area)
    {
        if (ImageRect(area) is not { } image || _documentSize() is not { } size || _canvas.VisibleDocumentRect is not { } visible)
            return null;
        float sx = image.Width / size.Width;
        float sy = image.Height / size.Height;
        float left = Math.Clamp(image.X + (float)(visible.X * sx), image.X, image.X + image.Width);
        float top = Math.Clamp(image.Y + (float)(visible.Y * sy), image.Y, image.Y + image.Height);
        float right = Math.Clamp(image.X + (float)((visible.X + visible.Width) * sx), image.X, image.X + image.Width);
        float bottom = Math.Clamp(image.Y + (float)((visible.Y + visible.Height) * sy), image.Y, image.Y + image.Height);
        return (left, top, right - left, bottom - top);
    }

    internal void PressForTest(int x, int y) => OnMouseDown(MouseButton.Left, x, y);

    internal void DragForTest(int x, int y) => OnMouseMove(x, y);

    internal void ReleaseForTest(int x, int y) => OnMouseUp(MouseButton.Left, x, y);

    internal void CaptureLostForTest() => OnMouseCaptureLost();

    internal void EndDrag()
    {
        _dragging = false;
        if (HasMouseCapture)
            ReleaseMouseCapture();
    }

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, Tokens.SurfaceSunken);
        if (ImageRect(contentArea) is not { } image)
            return;
        if (_premultiplied is { } pixels && _thumbnail is { } thumbnail)
            ctx.DrawImageData(pixels, thumbnail.Width, thumbnail.Height, image.X, image.Y, image.Width, image.Height);
        if (ViewRect(contentArea) is { } view)
            ctx.DrawRectangle(view.X, view.Y, view.Width, view.Height, Tokens.Primary.Base, 1.5f);
    }

    protected override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        _dragging = true;
        CaptureMouse();
        PanTo(x, y);
    }

    protected override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_dragging)
            PanTo(x, y);
    }

    protected override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left || !_dragging)
            return;
        _dragging = false;
        if (HasMouseCapture)
            ReleaseMouseCapture();
    }

    protected override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        _dragging = false;
    }

    private void PanTo(int x, int y)
    {
        if (ImageRect(new Rectangle(0, 0, Width, Height)) is not { } image || _documentSize() is not { } size)
            return;
        double documentX = (x - image.X) * size.Width / image.Width;
        double documentY = (y - image.Y) * size.Height / image.Height;
        _canvas.CenterOn(new PointD(Math.Clamp(documentX, 0, size.Width), Math.Clamp(documentY, 0, size.Height)));
        Invalidate();
    }

    /// <summary>ThumbnailBitmap.Bgra is straight alpha; DrawImageData wants premultiplied.</summary>
    private static byte[] Premultiply(ReadOnlySpan<byte> straight)
    {
        var premultiplied = new byte[straight.Length];
        for (int i = 0; i + 3 < straight.Length; i += 4)
        {
            byte a = straight[i + 3];
            premultiplied[i] = (byte)(straight[i] * a / 255);
            premultiplied[i + 1] = (byte)(straight[i + 1] * a / 255);
            premultiplied[i + 2] = (byte)(straight[i + 2] * a / 255);
            premultiplied[i + 3] = a;
        }
        return premultiplied;
    }
}
