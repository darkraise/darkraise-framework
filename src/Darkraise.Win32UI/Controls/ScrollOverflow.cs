namespace Darkraise.Win32UI.Controls;

/// <summary>Which axes a <see cref="ScrollViewer"/> scrolls (CSS overflow semantics). Content is always
/// clipped to the viewport; this only controls scrolling and scrollbar visibility.</summary>
public enum ScrollOverflow
{
    /// <summary>No scrolling on either axis — content is clipped (overflow: hidden).</summary>
    Hidden,

    /// <summary>Vertical scrolling only (the default).</summary>
    Vertical,

    /// <summary>Horizontal scrolling only.</summary>
    Horizontal,

    /// <summary>Both axes scroll.</summary>
    Both,
}
