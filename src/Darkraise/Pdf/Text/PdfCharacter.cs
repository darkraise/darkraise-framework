using System.Text;

namespace Darkraise.Pdf.Text;

/// <summary>Where a character of a page's text comes from.</summary>
public enum PdfCharacterOrigin
{
    /// <summary>The page shows it.</summary>
    Shown,

    /// <summary>The page only leaves a gap there: a blank or a line break.</summary>
    Gap,

    /// <summary>The page shows a glyph whose character the file does not say, so this one is a guess and may be wrong.</summary>
    Guessed,

    /// <summary>The page shows a hyphen that breaks a word at the end of a line.</summary>
    LineEndHyphen,

    /// <summary>The file gives it in place of what the page shows (<c>ActualText</c>).</summary>
    Replacement,
}

/// <summary>A character of a page's text.</summary>
/// <param name="Value">The character.</param>
/// <param name="Origin">Where it comes from.</param>
/// <param name="TextIndex">
/// Where it is in <see cref="PdfPageText.Text"/>. A <see cref="PdfCharacterOrigin.LineEndHyphen"/> is not in the text: it has
/// the place of the character after it.
/// </param>
/// <param name="Bounds">
/// The box around its glyph on the page, before the page is turned; empty for a gap. The letters of a ligature have the same
/// box.
/// </param>
/// <param name="X">Where its glyph begins on the baseline.</param>
/// <param name="Y">How high the baseline is there.</param>
/// <param name="FontSize">How large its font is on the page, in points; 0 for a line break.</param>
public readonly record struct PdfCharacter(
    Rune Value,
    PdfCharacterOrigin Origin,
    int TextIndex,
    PdfRectangle Bounds,
    double X,
    double Y,
    double FontSize
);
