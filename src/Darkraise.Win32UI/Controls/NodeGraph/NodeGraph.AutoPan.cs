namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph : IFrameTickable
{
    /// <summary>Scroll the viewport while a pointer gesture sits near the canvas edge. Default true.</summary>
    [Obsolete("Use Options.Interaction.AutoPan. This forwarder will be removed in a future release.")]
    public bool AutoPan
    {
        get => Options.Interaction.AutoPan;
        set => Options.Interaction.AutoPan = value;
    }

    [ThemeExempt("band along the canvas edge, in screen pixels, that triggers auto-pan")]
    internal const float AutoPanMargin = 24f;

    [ThemeExempt("auto-pan speed at the very edge, in screen pixels per second")]
    internal const float AutoPanMaxSpeed = 800f;

    private float _autoPanVx;

    private float _autoPanVy;

    /// <summary>Sub-pixel remainder carried between ticks so a slow pan still moves.</summary>
    private float _autoPanAccX;

    private float _autoPanAccY;

    private int _lastPointerX;

    private int _lastPointerY;

    internal (float X, float Y) AutoPanVelocityForTests => (_autoPanVx, _autoPanVy);

    /// <summary>
    /// Only gestures anchored to graph content pan; a pan gesture is already moving the viewport.
    /// A press still inside its click tolerance (a pending marquee, a midpoint grip that has not
    /// yet inserted its waypoint) does not pan either: the viewport drift would cross the
    /// threshold for the user and turn a click into a sweep or an insert.
    /// </summary>
    private bool ModeAutoPans =>
        _mode switch
        {
            InteractionMode.Marquee => !_marqueePending,
            InteractionMode.DraggingWaypoint => !_waypointInsertPending,
            InteractionMode.DrawingAnnotation => _drawMoved,
            InteractionMode.DraggingNodes
            or InteractionMode.Connecting
            or InteractionMode.Reconnecting
            or InteractionMode.Resizing
            or InteractionMode.DraggingAnnotation
            or InteractionMode.ResizingAnnotation => true,
            _ => false,
        };

    /// <summary>
    /// Speed rises linearly from zero at the inner edge of the margin to <see cref="AutoPanMaxSpeed"/>
    /// at the canvas edge, and stays at maximum beyond it (capture keeps moves flowing outside).
    /// Sign: pointer near the right edge means content must scroll left, so the viewport's X falls.
    /// </summary>
    private static float AxisVelocity(float position, float extent)
    {
        if (position < AutoPanMargin)
            return -MathF.Min(1f, (AutoPanMargin - position) / AutoPanMargin) * AutoPanMaxSpeed;
        if (position > extent - AutoPanMargin)
            return MathF.Min(1f, (position - (extent - AutoPanMargin)) / AutoPanMargin) * AutoPanMaxSpeed;
        return 0f;
    }

    private void TrackAutoPan(int x, int y)
    {
        _lastPointerX = x;
        _lastPointerY = y;

        if (!Options.Interaction.AutoPan || !ModeAutoPans || Width <= 0 || Height <= 0)
        {
            StopAutoPan();
            return;
        }

        float vx = AxisVelocity(x, Width);
        float vy = AxisVelocity(y, Height);
        bool wasMoving = _autoPanVx != 0f || _autoPanVy != 0f;
        _autoPanVx = vx;
        _autoPanVy = vy;

        if (vx == 0f && vy == 0f)
        {
            // Drop the sub-pixel remainder too, or re-entering the opposite edge starts with a
            // wrong-signed carry.
            _autoPanAccX = 0f;
            _autoPanAccY = 0f;
            if (wasMoving)
                StopFrameTicks();
            return;
        }

        if (!wasMoving)
            StartFrameTicks();
    }

    private void StopAutoPan()
    {
        if (_autoPanVx == 0f && _autoPanVy == 0f)
            return;
        _autoPanVx = 0f;
        _autoPanVy = 0f;
        _autoPanAccX = 0f;
        _autoPanAccY = 0f;
        StopFrameTicks();
    }

    /// <summary>
    /// One scheduler tick: scroll by the velocity, then re-apply the live gesture at the pointer's
    /// last screen position. The gesture's screen-space anchors are shifted by the same amount the
    /// content moved, which is exactly the re-baselining the wheel handler does mid-gesture — the
    /// press point travels with the content, so the delta the update computes stays correct.
    /// </summary>
    void IFrameTickable.OnFrameTick(float deltaMs) => OnFrameTick(deltaMs);

    internal void OnFrameTickForTests(float deltaMs) => OnFrameTick(deltaMs);

    private void OnFrameTick(float deltaMs)
    {
        if (!ModeAutoPans || (_autoPanVx == 0f && _autoPanVy == 0f))
        {
            StopAutoPan();
            return;
        }

        float seconds = deltaMs / 1000f;
        _autoPanAccX += _autoPanVx * seconds;
        _autoPanAccY += _autoPanVy * seconds;
        int stepX = (int)_autoPanAccX;
        int stepY = (int)_autoPanAccY;
        _autoPanAccX -= stepX;
        _autoPanAccY -= stepY;
        if (stepX == 0 && stepY == 0)
            return;

        SetViewport(Viewport with { X = Viewport.X - stepX, Y = Viewport.Y - stepY });
        ShiftGestureAnchors(-stepX, -stepY);
        ReapplyGesture(_lastPointerX, _lastPointerY);
    }

    /// <summary>Every screen-space anchor a gesture measures from. Later gestures add theirs here.</summary>
    private void ShiftGestureAnchors(int dx, int dy)
    {
        _pressX += dx;
        _pressY += dy;
        _dragStartX += dx;
        _dragStartY += dy;
        _resizeStartX += dx;
        _resizeStartY += dy;
        _marqueeStartX += dx;
        _marqueeStartY += dy;
        _annotationStartX += dx;
        _annotationStartY += dy;
    }

    private void ReapplyGesture(int x, int y)
    {
        switch (_mode)
        {
            case InteractionMode.DraggingNodes:
                UpdateNodeDrag(x, y);
                break;
            case InteractionMode.Resizing:
                UpdateResize(x, y);
                break;
            case InteractionMode.Marquee:
                UpdateMarquee(x, y);
                break;
            case InteractionMode.Connecting:
            case InteractionMode.Reconnecting:
                UpdateConnection(x, y);
                break;
            case InteractionMode.DraggingWaypoint:
                UpdateWaypointDrag(x, y);
                break;
            case InteractionMode.DraggingAnnotation:
                UpdateAnnotationDrag(x, y);
                break;
            case InteractionMode.ResizingAnnotation:
                UpdateAnnotationResize(x, y);
                break;
            case InteractionMode.DrawingAnnotation:
                UpdateAnnotationDraw(x, y);
                break;
        }
    }
}
