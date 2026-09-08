namespace Darkraise.Win32UI.Controls;

/// <summary>Canvas furniture: backdrop, minimap and zoom controls.</summary>
public sealed class GraphChromeOptions : GraphOptionsGroup
{
    private bool _showMinimap;
    private bool _showZoomControls;
    private GraphPanelPosition _zoomControlsPosition = GraphPanelPosition.BottomLeft;
    private GraphPanelPosition _minimapPosition = GraphPanelPosition.BottomRight;
    private GraphBackground _background;
    private int _minimapWidth = 180;
    private int _minimapHeight = 120;
    private float _minimapMarkerInset = 1f;

    public int MinimapWidth
    {
        get => _minimapWidth;
        set => Set(ref _minimapWidth, Math.Clamp(value, 120, 360));
    }

    public int MinimapHeight
    {
        get => _minimapHeight;
        set => Set(ref _minimapHeight, Math.Clamp(value, 80, 240));
    }

    public float MinimapMarkerInset
    {
        get => _minimapMarkerInset;
        set => Set(ref _minimapMarkerInset, float.IsFinite(value) ? Math.Clamp(value, 0f, 4f) : 1f);
    }

    /// <summary>Show the graph overview minimap. Default false.</summary>
    public bool ShowMinimap
    {
        get => _showMinimap;
        set => Set(ref _showMinimap, value);
    }

    /// <summary>Show the zoom in/out, fit-view and lock cluster. Default false.</summary>
    public bool ShowZoomControls
    {
        get => _showZoomControls;
        set => Set(ref _showZoomControls, value);
    }

    /// <summary>Which corner the zoom cluster pins to. Applies immediately.</summary>
    public GraphPanelPosition ZoomControlsPosition
    {
        get => _zoomControlsPosition;
        set => Set(ref _zoomControlsPosition, value);
    }

    /// <summary>Which corner the minimap pins to. Applies immediately.</summary>
    public GraphPanelPosition MinimapPosition
    {
        get => _minimapPosition;
        set => Set(ref _minimapPosition, value);
    }

    /// <summary>
    /// The backdrop pattern, spaced by <see cref="GraphViewportOptions.SnapGrid"/> whether or not
    /// snapping is on. Defaults to <see cref="GraphBackground.None"/>.
    /// </summary>
    public GraphBackground Background
    {
        get => _background;
        set => Set(ref _background, value);
    }
}
