namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Where on a node a connection drag may start. One mode is live at a time, per graph, so the press
/// path never has to decide between two competing affordances on the same pixel.
/// </summary>
public enum GraphConnectMode
{
    /// <summary>From a connection handle only: the fixed ports a node declares.</summary>
    Ports,

    /// <summary>From a disc at the node's centre; the rest of the body still drags the node.</summary>
    Center,

    /// <summary>From a band just inside the outline; the interior still drags the node.</summary>
    PerimeterHover,
}
