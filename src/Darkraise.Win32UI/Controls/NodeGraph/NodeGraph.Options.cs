namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private GraphOptions _options = null!;

    /// <summary>
    /// Every configurable behaviour, grouped by concern. Assigning a new instance — a preset, say —
    /// rebinds notification so the control still repaints for the options that used to repaint.
    /// </summary>
    public GraphOptions Options
    {
        get => _options;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_options, value))
                return;

            if (_options is { } previous)
                previous.Subscribe(static _ => { });

            _options = value;
            _options.Subscribe(OnOptionChanged);
            Invalidate();
        }
    }

    /// <summary>
    /// Maps an option change to the side effect its old property setter had. The default arm is
    /// load-bearing: most of these properties were inert auto-properties, and inventing a repaint
    /// for them would trip the invalidation counters the suite pins.
    /// </summary>
    private void OnOptionChanged(string name)
    {
        switch (name)
        {
            case nameof(GraphInteractionOptions.Interactive):
                if (!Options.Interaction.Interactive)
                {
                    CancelActiveGesture();

                    // Panning is deliberately not cancelled — a locked graph stays navigable — but the
                    // click-to-clear it armed at press time is a selection change, and locking is meant
                    // to freeze the selection as it stands. Disarm it or the release still clears.
                    _pressClearedSelection = false;
                    _drawAnnotationArmed = false;
                    CancelLabelEdit();
                }

                // A programmatic write must not leave the lock button painting the opposite state.
                _zoomControls?.SyncLockIcon();
                break;

            case nameof(GraphViewportOptions.DetailFloor):
                SyncNodeHostBounds();
                Invalidate();
                break;

            case nameof(GraphEdgeOptions.SpreadStepEdges):
            case nameof(GraphEdgeOptions.RouteAroundObstacles):
            case nameof(GraphEdgeOptions.BundleFanIn):
            case nameof(GraphEdgeOptions.CorridorMargin):
                InvalidateEdgeGeometry();
                Invalidate();
                break;

            case nameof(GraphNodeOptions.HandleVisibility):
                Invalidate();
                break;

            case nameof(GraphChromeOptions.Background):
            case nameof(GraphChromeOptions.BackgroundGap):
                InvalidateBackground();
                break;

            case nameof(GraphChromeOptions.ShowZoomControls):
                if (Options.Chrome.ShowZoomControls)
                {
                    _zoomControls = new GraphZoomControls(this);
                    AddPanel(Options.Chrome.ZoomControlsPosition, _zoomControls);
                }
                else if (_zoomControls is not null)
                {
                    RemovePanelHosting(_zoomControls);
                    _zoomControls = null;
                }

                Invalidate();
                break;

            case nameof(GraphChromeOptions.ZoomControlsPosition):
                RepositionPanelHosting(_zoomControls, Options.Chrome.ZoomControlsPosition);
                break;

            case nameof(GraphChromeOptions.MinimapPosition):
                RepositionPanelHosting(_minimap, Options.Chrome.MinimapPosition);
                break;

            case nameof(GraphChromeOptions.ShowMinimap):
                if (Options.Chrome.ShowMinimap)
                {
                    _minimap = new GraphMinimap(this);
                    AddPanel(Options.Chrome.MinimapPosition, _minimap);
                }
                else if (_minimap is not null)
                {
                    RemovePanelHosting(_minimap);
                    _minimap = null;
                }

                Invalidate();
                break;

            default:
                break;
        }
    }

    /// <summary>Called from the constructor before any option is read.</summary>
    private void InitialiseOptions()
    {
        _options = new GraphOptions();
        _options.Subscribe(OnOptionChanged);
    }
}
