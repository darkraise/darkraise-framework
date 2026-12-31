namespace Darkraise.Graphics;

/// <summary>What an <see cref="ImagePaint"/> paints past the picture's edges.</summary>
public enum TileMode
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>The colour of the edge.</summary>
    Clamp,

    /// <summary>The picture again and again.</summary>
    Repeat,

    /// <summary>The picture again and again, every other time mirrored.</summary>
    Mirror,
}
