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

    public bool SnapToGrid
    {
        get => _snapToGrid;
        set => Set(ref _snapToGrid, value);
    }

    public Size SnapGrid
    {
        get => _snapGrid;
        set => Set(ref _snapGrid, value);
    }

    public bool FitViewOnLoad
    {
        get => _fitViewOnLoad;
        set => Set(ref _fitViewOnLoad, value);
    }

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
    /// The zoom floor. Validated against the stored ceiling, because every viewport change runs the
    /// pair through <see cref="Math.Clamp(float, float, float)"/>, which throws outright on an
    /// inverted range, and because a zero minimum would make the control's screen-to-graph
    /// transform divide by zero. Use <see cref="SetZoomRange"/> to move both at once.
    /// </summary>
    public float MinZoom
    {
        get => _minZoom;
        set => SetZoomRange(value, _maxZoom);
    }

    /// <summary>The zoom ceiling, validated against the stored floor; see <see cref="MinZoom"/>.</summary>
    public float MaxZoom
    {
        get => _maxZoom;
        set => SetZoomRange(_minZoom, value);
    }

    /// <summary>
    /// Move both bounds at once. Assigning them one at a time cannot express a pair that swaps
    /// sides — the intermediate state is inverted, and validation rejects it — so the pair is
    /// validated once and both fields are written before either notification goes out.
    /// </summary>
    internal void SetZoomRange(float min, float max)
    {
        ValidateZoomRange(min, max);

        bool minChanged = _minZoom != min;
        bool maxChanged = _maxZoom != max;
        _minZoom = min;
        _maxZoom = max;

        if (minChanged)
            Raise(nameof(MinZoom));
        if (maxChanged)
            Raise(nameof(MaxZoom));
    }

    internal void SetZoomRangeForTests(float min, float max) => SetZoomRange(min, max);

    private static void ValidateZoomRange(float min, float max)
    {
        if (!float.IsFinite(min) || !float.IsFinite(max))
            throw new ArgumentOutOfRangeException(nameof(min), $"Zoom bounds must be finite, not ({min}, {max}).");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(min);
        ArgumentOutOfRangeException.ThrowIfLessThan(max, min);
    }
}
