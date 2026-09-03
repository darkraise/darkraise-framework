namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Where one end of an edge meets its node, for that edge alone. <see cref="Inherit"/> defers to the
/// node's <see cref="EdgeAttachment"/> (and to the graph's connect mode); <see cref="Fixed"/> and
/// <see cref="Perimeter"/> mean what they mean there, so two edges on one node can anchor
/// differently — a step edge at a port, a straight edge anywhere on the outline.
/// </summary>
public enum EdgeAttachmentOverride
{
    Inherit,
    Fixed,
    Perimeter,
}
