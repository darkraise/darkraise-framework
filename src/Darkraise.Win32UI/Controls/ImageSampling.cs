namespace Darkraise.Win32UI.Controls;

/// <summary>How <see cref="ImageView"/> samples its image when drawing it at a size other than its own.</summary>
public enum ImageSampling
{
    /// <summary>Linear filtering at every size.</summary>
    Smooth,

    /// <summary>Hard pixel edges at every size.</summary>
    Nearest,

    /// <summary>Hard edges once one image pixel covers more than one physical screen pixel; linear below that.</summary>
    Auto,
}
