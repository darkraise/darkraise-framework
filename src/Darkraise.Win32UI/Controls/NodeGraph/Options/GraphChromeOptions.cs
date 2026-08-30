namespace Darkraise.Win32UI.Controls;

/// <summary>Canvas furniture: backdrop, minimap and zoom controls.</summary>
public sealed class GraphChromeOptions : GraphOptionsGroup
{
    private bool _showMinimap;
    private bool _showZoomControls;
    private GraphBackground _background;
    private float? _backgroundGap;

    public bool ShowMinimap { get => _showMinimap; set => Set(ref _showMinimap, value); }

    public bool ShowZoomControls { get => _showZoomControls; set => Set(ref _showZoomControls, value); }

    public GraphBackground Background { get => _background; set => Set(ref _background, value); }

    /// <summary>Pattern spacing in graph units. Null tracks the snap grid.</summary>
    public float? BackgroundGap { get => _backgroundGap; set => Set(ref _backgroundGap, value); }
}
