namespace Darkraise.Text.Fonts;

/// <summary>
/// The style a face declares. Without a usable <c>OS/2</c> table the weight, the width and the italic and bold flags
/// come from the <c>head</c> table's <c>macStyle</c> bits. A font that stands alone, without tables, has them from the
/// weight's name and the italic angle of its PostScript dictionary.
/// </summary>
public sealed record FontStyle
{
    internal FontStyle() { }

    /// <summary>The weight class as the font declares it: 400 is regular, 700 bold.</summary>
    public int WeightClass { get; internal init; } = 400;

    /// <summary>The width class, from 1 (ultra-condensed) through 5 (normal) to 9 (ultra-expanded).</summary>
    public int WidthClass { get; internal init; } = 5;

    /// <summary>Whether the face is marked italic.</summary>
    public bool IsItalic { get; internal init; }

    /// <summary>Whether the face is marked oblique, which only <c>OS/2</c> version 4 and later can say.</summary>
    public bool IsOblique { get; internal init; }

    /// <summary>Whether the face is marked bold.</summary>
    public bool IsBold { get; internal init; }

    /// <summary>Whether the font marks the face as fixed pitch.</summary>
    public bool IsMonospaced { get; internal init; }

    /// <summary>The <c>OS/2</c> table's <c>fsType</c> embedding permission bits; 0 without a usable table.</summary>
    public int EmbeddingFlags { get; internal init; }
}
