namespace Darkraise.Text.Fonts;

/// <summary>The outline format of a font face.</summary>
public enum FontFormat
{
    /// <summary>Quadratic outlines in a <c>glyf</c> table.</summary>
    TrueType,

    /// <summary>Compact Font Format outlines, version 1 (a <c>CFF </c> table).</summary>
    Cff,

    /// <summary>Compact Font Format outlines, version 2 (a <c>CFF2</c> table).</summary>
    Cff2,

    /// <summary>PostScript Type 1 outlines, in a font that stands alone.</summary>
    Type1,

    /// <summary>
    /// No outline table: a bitmap-only or metrics-only face, whose glyphs have their metrics but no outline.
    /// </summary>
    NoOutlines,
}
