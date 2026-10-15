namespace Darkraise.Win32UI.Controls;

/// <summary>How a <see cref="Collapsible"/>'s title is drawn. Independent of <see cref="CollapsibleHeaderSize"/>.</summary>
public enum CollapsibleHeaderStyle
{
    /// <summary>The title at the body step, bold, in <c>Foreground</c>.</summary>
    Standard,

    /// <summary>A panel-column label: upper case, letter-spaced, at the small step, in <c>ForegroundMuted</c>.</summary>
    Caps,
}
