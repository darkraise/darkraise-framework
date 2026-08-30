namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>Camera, grid and zoom bounds.</summary>
public sealed class GraphViewportOptions : GraphOptionsGroup
{
    private bool _snapToGrid;
    private Size _snapGrid = new(15, 15);
    private bool _fitViewOnLoad;
    private float _detailFloor = 20f;
    private float _minZoom = 0.25f;
    private float _maxZoom = 4f;

    public bool SnapToGrid { get => _snapToGrid; set => Set(ref _snapToGrid, value); }

    public Size SnapGrid { get => _snapGrid; set => Set(ref _snapGrid, value); }

    public bool FitViewOnLoad { get => _fitViewOnLoad; set => Set(ref _fitViewOnLoad, value); }

    /// <summary>
    /// Validation lives here, not on the control's forwarder: a consumer writing this group
    /// directly must be held to the same contract as one writing the old property.
    /// </summary>
    public float DetailFloor
    {
        get => _detailFloor;
        set
        {
            if (!float.IsFinite(value) || value < 0f)
                throw new ArgumentOutOfRangeException(nameof(value), value, "The detail floor must be finite and not negative.");
            Set(ref _detailFloor, value);
        }
    }

    /// <summary>
    /// Zoom bounds are validated as a pair by the control, which re-clamps the viewport when either
    /// moves. Setting one directly here stores it; the control's <c>SetZoomRange</c> is what
    /// enforces the pairing, and preset factories set both together.
    /// </summary>
    public float MinZoom { get => _minZoom; set => Set(ref _minZoom, value); }

    public float MaxZoom { get => _maxZoom; set => Set(ref _maxZoom, value); }
}
