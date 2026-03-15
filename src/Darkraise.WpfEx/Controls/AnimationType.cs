namespace Darkraise.WpfEx.Controls;

/// <summary>
/// Specifies the type of animation to apply.
/// </summary>
public enum AnimationType
{
    /// <summary>No animation.</summary>
    None,

    /// <summary>Continuous 360° rotation.</summary>
    Spin,

    /// <summary>Bouncing up and down.</summary>
    Bounce,

    /// <summary>Opacity fading in and out.</summary>
    Pulse,

    /// <summary>Scale up while fading out.</summary>
    Ping,
}
