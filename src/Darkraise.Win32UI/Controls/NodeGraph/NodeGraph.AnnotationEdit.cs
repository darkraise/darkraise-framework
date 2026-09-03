namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>The four corner grips of a selected, resizable annotation. No mid-edge grips: the border band already selects, and corners resize both axes.</summary>
public enum GraphAnnotationHandle
{
    TopLeft,
    TopRight,
    BottomRight,
    BottomLeft,
}

public partial class NodeGraph
{
    /// <summary>Raised once an annotation drag settles somewhere other than where it started.</summary>
    public event EventHandler<GraphAnnotationBoundsEventArgs>? AnnotationMoved;

    /// <summary>Raised once an annotation resize settles with different bounds.</summary>
    public event EventHandler<GraphAnnotationBoundsEventArgs>? AnnotationResized;

    [ThemeExempt("smallest annotation a resize gesture can produce, in graph units")]
    internal const float AnnotationMinSize = 40f;

    private GraphAnnotationHandle _annotationHandle;

    internal static GraphPoint AnnotationHandlePosition(GraphAnnotation annotation, GraphAnnotationHandle handle) =>
        handle switch
        {
            GraphAnnotationHandle.TopLeft => new GraphPoint(annotation.X, annotation.Y),
            GraphAnnotationHandle.TopRight => new GraphPoint(annotation.X + annotation.Width, annotation.Y),
            GraphAnnotationHandle.BottomRight => new GraphPoint(
                annotation.X + annotation.Width,
                annotation.Y + annotation.Height
            ),
            _ => new GraphPoint(annotation.X, annotation.Y + annotation.Height),
        };

    /// <summary>A corner grip of the selected annotation under a screen point. Same pick radius as a node's resize grips.</summary>
    internal (GraphAnnotation Annotation, GraphAnnotationHandle Handle)? AnnotationHandleAt(float screenX, float screenY)
    {
        if (!Options.Interaction.Interactive || _selectedAnnotation is not { Visible: true, Resizable: true } annotation)
            return null;

        var p = ScreenToGraph(screenX, screenY);
        foreach (var handle in Enum.GetValues<GraphAnnotationHandle>())
        {
            var centre = AnnotationHandlePosition(annotation, handle);
            float dx = p.X - centre.X;
            float dy = p.Y - centre.Y;
            if (dx * dx + dy * dy <= ResizeHandleHitRadius * ResizeHandleHitRadius)
                return (annotation, handle);
        }

        return null;
    }

    private void BeginAnnotationResize(GraphAnnotation annotation, GraphAnnotationHandle handle, int screenX, int screenY)
    {
        _annotation = annotation;
        _annotationHandle = handle;
        _annotationOrigin = annotation.Bounds;
        _annotationBase = _annotationOrigin;
        _annotationStartX = screenX;
        _annotationStartY = screenY;
        _pressX = screenX;
        _pressY = screenY;
        _gestureButton = MouseButton.Left;
        _mode = InteractionMode.ResizingAnnotation;
        CaptureMouse();
        ApplyCursor(AnnotationResizeCursorFor(handle), null);
    }

    /// <summary>Same edge arithmetic as <see cref="UpdateResize"/>: move only the grabbed corner's two edges, snap them, clamp them against the anchored ones.</summary>
    private void UpdateAnnotationResize(int screenX, int screenY)
    {
        if (_annotation is null)
            return;

        float dx = (screenX - _annotationStartX) / Viewport.Zoom;
        float dy = (screenY - _annotationStartY) / Viewport.Zoom;
        float left = _annotationBase.X;
        float top = _annotationBase.Y;
        float right = _annotationBase.Right;
        float bottom = _annotationBase.Bottom;

        bool movesLeft = _annotationHandle is GraphAnnotationHandle.TopLeft or GraphAnnotationHandle.BottomLeft;
        bool movesTop = _annotationHandle is GraphAnnotationHandle.TopLeft or GraphAnnotationHandle.TopRight;

        if (movesLeft)
            left += dx;
        else
            right += dx;
        if (movesTop)
            top += dy;
        else
            bottom += dy;

        if (Options.Viewport.SnapToGrid && Options.Viewport.SnapGrid.Width > 0 && Options.Viewport.SnapGrid.Height > 0)
        {
            if (movesLeft)
                left = MathF.Round(left / Options.Viewport.SnapGrid.Width) * Options.Viewport.SnapGrid.Width;
            else
                right = MathF.Round(right / Options.Viewport.SnapGrid.Width) * Options.Viewport.SnapGrid.Width;
            if (movesTop)
                top = MathF.Round(top / Options.Viewport.SnapGrid.Height) * Options.Viewport.SnapGrid.Height;
            else
                bottom = MathF.Round(bottom / Options.Viewport.SnapGrid.Height) * Options.Viewport.SnapGrid.Height;
        }

        // An annotation created smaller than the minimum keeps its size until the user grows it;
        // the clamp must not jump it to 40 on the first move.
        float minWidth = MathF.Min(AnnotationMinSize, _annotationOrigin.Width);
        float minHeight = MathF.Min(AnnotationMinSize, _annotationOrigin.Height);
        if (movesLeft)
            left = MathF.Min(left, right - minWidth);
        else
            right = MathF.Max(right, left + minWidth);
        if (movesTop)
            top = MathF.Min(top, bottom - minHeight);
        else
            bottom = MathF.Max(bottom, top + minHeight);

        _annotation.SetBounds(new GraphBounds(left, top, right - left, bottom - top));
    }

