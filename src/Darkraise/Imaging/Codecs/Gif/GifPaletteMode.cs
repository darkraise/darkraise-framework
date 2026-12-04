namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>Where the GIF encoder writes the colour tables of an animation.</summary>
public enum GifPaletteMode
{
    /// <summary>One local colour table per frame.</summary>
    Local = 0,

    /// <summary>One global colour table shared by every frame.</summary>
    Global = 1,
}
