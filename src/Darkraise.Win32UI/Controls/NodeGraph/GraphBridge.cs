namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout.Graph;

/// <summary>A deterministic visual jump marking one unavoidable routed-edge crossing.</summary>
public sealed record GraphBridge(
    string OverEdgeId,
    string UnderEdgeId,
    GraphPoint At,
    float Radius);
