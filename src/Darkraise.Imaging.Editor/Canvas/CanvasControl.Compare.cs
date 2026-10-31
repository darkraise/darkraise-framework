using System.Collections.Immutable;
using System.ComponentModel;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Viewports;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Canvas;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>The Develop compare half of the canvas (spec §6.5): the before capture, its bitmap, the split's divider.</summary>
public sealed partial class CanvasControl
{
    private CompareCapture? _compareCapture;
    private RetainedBitmap? _beforeBitmap;
    private int _beforeRevision = -1;
    private bool _dividerDragging;
    private bool _dividerHover;
    private (byte[] Pixels, CompareCapture Source, int Revision)? _beforeImage;

    /// <summary>
    /// The develop compare badge: the caption to show while the canvas is displaying something other
    /// than the person's edit, or null while it is showing the edit. Read per paint rather than
    /// cached, so it cannot latch on after compare goes back off.
    /// </summary>
    public Func<string?>? CompareBadge { get; set; }

    /// <summary>
    /// The Develop session's before-frame capture while a session is on screen, else null (spec §6.5). Set and
    /// cleared by <see cref="DevelopSessionCoordinator"/> beside <see cref="CompareBadge"/>. Every frame passes
    /// through it before it is presented, and every re-spec tells it the after side moved.
    ///
    /// <para>Attaching one repaints. Clearing one repaints nothing of its own: the coordinator clears it on its way to
    /// ending a session, where an early repaint would show a stale picture under chrome that has already gone (see its
    /// <c>DetachPanel</c>). Only a side-by-side layout, which took the engine viewport back from the right pane, re-specs
    /// and so repaints.</para>
    /// </summary>
    internal CompareCapture? CompareCapture
    {
        get => _compareCapture;
        set
        {
            if (ReferenceEquals(_compareCapture, value))
                return;
            _compareCapture = value;
            // A new capture counts its revisions from one again, so the old one's upload would pass for the new frame.
            // Released rather than only marked stale, so a capture cleared at a session's end leaves no GPU bitmap
            // behind (editor spec §6.5: compare costs nothing otherwise).
            ReleaseBeforeBitmap();
            OnCompareLayoutChanged(repaint: value is not null);
        }
    }

    /// <summary>The split's divider as a fraction of the viewport width (spec §6.5). Per canvas, not persisted.</summary>
    internal double CompareDivider { get; private set; } = 0.5;

    /// <summary>The compare layout in force: the document's own while a Develop session is on screen, else Single.</summary>
    private DevelopCompareView ActiveCompareView =>
        _compareCapture is not null && _workspace is { } workspace ? workspace.CompareView : DevelopCompareView.Single;

    private CompareLayout CompareGeometry => CompareLayout.For(ControlPhysicalSize, ActiveCompareView, CompareDivider);

    private SizeI ControlPhysicalSize
    {
        get
        {
            var scale = DpiScale;
            return new SizeI((int)MathF.Round(Width * scale), (int)MathF.Round(Height * scale));
        }
    }

    private int Dip(int physical) => (int)MathF.Round(physical / DpiScale);

    /// <summary>The side-by-side pane the current press landed in; a drag keeps its pane across the gutter.</summary>
    private bool? _pressInRightPane;

    /// <summary>
    /// A control-local x as the viewport sees it. Only side by side moves anything: the right pane is the viewport,
    /// and the left pane shows the same document region, so a press there lands on the same document point.
    /// A press latches its pane, and the moves and release of that drag keep it.
    /// </summary>
    private int ToViewportX(int x, bool press = false)
    {
        var geometry = CompareGeometry;
        if (geometry.View != DevelopCompareView.SideBySide)
            return x;
        int offset = Dip(geometry.ViewportOffset);
        if (press)
            _pressInRightPane = x >= offset;
        if (_pressInRightPane ?? x >= offset)
            return x - offset;
        // The gutter shows no picture: a point on it is the before pane's last visible column, never one past the
        // viewport (at an even width the gutter covers that pane's last column, so the point lands one left of it).
        int gutter = Dip(geometry.Divider);
        return x >= gutter && x < offset ? gutter - 1 : x;
    }

