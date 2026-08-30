namespace Darkraise.Win32UI.Controls;

/// <summary>How the pointer behaves on the canvas.</summary>
public sealed class GraphInteractionOptions : GraphOptionsGroup
{
    private bool _autoPan = true;
    private bool _alignmentGuides = true;
    private CanvasDragMode _canvasDragMode = CanvasDragMode.Marquee;
    private bool _interactive = true;
    private Func<GraphConnection, bool>? _isValidConnection;
    private Func<GraphContextEventArgs, ContextMenu?>? _canvasContextMenu;

    /// <summary>Scroll the viewport while a pointer gesture sits near the canvas edge.</summary>
    public bool AutoPan { get => _autoPan; set => Set(ref _autoPan, value); }

    public bool AlignmentGuides { get => _alignmentGuides; set => Set(ref _alignmentGuides, value); }

    public CanvasDragMode CanvasDragMode { get => _canvasDragMode; set => Set(ref _canvasDragMode, value); }

    public bool Interactive { get => _interactive; set => Set(ref _interactive, value); }

    /// <summary>Final say on whether a proposed link may be created. Runs after structural checks.</summary>
    public Func<GraphConnection, bool>? IsValidConnection { get => _isValidConnection; set => Set(ref _isValidConnection, value); }

    public Func<GraphContextEventArgs, ContextMenu?>? CanvasContextMenu { get => _canvasContextMenu; set => Set(ref _canvasContextMenu, value); }
}
