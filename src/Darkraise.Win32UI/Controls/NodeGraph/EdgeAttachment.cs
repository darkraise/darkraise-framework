namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Where an edge meets a node. <see cref="Fixed"/> uses the node's handles; <see cref="Perimeter"/>
/// computes the point on the node's outline facing the other end, ignoring handle ids.
/// </summary>
public enum EdgeAttachment
{
    Fixed,
    Perimeter,
}
