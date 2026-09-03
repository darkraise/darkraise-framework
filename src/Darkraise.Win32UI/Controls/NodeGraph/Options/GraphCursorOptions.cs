namespace Darkraise.Win32UI.Controls;

/// <summary>
/// One cursor for one canvas state: a stock <see cref="CursorType"/>, and an optional
/// <see cref="CustomCursor"/> that wins over it when set. The graph writes both to
/// <see cref="Control.Cursor"/> and <see cref="Control.CustomCursor"/> of whichever control the
/// pointer is over.
/// </summary>
public readonly record struct GraphCursor(CursorType Type, CustomCursor? Custom = null);

/// <summary>
/// The cursor for each thing the pointer can rest on or be doing on the canvas. Stock Win32 cursors
/// by default, and no preset writes a slot. The overlay's buttons and the inline label editor are
/// hit-test targets of their own and keep the cursors their controls set (a hand, an I-beam), so
/// they have no slot here.
/// </summary>
public sealed class GraphCursorOptions : GraphOptionsGroup
{
    private GraphCursor _idle = new(CursorType.Arrow);
    private GraphCursor _nodeHover = new(CursorType.Arrow);
    private GraphCursor _nodeDrag = new(CursorType.SizeAll);
    private GraphCursor _pan = new(CursorType.SizeAll);
    private GraphCursor _marquee = new(CursorType.Cross);
    private GraphCursor _port = new(CursorType.Hand);
    private GraphCursor _edge = new(CursorType.Hand);
    private GraphCursor _connectFree = new(CursorType.Cross);
    private GraphCursor _connectValid = new(CursorType.Hand);
    private GraphCursor _connectInvalid = new(CursorType.No);
    private GraphCursor _reconnect = new(CursorType.SizeAll);
    private GraphCursor _waypoint = new(CursorType.SizeAll);
    private GraphCursor _waypointInsert = new(CursorType.Cross);
    private GraphCursor _resizeNS = new(CursorType.SizeNS);
    private GraphCursor _resizeNWSE = new(CursorType.SizeNWSE);
    private GraphCursor _resizeNESW = new(CursorType.SizeNESW);
    private GraphCursor _annotation = new(CursorType.SizeAll);
    private GraphCursor _annotationDrag = new(CursorType.SizeAll);
    private GraphCursor _annotationResizeNWSE = new(CursorType.SizeNWSE);
    private GraphCursor _annotationResizeNESW = new(CursorType.SizeNESW);
    private GraphCursor _draw = new(CursorType.Cross);
    private GraphCursor _minimap = new(CursorType.Hand);

    /// <summary>Blank canvas at rest, in both drag modes: there is no stock open-hand cursor.</summary>
    public GraphCursor Idle
    {
        get => _idle;
        set => Set(ref _idle, value);
    }

    /// <summary>Over a node's body.</summary>
    public GraphCursor NodeHover
    {
        get => _nodeHover;
        set => Set(ref _nodeHover, value);
    }

    /// <summary>While nodes are being dragged, over an attach candidate or not.</summary>
    public GraphCursor NodeDrag
    {
        get => _nodeDrag;
        set => Set(ref _nodeDrag, value);
    }

    /// <summary>While panning, whichever button or mode started the pan, on a locked graph too.</summary>
    public GraphCursor Pan
    {
        get => _pan;
        set => Set(ref _pan, value);
    }

    /// <summary>While a marquee is armed or being swept.</summary>
    public GraphCursor Marquee
    {
        get => _marquee;
        set => Set(ref _marquee, value);
    }

    /// <summary>Over anything a press would start a connection from: a port, the centre disc, the perimeter band or compass grip.</summary>
    public GraphCursor Port
    {
        get => _port;
        set => Set(ref _port, value);
    }

    /// <summary>Over an edge's stroke.</summary>
    public GraphCursor Edge
    {
        get => _edge;
        set => Set(ref _edge, value);
    }

    /// <summary>Connecting or reconnecting with the free end over nothing.</summary>
    public GraphCursor ConnectFree
    {
        get => _connectFree;
        set => Set(ref _connectFree, value);
    }

    /// <summary>Connecting or reconnecting with the free end snapped to a target the drop would accept.</summary>
    public GraphCursor ConnectValid
    {
        get => _connectValid;
        set => Set(ref _connectValid, value);
    }

    /// <summary>Connecting or reconnecting with the free end snapped to a target <see cref="GraphInteractionOptions.IsValidConnection"/> rejects.</summary>
    public GraphCursor ConnectInvalid
    {
        get => _connectInvalid;
        set => Set(ref _connectInvalid, value);
    }

    /// <summary>Over the endpoint grip of a selected, reconnectable edge.</summary>
    public GraphCursor Reconnect
    {
        get => _reconnect;
        set => Set(ref _reconnect, value);
    }

    /// <summary>Over a filled waypoint grip, and while any waypoint is being dragged (a midpoint insert included).</summary>
    public GraphCursor Waypoint
    {
        get => _waypoint;
        set => Set(ref _waypoint, value);
    }

    /// <summary>Over a hollow midpoint grip, which a drag turns into a new waypoint.</summary>
    public GraphCursor WaypointInsert
    {
        get => _waypointInsert;
        set => Set(ref _waypointInsert, value);
    }

    /// <summary>The Top and Bottom resize grips, at rest and while resizing.</summary>
    public GraphCursor ResizeNS
    {
        get => _resizeNS;
        set => Set(ref _resizeNS, value);
    }

    /// <summary>The TopLeft and BottomRight resize grips, at rest and while resizing.</summary>
    public GraphCursor ResizeNWSE
    {
        get => _resizeNWSE;
        set => Set(ref _resizeNWSE, value);
    }

    /// <summary>The TopRight and BottomLeft resize grips, at rest and while resizing.</summary>
    public GraphCursor ResizeNESW
    {
        get => _resizeNESW;
        set => Set(ref _resizeNESW, value);
    }

    /// <summary>Over an annotation's border band or caption band, where a press selects and arms a move.</summary>
    public GraphCursor Annotation
    {
        get => _annotation;
        set => Set(ref _annotation, value);
    }

    /// <summary>While an annotation is being dragged.</summary>
    public GraphCursor AnnotationDrag
    {
        get => _annotationDrag;
        set => Set(ref _annotationDrag, value);
    }

    /// <summary>The TopLeft and BottomRight annotation corners, at rest and while resizing.</summary>
    public GraphCursor AnnotationResizeNWSE
    {
        get => _annotationResizeNWSE;
        set => Set(ref _annotationResizeNWSE, value);
    }

    /// <summary>The TopRight and BottomLeft annotation corners, at rest and while resizing.</summary>
    public GraphCursor AnnotationResizeNESW
    {
        get => _annotationResizeNESW;
        set => Set(ref _annotationResizeNESW, value);
    }

    /// <summary>While a draw-annotation is armed and while the rectangle is being swept.</summary>
    public GraphCursor Draw
    {
        get => _draw;
        set => Set(ref _draw, value);
    }

    /// <summary>Over the minimap panel.</summary>
    public GraphCursor Minimap
    {
        get => _minimap;
        set => Set(ref _minimap, value);
    }
}
