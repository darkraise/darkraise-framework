namespace Darkraise.Win32UI.Controls;

/// <summary>How <see cref="CommitGraph"/> fills its ref chips.</summary>
public enum ChipFill
{
    /// <summary>A translucent lane-coloured fill inside a lane-coloured border.</summary>
    Tinted,

    /// <summary>An opaque fill blended from the lane colour onto the list background, with no border.</summary>
    Solid,
}
