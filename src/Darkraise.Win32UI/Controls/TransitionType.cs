namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Enter/leave animation styles for <see cref="Transition"/>. Mirrors the
/// common Svelte-style transition set.
/// </summary>
public enum TransitionType
{
    /// <summary>Opacity 0 → 1 (and back on leave).</summary>
    Fade,

    /// <summary>Translate from a short offset plus fade — a directional "fly in".</summary>
    Fly,

    /// <summary>Reveal/collapse along an axis, clipped to the box (accordion-style).</summary>
    Slide,

    /// <summary>Scale up from a slightly smaller size plus fade, pivoting on the centre.</summary>
    Scale,
}

/// <summary>
/// Direction a <see cref="Transition"/> moves as it ENTERS (and reverses on leave).
/// Used by <see cref="TransitionType.Fly"/> and <see cref="TransitionType.Slide"/>.
/// </summary>
public enum TransitionDirection
{
    /// <summary>Moves upward — enters from below.</summary>
    Up,

    /// <summary>Moves downward — enters from above.</summary>
    Down,

    /// <summary>Moves leftward — enters from the right.</summary>
    Left,

    /// <summary>Moves rightward — enters from the left.</summary>
    Right,
}
