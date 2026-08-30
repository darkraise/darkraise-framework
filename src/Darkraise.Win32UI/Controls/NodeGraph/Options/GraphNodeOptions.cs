namespace Darkraise.Win32UI.Controls;

/// <summary>Graph-wide node defaults. Phases 2-3 add Chrome, Padding, MinSize and LabelInFootprint.</summary>
public sealed class GraphNodeOptions : GraphOptionsGroup
{
    private GraphHandleVisibility _handleVisibility;

    public GraphHandleVisibility HandleVisibility { get => _handleVisibility; set => Set(ref _handleVisibility, value); }
}