    private Rectangle ViewportArea(Rectangle contentArea, CompareLayout geometry)
    {
        if (geometry.View != DevelopCompareView.SideBySide)
            return contentArea;
        int offset = Dip(geometry.ViewportOffset);
        return new Rectangle(contentArea.X + offset, contentArea.Y, contentArea.Width - offset, contentArea.Height);
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorDocument.CompareView))
            OnCompareLayoutChanged(repaint: true);
        else if (e.PropertyName == nameof(EditorDocument.ReadOnlyReason))
            RefreshCursor();
    }

    /// <summary>
    /// Side by side changes the engine viewport, so it is re-specced, or refitted for a picture still sitting where a
    /// fit put it, exactly as a resize would be. Single and Split share the whole canvas and only repaint.
    /// </summary>
    private void OnCompareLayoutChanged(bool repaint)
    {
        // No pointer moves when the layout changes under it, so a divider that has gone would keep its resize cursor.
        if (_dividerHover && CompareGeometry.View != DevelopCompareView.Split)
        {
            _dividerHover = false;
            RefreshCursor();
        }
        if (_workspace is not { } workspace)
            return;
        if (PhysicalSize != _specViewport)
        {
            try
            {
                if (workspace.ViewIsAutoFit)
                {
                    FitToWindow();
                }
                else
                {
                    RespecViewport();
                    Invalidate();
                }
            }
            catch (ObjectDisposedException)
            {
                // The session clears the capture as its document closes; no engine is left to re-spec, and the
                // canvas is about to show another document. RespecViewport recorded the new size in _specViewport
                // before the engine refused, so this layout is not retried; the repoint that follows re-specs from
                // scratch, since Release clears _specViewport.
            }
            return;
        }
        if (repaint)
            Invalidate();
    }

    private bool TryBeginDividerDrag(MouseButton button, int x)
    {
        if (button != MouseButton.Left || ActiveGesture is not null || _input.SpaceHeld || _input.IsPanning)
            return false;
        if (!CompareGeometry.NearDivider(x * DpiScale))
            return false;
        _dividerDragging = true;
        CaptureMouse();
        RefreshCursor();
        return true;
    }

    /// <summary>
    /// The before frame, uploaded from the capture's CPU copy into a second retained bitmap. Created here because a
    /// retained bitmap can only be made inside a paint; re-uploaded on a new capture or after device loss.
    /// </summary>
    private RetainedBitmap? EnsureBeforeBitmap(IDrawingContext ctx, CompareCapture capture)
    {
        var size = capture.FrameSize;
        if (_beforeBitmap is { } owned && !ctx.CanDrawRetainedBitmap(owned))
            return null;
        if (_beforeBitmap is null || _beforeBitmap.Width != size.Width || _beforeBitmap.Height != size.Height)
        {
            ReleaseBeforeBitmap();
            RetainedBitmap fresh;
            try
            {
                fresh = ctx.CreateRetainedBitmap(size.Width, size.Height);
            }
            catch (Exception ex)
                when (ex is NotSupportedException or ArgumentOutOfRangeException or COMException or OutOfMemoryException)
            {
                return null;
            }
            fresh.ContentLost += OnBeforeBitmapContentLost;
            _beforeBitmap = fresh;
        }
        if (_beforeRevision != capture.Revision)
        {
            try
            {
                _beforeBitmap.CopyFromMemory(capture.Pixels, capture.Stride, 0, 0, size.Width, size.Height);
            }
            catch (DrawingBackendException)
            {
                return null;
            }
            _beforeRevision = capture.Revision;
        }
        return _beforeBitmap;
    }

    private void OnBeforeBitmapContentLost()
    {
        _beforeRevision = -1;
        Invalidate();
    }

    private void ReleaseBeforeBitmap()
    {
        if (_beforeBitmap is not { } bitmap)
            return;
        bitmap.ContentLost -= OnBeforeBitmapContentLost;
        bitmap.Dispose();
        _beforeBitmap = null;
        _beforeRevision = -1;
    }

    /// <summary>
    /// The cached before frame into <paramref name="frameArea"/>, clipped to <paramref name="clipArea"/>, offset by
    /// any pan since it was captured, and dimmed while it is stale.
    /// </summary>
    private void PaintBefore(IDrawingContext ctx, Rectangle frameArea, Rectangle clipArea)
    {
        if (_workspace is not { } workspace || _compareCapture is not { HasFrame: true, Enabled: true } capture)
            return;
        var bitmap = EnsureBeforeBitmap(ctx, capture);
        // A context that cannot hold the before bitmap (an offscreen capture) draws the capture's pixels instead.
        var image = bitmap is null && _keepPresentedFrameCopy ? BeforeImage(capture) : null;
        if (bitmap is null && image is null)
            return;
        var offset = capture.View is { } captured
            ? workspace.View.TranslationFrom(captured) ?? new PointD(0, 0)
            : new PointD(0, 0);
        float x = frameArea.X + (float)(offset.X / DpiScale);
        float y = frameArea.Y + (float)(offset.Y / DpiScale);
        var interpolation =
            workspace.View.Scale > CrispAboveScale ? BitmapInterpolation.NearestNeighbor : BitmapInterpolation.Linear;
        var clip = ctx.SaveState();
        ctx.SetClip(clipArea.X, clipArea.Y, clipArea.Width, clipArea.Height);
        if (bitmap is not null)
            ctx.DrawRetainedBitmap(
                bitmap,
                x,
                y,
                frameArea.Width,
                frameArea.Height,
                0,
                0,
                capture.FrameSize.Width,
                capture.FrameSize.Height,
                interpolation
            );
        else
            ctx.DrawImageData(
                image!,
                capture.FrameSize.Width,
                capture.FrameSize.Height,
                x,
                y,
                frameArea.Width,
                frameArea.Height,
                interpolation
            );
        if (!capture.IsCurrent)
            ctx.FillRectangle(clipArea.X, clipArea.Y, clipArea.Width, clipArea.Height, ComparePainter.StaleDim);
        ctx.RestoreState(clip);
    }

    // The capture's before frame, tightly packed. A new array per capture revision: DrawImageData may cache its upload
    // against the array reference.
    private byte[]? BeforeImage(CompareCapture capture)
    {
        if (_beforeImage is { } kept && ReferenceEquals(kept.Source, capture) && kept.Revision == capture.Revision)
            return kept.Pixels;
        var size = capture.FrameSize;
        int rowBytes = size.Width * 4;
        var source = capture.Pixels;
        if (capture.Stride < rowBytes || source.Length < ((long)capture.Stride * (size.Height - 1)) + rowBytes)
            return null;
        var pixels = new byte[rowBytes * size.Height];
        for (int row = 0; row < size.Height; row++)
            source.Slice(row * capture.Stride, rowBytes).CopyTo(pixels.AsSpan(row * rowBytes, rowBytes));
        _beforeImage = (pixels, capture, capture.Revision);
        return pixels;
    }
}
