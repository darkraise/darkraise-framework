namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public partial class NodeGraph
{
    /// <summary>Raised once an annotation drag settles somewhere other than where it started.</summary>
    public event EventHandler<GraphAnnotationBoundsEventArgs>? AnnotationMoved;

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
    }

    private void UpdateAnnotationDrag(int screenX, int screenY)
    {
        if (_annotation is null)
            return;

        float x = _annotationBase.X + (screenX - _annotationStartX) / Viewport.Zoom;
        float y = _annotationBase.Y + (screenY - _annotationStartY) / Viewport.Zoom;
        if (SnapToGrid && SnapGrid.Width > 0 && SnapGrid.Height > 0)
        {
            x = MathF.Round(x / SnapGrid.Width) * SnapGrid.Width;
            y = MathF.Round(y / SnapGrid.Height) * SnapGrid.Height;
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
