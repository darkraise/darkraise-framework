namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>A directed edge. The sides are hints recorded for metrics; placement assumes the
/// orientation's own exit and entry sides.</summary>
public sealed record LayoutEdge(string SourceId, string TargetId, HandleSide? SourceSide = null, HandleSide? TargetSide = null)
{
    /// <summary>Stable consumer identity used to carry topology metadata back to the rendered edge.</summary>
    public string? Id { get; init; }
}
