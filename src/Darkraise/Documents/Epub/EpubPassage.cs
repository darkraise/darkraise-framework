namespace Darkraise.Documents.Epub;

/// <summary>The text of one block of an XHTML document, such as a paragraph or a heading.</summary>
public sealed class EpubPassage
{
    /// <summary>What stands in <see cref="Text"/> for something in the line that is not text.</summary>
    internal const char Object = '\uFFFC';

    private readonly EpubTextPart[] _parts;

    internal EpubPassage(string text, string? language, EpubTextPart[] parts) =>
        (Text, Language, _parts) = (text, language, parts);

    /// <summary>
    /// The text as it is read: white space and line breaks are one space, entities are characters, and soft hyphens are
    /// not there. A picture, a formula, code or an entity that only the document knows is U+FFFC, the object replacement
    /// character; an edit over it leaves the thing in the document.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// The language that the document says for all of the text, or else for its block, such as <c>en-GB</c>; null when it
    /// says none.
    /// </summary>
    public string? Language { get; }

    /// <summary>Adds what an edit changes in the source.</summary>
    internal void AddSplices(EpubTextEdit edit, List<EpubTextSplice> splices)
    {
        if (edit.Length == 0)
        {
            splices.Add(
                edit.Start == 0
                    ? new(_parts[0].SourceStart, 0, edit.Replacement, _parts[0].IsInCData)
                    : new(FindEnd(edit.Start - 1, out bool isInCData), 0, edit.Replacement, isInCData)
            );
            return;
        }

        int end = edit.Start + edit.Length;
        int first = FindPart(edit.Start);
        int last = FindLastPart(end - 1);
        string? replacement = edit.Replacement;
        for (int i = first; i <= last; i++)
        {
            EpubTextPart part = _parts[i];
            (int start, int length) = (part.SourceStart, part.SourceLength);
            if (part.Kind == EpubTextPartKind.Object)
                length = 0;
            else if (part.Kind == EpubTextPartKind.Literal)
            {
                int from = Math.Max(edit.Start - part.TextStart, 0);
                (start, length) = (start + from, Math.Min(end - part.TextStart, part.TextLength) - from);
            }

            if (length > 0 || replacement is not null)
                splices.Add(new(start, length, replacement ?? "", part.IsInCData));
            replacement = null;
        }
    }

    /// <summary>
    /// Adds the escapes that a document lacks which is not well formed, because an edit beside a bare sign could make
    /// markup of it. Of a "&lt;" it can be an edit in any later passage, as far as quotes reach.
    /// </summary>
    internal void AddEscapes(List<EpubTextSplice> splices, bool isChanged)
    {
        foreach (EpubTextPart part in _parts)
        {
            if (part.Kind == EpubTextPartKind.Bare && (isChanged || Text[part.TextStart] == '<'))
                splices.Add(new(part.SourceStart, part.SourceLength, Text.Substring(part.TextStart, part.TextLength), false));
        }
    }

    private int FindEnd(int index, out bool isInCData)
    {
        int last = FindLastPart(index);
        EpubTextPart part = _parts[last];
        isInCData = part.IsInCData;
        return part.Kind == EpubTextPartKind.Literal ? part.SourceStart + index - part.TextStart + 1 : part.SourceEnd;
    }

    // The parts without text stand before the part with the text of the same place.
    private int FindPart(int index)
    {
        int low = 0,
            high = _parts.Length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) >>> 1;
            if (_parts[middle].TextStart <= index)
                low = middle;
            else
                high = middle - 1;
        }

        return low;
    }

    // To a space belongs all the white space that it stands for: left there, it would be read as another space.
    private int FindLastPart(int index)
    {
        int last = FindPart(index);
        if (Text[index] != ' ' || index != _parts[last].TextEnd - 1)
            return last;
        for (int i = last + 1; i < _parts.Length && _parts[i].TextLength == 0; i++)
        {
            if (_parts[i].Kind == EpubTextPartKind.WhiteSpace)
                last = i;
        }

        return last;
    }
}
