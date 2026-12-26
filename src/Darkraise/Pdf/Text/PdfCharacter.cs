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
public readonly record struct PdfCharacter
{
    /// <summary>The character.</summary>
    public Rune Value { get; internal init; }

    /// <summary>Where it comes from.</summary>
    public PdfCharacterOrigin Origin { get; internal init; }

    /// <summary>
    /// Where it is in <see cref="PdfPageText.Text"/>. A <see cref="PdfCharacterOrigin.LineEndHyphen"/> is not in the text: it
    /// has the place of the character after it.
    /// </summary>
    public int TextIndex { get; internal init; }

    /// <summary>
    /// The box around its glyph on the page, before the page is turned; empty for a gap. The letters of a ligature have the
    /// same box.
    /// </summary>
    public PdfRectangle Bounds { get; internal init; }

    /// <summary>Where its glyph begins on the baseline.</summary>
    public double X { get; internal init; }

    /// <summary>How high the baseline is there.</summary>
    public double Y { get; internal init; }

    /// <summary>How large its font is on the page, in points; 0 for a line break.</summary>
    public double FontSize { get; internal init; }
}
