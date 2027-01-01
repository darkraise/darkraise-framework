using System.Text;
using Darkraise.Documents.Epub.Validation;

namespace Darkraise.Documents.Epub;

/// <summary>
/// The text of an XHTML document in passages, of which each character knows its place in the source. Text can so be
/// changed while everything else of the document stays as it is written.
/// </summary>
/// <remarks>
/// The document need not be well formed. What is written in <c>head</c>, <c>pre</c>, <c>code</c>, <c>script</c>,
/// <c>style</c>, <c>svg</c> and <c>math</c> is left out.
/// </remarks>
public sealed class EpubTextMap
{
    private readonly string _source;
    private readonly Encoding _encoding;
    private readonly bool _hasPreamble;

    private EpubTextMap(string source, Encoding encoding, bool hasPreamble)
    {
        (_source, _encoding, _hasPreamble) = (source, encoding, hasPreamble);
        Passages = new EpubTextScanner(source).Read();
    }

    /// <summary>The passages in the order of the document. One without any text is not in the list.</summary>
    public IReadOnlyList<EpubPassage> Passages { get; }

    /// <summary>Finds the text of a document.</summary>
    /// <param name="document">The file as it is in the book, in UTF-8 or UTF-16.</param>
    /// <exception cref="EpubParseException">The document has another encoding, or bytes that its encoding does not allow.</exception>
    public static EpubTextMap Read(ReadOnlySpan<byte> document)
    {
        string name = XmlFile.GetEncodingName(document);
        Encoding encoding = document switch
        {
            _ when name is "utf-8" or "utf8" => new UTF8Encoding(true, throwOnInvalidBytes: true),
            [0xFF, 0xFE, ..] or [(byte)'<', 0, ..] when name == "utf-16" => new UnicodeEncoding(false, true, true),
            [0xFE, 0xFF, ..] or [0, (byte)'<', ..] when name == "utf-16" => new UnicodeEncoding(true, true, true),
            _ => throw new EpubParseException($"a document in the encoding {name} is not supported, only UTF-8 and UTF-16."),
        };
        bool hasPreamble = document.StartsWith(encoding.Preamble);
        try
        {
            return new EpubTextMap(
                encoding.GetString(hasPreamble ? document[encoding.Preamble.Length..] : document),
                encoding,
                hasPreamble
            );
        }
        catch (DecoderFallbackException exception)
        {
            throw new EpubParseException($"the document is not valid {name}.", exception);
        }
    }

    /// <summary>
    /// Writes the document with changed text. Only characters of the text change: an edit over a tag puts its replacement
    /// at its first character, deletes the others and leaves the tag. Without edits the bytes are those that were read. In a
    /// document that is not well formed a sign that stands for itself up to the last edit is escaped.
    /// </summary>
    /// <param name="edits">The changes in any order. Their places are those of <see cref="Passages"/>, before any edit.</param>
    /// <exception cref="ArgumentException">
    /// An edit lies outside of its passage, cuts a surrogate pair, overlaps another edit or has U+FFFC in its replacement: what
    /// that character stands for stays where it is, and an edit cannot move it.
    /// </exception>
    public byte[] Apply(IReadOnlyList<EpubTextEdit> edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        EpubTextEdit[] sorted =
        [
            .. edits.OrderBy(edit => edit.Passage).ThenBy(edit => edit.Start).ThenBy(edit => edit.Length == 0 ? 0 : 1),
        ];
        var splices = new List<EpubTextSplice>();
        for (int i = 0; i < sorted.Length; i++)
        {
            EpubTextEdit edit = sorted[i];
            Check(edit);
            bool isFirst = i == 0 || sorted[i - 1].Passage != edit.Passage;
            if (!isFirst && edit.Start < sorted[i - 1].Start + sorted[i - 1].Length)
                throw new ArgumentException($"Two edits of passage {edit.Passage} overlap at {edit.Start}.", nameof(edits));
            Passages[edit.Passage].AddSplices(edit, splices);
        }

        HashSet<int> changed = [.. sorted.Select(edit => edit.Passage)];
        for (int i = 0; i <= (sorted.Length == 0 ? -1 : sorted[^1].Passage); i++)
            Passages[i].AddEscapes(splices, changed.Contains(i));

        // Stable, so that of two splices at one place an edit goes before the escape of the sign that it may delete.
        string text = splices.Count == 0 ? _source : new EpubTextWriter(_source).Write(splices.OrderBy(splice => splice.Start));
        // Without a preamble only the "<" at the start says that a document is in UTF-16.
        bool hasPreamble = _hasPreamble || (_encoding is UnicodeEncoding && !text.StartsWith('<'));
        byte[] document = new byte[(hasPreamble ? _encoding.Preamble.Length : 0) + _encoding.GetByteCount(text)];
        if (hasPreamble)
            _encoding.Preamble.CopyTo(document);
        _encoding.GetBytes(text, document.AsSpan(hasPreamble ? _encoding.Preamble.Length : 0));
        return document;
    }

    private void Check(EpubTextEdit edit)
    {
        if (edit.Passage < 0 || edit.Passage >= Passages.Count)
            throw new ArgumentException($"There is no passage {edit.Passage}.", nameof(edit));
        string text = Passages[edit.Passage].Text;
        if (edit.Start < 0 || edit.Length < 0 || edit.Start > text.Length - edit.Length)
            throw new ArgumentException($"An edit lies outside of passage {edit.Passage}.", nameof(edit));
        if (CutsPair(text, edit.Start) || CutsPair(text, edit.Start + edit.Length))
            throw new ArgumentException($"An edit cuts a surrogate pair of passage {edit.Passage}.", nameof(edit));
        if (edit.Replacement is null)
            throw new ArgumentException($"An edit of passage {edit.Passage} has no replacement.", nameof(edit));
        if (edit.Replacement.Contains(EpubPassage.Object))
            throw new ArgumentException(
                $"The replacement of an edit of passage {edit.Passage} has the character U+FFFC, which stands for something that is no text.",
                nameof(edit)
            );
    }

    private static bool CutsPair(string text, int index) =>
        index > 0 && index < text.Length && char.IsSurrogatePair(text[index - 1], text[index]);
}
