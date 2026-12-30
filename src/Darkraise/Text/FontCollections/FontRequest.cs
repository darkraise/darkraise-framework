namespace Darkraise.Text.FontCollections;

/// <summary>The style asked of a family.</summary>
/// <param name="Weight">The weight, from 1 to 1000: 400 is regular, 700 bold.</param>
/// <param name="Width">The width class, from 1 (ultra-condensed) through 5 (normal) to 9 (ultra-expanded).</param>
/// <param name="IsItalic">Whether the text is italic.</param>
public readonly record struct FontRequest(int Weight = 400, int Width = 5, bool IsItalic = false)
{
    /// <summary>A regular style.</summary>
    public FontRequest()
        : this(400) { }
}
