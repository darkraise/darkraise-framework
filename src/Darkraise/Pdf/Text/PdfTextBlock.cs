namespace Darkraise.Pdf.Text;

/// <summary>Lines of a page that belong together, such as a paragraph, a heading or a table.</summary>
public sealed class PdfTextBlock
{
    internal PdfTextBlock(IReadOnlyList<PdfTextLine> lines)
    {
        Lines = lines;
        Bounds = PdfRectangle.Union(lines.Select(line => line.Bounds));
    }

    /// <summary>The lines in the order they are read.</summary>
    public IReadOnlyList<PdfTextLine> Lines { get; }

    /// <summary>The box around the lines on the page, before the page is turned.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>The text of the lines with a line feed between two, or nothing where a hyphen breaks a word.</summary>
    public string Text =>
        string.Concat(
            Lines.Select(
                (line, index) =>
                    line.EndsWithBrokenWord && index < Lines.Count - 1 ? line.Text[..^1]
                    : index < Lines.Count - 1 ? line.Text + "\n"
                    : line.Text
            )
        );

    /// <summary>The <see cref="Text"/>.</summary>
    public override string ToString() => Text;
}

/// <summary>A line of a page, or the part of it in one column.</summary>
public sealed class PdfTextLine
{
    internal PdfTextLine(IReadOnlyList<PdfTextWord> words, bool endsWithBrokenWord)
    {
        Words = words;
        EndsWithBrokenWord = endsWithBrokenWord;
        Bounds = PdfRectangle.Union(words.Select(word => word.Bounds));
        Text = string.Join(' ', words.Select(word => word.Text));
    }

    /// <summary>The words in the order they are read.</summary>
    public IReadOnlyList<PdfTextWord> Words { get; }

    /// <summary>Whether its last word goes on in the next line, after a hyphen.</summary>
    public bool EndsWithBrokenWord { get; }

    /// <summary>The box around the words on the page, before the page is turned.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>The text of the words with a blank between two.</summary>
    public string Text { get; }

    /// <summary>The <see cref="Text"/>.</summary>
    public override string ToString() => Text;
}

/// <summary>Characters of a line without a blank between them.</summary>
public sealed class PdfTextWord
{
    internal PdfTextWord(string text, PdfRectangle bounds, double fontSize, int firstCharacter, int characterCount)
    {
        Text = text;
        Bounds = bounds;
        FontSize = fontSize;
        FirstCharacter = firstCharacter;
        CharacterCount = characterCount;
    }

    /// <summary>The characters.</summary>
    public string Text { get; }

    /// <summary>The box around their glyphs on the page, before the page is turned.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>How large its largest character is on the page, in points.</summary>
    public double FontSize { get; }

    /// <summary>Where it begins in <see cref="PdfPageText.Characters"/>.</summary>
    public int FirstCharacter { get; }

    /// <summary>How many characters it has.</summary>
    public int CharacterCount { get; }
}
