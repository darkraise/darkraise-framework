namespace Darkraise.Assets;

/// <summary>How soon a thumbnail request is served.</summary>
public enum ThumbnailPriority
{
    /// <summary>An item on screen: served before every <see cref="Background"/> request.</summary>
    Visible,

    /// <summary>An item not on screen yet, such as one just past the viewport: served when no visible item waits.</summary>
    Background,
}
