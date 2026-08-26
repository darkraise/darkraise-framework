namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// A node to lay out. <see cref="ParentId"/> attaches it to another node: an attached node is never
/// placed by a layout, it rides along at <see cref="Offset"/> from its parent's top-left, and its
/// box is part of its anchor's footprint. <see cref="Offset"/> is ignored for an anchor.
/// </summary>
public sealed record LayoutNode(
    string Id,
    GraphSize Size,
    string? ParentId = null,
    GraphPoint Offset = default,
    GraphRect? Clearance = null)
{
    /// <summary>The relative rectangle a layout must keep clear for this node's presentation.</summary>
    public GraphRect OwnClearance => Clearance ?? new GraphRect(0f, 0f, Size.Width, Size.Height);
}
