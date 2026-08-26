namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// What the edges will be drawn as, so a layout can leave the right room: orthogonal edges want
/// a channel per arriving edge in the gap before a column; straight edges want no card on the
/// centre-to-centre line; a curve bulges past that line and wants a little more.
/// </summary>
public enum LayoutEdgeStyle
{
    Orthogonal,
    Straight,
    Curved,
}
