namespace Darkraise.Win32UI.Controls;

/// <summary>How a <see cref="Menu"/> marks a hovered, keyboard-focused or open top-level item.</summary>
public enum MenuItemStyle
{
    /// <summary>A rounded fill inset inside the bar at <c>RadiusSm</c>, so the bar follows the Radius axis.</summary>
    Pill,

    /// <summary>A fill across the item's whole slot, square unless <see cref="Menu.ItemCornerRadius"/> is set.</summary>
    Strip,

    /// <summary>No fill: the label brightens, and the open item is underlined in the accent.</summary>
    Ghost,
}