    private void EndAnnotationResize()
    {
        var annotation = _annotation;
        var from = _annotationOrigin;
        ResetAnnotationGesture();
        if (annotation is not null && annotation.Bounds != from)
            AnnotationResized?.Invoke(this, new GraphAnnotationBoundsEventArgs(annotation, from, annotation.Bounds));
    }

    private void CancelAnnotationResize()
    {
        _annotation?.SetBounds(_annotationOrigin);
        ResetAnnotationGesture();
    }

    private GraphAnnotation? _annotation;

    /// <summary>Bounds at press time: Escape restores them and the events report them as From.</summary>
    private GraphBounds _annotationOrigin;

    /// <summary>Bounds the current screen delta is measured against; a mid-gesture wheel or auto-pan tick moves it.</summary>
    private GraphBounds _annotationBase;

    private int _annotationStartX;

    private int _annotationStartY;

    /// <summary>
    /// The selected annotation when the point is anywhere inside it. Only a SELECTED annotation
    /// claims its interior: unselected, the interior stays free for the marquee and pan gestures
    /// that start on what is visually blank canvas — see <see cref="AnnotationAt"/>.
    /// </summary>
    private GraphAnnotation? SelectedAnnotationBodyAt(float screenX, float screenY)
    {
        if (_selectedAnnotation is not { Visible: true } annotation)
            return null;
        var p = ScreenToGraph(screenX, screenY);
        bool inside =
            p.X >= annotation.X
            && p.X <= annotation.X + annotation.Width
            && p.Y >= annotation.Y
            && p.Y <= annotation.Y + annotation.Height;
        return inside ? annotation : null;
    }

    /// <summary>Selection is immediate, the drag is armed and waits for the click tolerance, exactly like a node press.</summary>
    private void PressAnnotation(GraphAnnotation annotation, int screenX, int screenY)
    {
        SelectAnnotation(annotation);
        if (!annotation.Movable)
        {
            _mode = InteractionMode.None;
            return;
        }

        _annotation = annotation;
        _gestureButton = MouseButton.Left;
        _pressX = screenX;
        _pressY = screenY;
        _mode = InteractionMode.AnnotationPressPending;
        CaptureMouse();
    }

    private void BeginAnnotationDrag()
    {
        if (_annotation is null)
            return;
        _annotationOrigin = _annotation.Bounds;
        _annotationBase = _annotationOrigin;
        _annotationStartX = _pressX;
        _annotationStartY = _pressY;
        _mode = InteractionMode.DraggingAnnotation;
        ApplyCursor(Options.Cursors.AnnotationDrag, null);
    }

    private void UpdateAnnotationDrag(int screenX, int screenY)
    {
        if (_annotation is null)
            return;

        float x = _annotationBase.X + (screenX - _annotationStartX) / Viewport.Zoom;
        float y = _annotationBase.Y + (screenY - _annotationStartY) / Viewport.Zoom;
        if (Options.Viewport.SnapToGrid && Options.Viewport.SnapGrid.Width > 0 && Options.Viewport.SnapGrid.Height > 0)
        {
            x = MathF.Round(x / Options.Viewport.SnapGrid.Width) * Options.Viewport.SnapGrid.Width;
            y = MathF.Round(y / Options.Viewport.SnapGrid.Height) * Options.Viewport.SnapGrid.Height;
        }

        _annotation.X = x;
        _annotation.Y = y;
    }

    private void EndAnnotationDrag()
    {
        var annotation = _annotation;
        var from = _annotationOrigin;
        ResetAnnotationGesture();
        if (annotation is not null && annotation.Bounds != from)
            AnnotationMoved?.Invoke(this, new GraphAnnotationBoundsEventArgs(annotation, from, annotation.Bounds));
    }

    private void CancelAnnotationDrag()
    {
        if (_mode == InteractionMode.DraggingAnnotation)
            _annotation?.SetBounds(_annotationOrigin);
        ResetAnnotationGesture();
    }

    private void ResetAnnotationGesture()
    {
        _annotation = null;
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
        Invalidate();
    }

    /// <summary>Re-baseline after a wheel zoom or an auto-pan step, mirroring the node-drag handling.</summary>
    private void RebaselineAnnotationGesture(int screenX, int screenY)
    {
        if (_annotation is null)
            return;
        _annotationStartX = screenX;
        _annotationStartY = screenY;
        _annotationBase = _annotation.Bounds;
    }

    private bool IsStillInGraph(GraphAnnotation annotation) => ReferenceEquals(Annotations[annotation.Id], annotation);
}
