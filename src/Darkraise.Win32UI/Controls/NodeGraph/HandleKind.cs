namespace Darkraise.Win32UI.Controls;

/// <summary>Which end of a connection a handle can serve.</summary>
public enum HandleKind
{
    Source,
    Target,

    /// <summary>
    /// Either end: a drag may start here (the edge then runs out of it) or finish here. One such
    /// handle per side replaces a Source/Target pair sitting on the same point, and paints as one dot.
    /// </summary>
    Both,
}
