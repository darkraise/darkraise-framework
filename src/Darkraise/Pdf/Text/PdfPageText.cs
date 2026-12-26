using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;
using StringBuilder = System.Text.StringBuilder;

namespace Darkraise.Pdf.Text;

/// <summary>The text of a page.</summary>
/// <remarks>
/// A PDF page has glyphs at places, and no words, lines or paragraphs. Blanks and line breaks are told from the distances, so
/// they may differ from what the author wrote. Two orders are given: <see cref="Text"/> follows the file, which is mostly the
/// order the page was written in, and <see cref="Blocks"/> follows the layout, column by column. Text that is only a picture
/// is not found.
/// </remarks>
public sealed class PdfPageText
{
    private readonly Lazy<IReadOnlyList<PdfTextBlock>> _blocks;

    private PdfPageText(string text, List<PdfCharacter> characters, Func<IReadOnlyList<PdfTextBlock>> findBlocks)
    {
        Text = text;
        Characters = characters.AsReadOnly();
        _blocks = new Lazy<IReadOnlyList<PdfTextBlock>>(findBlocks);
    }

    /// <summary>
    /// The text in the order of the file, its lines ending with a line feed. A word that a hyphen breaks at the end of a line is
    /// whole, without the hyphen and the line break.
    /// </summary>
    public string Text { get; }

    /// <summary>The characters in the order of <see cref="Text"/>.</summary>
    public IReadOnlyList<PdfCharacter> Characters { get; }

    /// <summary>The paragraphs, headings and cells in the order they are read, found at the first use.</summary>
    public IReadOnlyList<PdfTextBlock> Blocks => _blocks.Value;

    internal static PdfPageText Read(PdfPage page, PdfFile file, CancellationToken cancellationToken)
    {
        var work = new PdfWork(file.Limits.MaxContentBytes, "page contents");
        List<ContentObject> objects = ContentReader.Read(page, file, work, cancellationToken);
        bool runsToLeft = file.Root.GetDictionary("ViewerPreferences")?.GetName("Direction") == "R2L";
        List<PageGlyph> glyphs = PageTextReader.Read(page, objects, runsToLeft, work, cancellationToken);
        // A font may say that a glyph's text is U+0000, which is none.
        glyphs.RemoveAll(glyph => !glyph.IsText || glyph.Value == 0);

        var text = new StringBuilder(glyphs.Count);
        var characters = new List<PdfCharacter>(glyphs.Count);
        foreach (PageGlyph glyph in glyphs)
        {
            PdfCharacter character = Create(glyph, text.Length);
            characters.Add(character);
            if (character.Origin != PdfCharacterOrigin.LineEndHyphen)
                text.Append(character.Value.ToString());
        }

        return new PdfPageText(text.ToString(), characters, () => LayoutReader.Read(glyphs, characters, work));
    }

    private static PdfCharacter Create(in PageGlyph glyph, int index)
    {
        PdfCharacterOrigin origin = glyph.Kind switch
        {
            GlyphKind.Generated => PdfCharacterOrigin.Gap,
            GlyphKind.Unmapped => PdfCharacterOrigin.Guessed,
            GlyphKind.Hyphen => PdfCharacterOrigin.LineEndHyphen,
            GlyphKind.Replacement => PdfCharacterOrigin.Replacement,
            _ => PdfCharacterOrigin.Shown,
        };
        System.Text.Rune value =
            origin == PdfCharacterOrigin.LineEndHyphen ? new System.Text.Rune('-')
            : glyph.Value != 0 && System.Text.Rune.TryCreate(glyph.Value, out System.Text.Rune rune) ? rune
            : System.Text.Rune.ReplacementChar;
        double size = glyph.Text is { } text ? Math.Abs(text.Size) * PdfMatrix.GetVerticalScale(glyph.Matrix) : 0;
        return new PdfCharacter(value, origin, index, glyph.Box.ToRectangle(), glyph.Origin.X, glyph.Origin.Y, size);
    }
}
