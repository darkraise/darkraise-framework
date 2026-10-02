namespace Darkraise.Win32UI.Controls;

public sealed class GraphToolbarOptions : GraphOptionsGroup
{
    private Action? _tidy;
    private Action? _openSettings;
    private Action<bool>? _setMinimap;
    private Action<bool>? _setGrid;
    private Action<bool>? _setSnap;
    private bool _readOnly;
    private bool _busy;
    private bool _canSnap = true;
    private bool? _snapEnabled;

    public Action? Tidy
    {
        get => _tidy;
        set => Set(ref _tidy, value);
    }
    public Action? OpenSettings
    {
        get => _openSettings;
        set => Set(ref _openSettings, value);
    }
    public Action<bool>? SetMinimap
    {
        get => _setMinimap;
        set => Set(ref _setMinimap, value);
    }
    public Action<bool>? SetGrid
    {
        get => _setGrid;
        set => Set(ref _setGrid, value);
    }

    /// <summary>Overrides display-coordinate snapping for hosts with their own coordinate and commit rules.</summary>
    public Action<bool>? SetSnap
    {
        get => _setSnap;
        set => Set(ref _setSnap, value);
    }

    public bool? SnapEnabled
    {
        get => _snapEnabled;
        set => Set(ref _snapEnabled, value);
    }
    public bool ReadOnly
    {
        get => _readOnly;
        set => Set(ref _readOnly, value);
    }
    public bool Busy
    {
        get => _busy;
        set => Set(ref _busy, value);
    }
    public bool CanSnap
    {
        get => _canSnap;
        set => Set(ref _canSnap, value);
    }
}
