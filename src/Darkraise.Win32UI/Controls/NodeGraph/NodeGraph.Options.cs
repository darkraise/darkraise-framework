namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private GraphOptions _options = null!;

    /// <summary>
    /// What the host last asked interactivity to be, ignoring what the read-only guard did about it.
    /// Clearing <see cref="GraphToolbarOptions.ReadOnly"/> restores this rather than assuming true,
    /// so a graph locked for some other reason stays locked. Starts at
    /// <see cref="GraphInteractionOptions.Interactive"/>'s own default.
    /// </summary>
    private bool _interactiveWhenWritable = true;

    /// <summary>
    /// One name per side effect in <see cref="OnOptionChanged"/> — where several properties share
    /// an arm, any one of them stands for the group. Ordered: a panel has to exist before its
    /// position can be forwarded. Properties that fall through to the default arm are left out,
    /// since replaying them would be a no-op.
    /// </summary>
    private static readonly string[] ReconciledOptions =
    [
        nameof(GraphInteractionOptions.Interactive),
        nameof(GraphToolbarOptions.ReadOnly),
        nameof(GraphViewportOptions.DetailFloor),
        nameof(GraphViewportOptions.MinZoom),
        nameof(GraphViewportOptions.MaxZoom),
        nameof(GraphEdgeOptions.SpreadStepEdges),
        nameof(GraphNodeOptions.HandleVisibility),
        nameof(GraphNodeOptions.Chrome),
        nameof(GraphChromeOptions.Background),
        nameof(GraphChromeOptions.ShowZoomControls),
        nameof(GraphChromeOptions.ShowMinimap),
        nameof(GraphChromeOptions.ZoomControlsPosition),
        nameof(GraphChromeOptions.MinimapPosition),
        nameof(GraphChromeOptions.MinimapWidth),
        nameof(GraphCursorOptions.Minimap),
    ];

    /// <summary>
    /// Every configurable behaviour, grouped by concern. Assigning a new instance — a preset, say —
    /// rebinds notification so the control still repaints for the options that used to repaint.
    /// <para/>
    /// It replaces the configuration wholesale rather than merging into it, so a caller swapping a
    /// preset onto a graph it has already configured must carry its own settings across afterwards;
    /// the backdrop, the overlay panels and the canvas context menu all live here and would go with
    /// the old instance. A graph being built rather than reconfigured should take its options at
    /// construction instead — <c>View.NodeGraph(GraphOptions.N8n())</c> — where the ordering hazard
    /// cannot arise.
    /// </summary>
    public GraphOptions Options
    {
        get => _options;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_options, value))
                return;

            // Claim before releasing: a rejected instance must leave the control bound to the one
            // it already had.
            value.BindTo(this, OnOptionChanged);
            _options?.Release();
            _options = value;

            // Subscribing binds future changes; it says nothing about the state that arrived with
            // the instance. Replay every property that owns a side effect so the control reconciles
            // to what was just assigned — otherwise a preset turning the minimap on would set the
            // value and leave the panel unbuilt.
            foreach (var name in ReconciledOptions)
                OnOptionChanged(name);

            Invalidate();
        }
    }

    /// <summary>
    /// Raised after the graph becomes editable or stops being editable, however that happened — the
    /// toolbar's lock, a host write, or the read-only guard refusing one. A host showing lock state
    /// cannot see the option group's own notification, which is internal to the control.
    /// </summary>
    public event Action? InteractivityChanged;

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
                if (Options.Toolbar.ReadOnly && Options.Interaction.Interactive)
                {
                    // Refused, but remembered: the host asked to be editable, and clearing ReadOnly
                    // is what grants it. Without this the refusal is silently forgotten and the
                    // graph stays locked after the lock's own reason is gone.
                    _interactiveWhenWritable = true;
                    Options.Interaction.Interactive = false;
                    break;
                }

                // Only a write that was ALLOWED states what the host wants; one made while read-only
                // is the guard's, not the host's, and must not be mistaken for it.
                if (!Options.Toolbar.ReadOnly)
                    _interactiveWhenWritable = Options.Interaction.Interactive;

                if (!Options.Interaction.Interactive)
                {
                    CancelActiveGesture();

                    // Panning is deliberately not cancelled — a locked graph stays navigable — but the
                    // click-to-clear it armed at press time is a selection change, and locking is meant
                    // to freeze the selection as it stands. Disarm it or the release still clears.
                    _pressClearedSelection = false;
                    CancelDrawAnnotation();
                    CancelLabelEdit();
                }

                // A programmatic write must not leave the lock button painting the opposite state.
                _zoomControls?.SyncState();
                InteractivityChanged?.Invoke();
                break;

            case nameof(GraphViewportOptions.DetailFloor):
                SyncNodeHostBounds();
                Invalidate();
                break;

            case nameof(GraphViewportOptions.MinZoom):
            case nameof(GraphViewportOptions.MaxZoom):
                // A bound that moved past the current zoom leaves the viewport outside the range it
                // is clamped against on every subsequent change; re-clamp it now.
                SetViewport(_viewport);
                break;

            case nameof(GraphEdgeOptions.SpreadStepEdges):
            case nameof(GraphEdgeOptions.RouteAroundObstacles):
            case nameof(GraphEdgeOptions.BundleFanIn):
            case nameof(GraphEdgeOptions.CorridorMargin):
                InvalidateEdgeGeometry();
                Invalidate();
                break;

            case nameof(GraphEdgeOptions.ReconnectGripOffset):
            case nameof(GraphEdgeOptions.ReconnectGripRadius):
            case nameof(GraphEdgeOptions.MinStrokeDevicePixels):
                // A paint-time floor: the routes and the retained stroke geometry stand. Left out of
                // ReconciledOptions like ConnectMode — the Options setter already invalidates once.
                Invalidate();
                break;

            case nameof(GraphNodeOptions.HandleVisibility):
                Invalidate();
                break;

            case nameof(GraphNodeOptions.Chrome):
            case nameof(GraphNodeOptions.LabelPlacement):
            case nameof(GraphNodeOptions.LabelInFootprint):
                // These decide how big a node is, not only how it looks, so a repaint is not enough.
                RemeasureAllContent();
                break;

            case nameof(GraphInteractionOptions.ConnectMode):
            case nameof(GraphInteractionOptions.CenterGripRadius):
                // The affordance is painted, so a live change has to reach the screen. Left out of
                // ReconciledOptions on purpose: the Options setter already invalidates once at the
                // end, so replaying these would only repaint the same frame twice.
                Invalidate();
                break;

            case nameof(GraphChromeOptions.Background):
            case nameof(GraphChromeOptions.GridSpacing):
            case nameof(GraphViewportOptions.SnapGrid):
                // The backdrop is spaced by the snap grid, so a grid change moves the pattern.
                InvalidateBackground();
                break;

            case nameof(GraphChromeOptions.ShowZoomControls):
                if (Options.Chrome.ShowZoomControls)
                {
                    if (_zoomControls is not null)
                        break;

                    _zoomControls = new GraphZoomControls(this);
                    AddPanel(Options.Chrome.ZoomControlsPosition, _zoomControls);
                }
                else if (_zoomControls is not null)
                {
                    RemovePanelHosting(_zoomControls);
                    _zoomControls = null;
                }

                RepositionPanelHosting(_minimap, Options.Chrome.MinimapPosition);
                Invalidate();
                break;

            case nameof(GraphChromeOptions.ZoomControlsPosition):
                RepositionPanelHosting(_zoomControls, Options.Chrome.ZoomControlsPosition);
                RepositionPanelHosting(_minimap, Options.Chrome.MinimapPosition);
                break;

            case nameof(GraphChromeOptions.MinimapPosition):
                RepositionPanelHosting(_minimap, Options.Chrome.MinimapPosition);
                _minimap?.PerformLayout();
                break;

            case nameof(GraphChromeOptions.MinimapWidth):
            case nameof(GraphChromeOptions.MinimapHeight):
            case nameof(GraphChromeOptions.MinimapMarkerInset):
                RepositionPanelHosting(_minimap, Options.Chrome.MinimapPosition);
                _minimap?.Invalidate();
                break;

            case nameof(GraphChromeOptions.ShowMinimap):
                if (Options.Chrome.ShowMinimap)
                {
                    if (_minimap is not null)
                        break;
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

            case nameof(GraphCursorOptions.Minimap):
                // The minimap is a hit-test target of its own, so the slot lives on that control; the
                // other slots are read at resolve time and need no replay.
                if (_minimap is { } minimap)
                {
                    minimap.Cursor = Options.Cursors.Minimap.Type;
                    minimap.CustomCursor = Options.Cursors.Minimap.Custom;
                }
                break;

            case nameof(GraphToolbarOptions.ReadOnly):
                if (Options.Toolbar.ReadOnly)
                {
                    _interactiveWhenWritable = Options.Interaction.Interactive;
                    Options.Interaction.Interactive = false;
                }
                else if (_interactiveWhenWritable)
                {
                    // The lock lifts back to what the host last asked for, not unconditionally to
                    // true: a canvas the host locked for a reason of its own — a load still filling,
                    // a busy state — must stay locked when an unrelated read-only flag clears.
                    Options.Interaction.Interactive = true;
                }
                break;

            default:
                break;
        }
        _zoomControls?.SyncState();
    }

    /// <summary>Called from the constructor before any option is read.</summary>
    private void InitialiseOptions()
    {
        _options = new GraphOptions();
        _options.BindTo(this, OnOptionChanged);
    }
}
