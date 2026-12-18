namespace Darkraise.Text.Shaping;

/// <summary>How glyphs are grouped into clusters, HarfBuzz 11's four levels.</summary>
public enum ShapingClusterLevel
{
    /// <summary>
    /// Clusters are whole grapheme clusters or more, and their values only rise in the direction of the text (or only
    /// fall in right-to-left text). The default.
    /// </summary>
    MonotoneGraphemes = 0,

    /// <summary>Clusters are characters where the font allows it, and their values are monotone.</summary>
    MonotoneCharacters = 1,

    /// <summary>Clusters are characters where the font allows it, in whatever order the glyphs end in.</summary>
    Characters = 2,

    /// <summary>Clusters are whole grapheme clusters, in whatever order the glyphs end in.</summary>
    Graphemes = 3,
}
