namespace Darkraise.Win32UI.Controls;

/// <summary>
/// How much box a node carries around its content. Chrome is a paint-time decision that also
/// decides what the node reserves for it: dropping the box has to drop the padding and the minimum
/// too, or a node with no visible card would still occupy a card-sized hole in the layout.
/// </summary>
public enum NodeChrome
{
    /// <summary>A card: a surface, a border, and the theme's container padding around the content.</summary>
    Box,

    /// <summary>No card. Zero padding and no minimum, so the content alone decides the footprint.</summary>
    None,
}
