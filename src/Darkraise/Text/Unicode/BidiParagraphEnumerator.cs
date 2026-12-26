namespace Darkraise.Text.Unicode;

/// <summary>
/// Enumerates the paragraphs of a text by UAX #9 rule P1 (<see cref="BidiParagraph.Split"/>): each paragraph ends just
/// after a paragraph separator (Bidi_Class B: U+000A, U+000D, U+001C to U+001E, U+0085, U+2029), a CR followed by an
/// LF ending after the LF, and the text's last paragraph ends with the text. Empty text has no paragraph.
/// </summary>
public ref struct BidiParagraphEnumerator
{
    private readonly ReadOnlySpan<char> _text;
    private int _next;

    internal BidiParagraphEnumerator(ReadOnlySpan<char> text)
    {
        _text = text;
        Current = default;
    }

    /// <summary>The current paragraph, separator included.</summary>
    public TextRange Current { get; private set; }

    /// <summary>Returns this enumerator, so a <c>foreach</c> can run over it.</summary>
    public readonly BidiParagraphEnumerator GetEnumerator() => this;

    /// <summary>Advances to the next paragraph.</summary>
    /// <returns>Whether there was another paragraph.</returns>
    public bool MoveNext()
    {
        int start = _next;
        if (start >= _text.Length)
            return false;

        int end = _text.Length;
        for (int i = start; i < _text.Length; i++)
        {
            char c = _text[i];
            // Every Bidi_Class B character is in the BMP, and a surrogate code unit is never B.
            if (UnicodeProperties.GetBidiClass(c) != BidiClass.B)
                continue;
            end = c == '\r' && i + 1 < _text.Length && _text[i + 1] == '\n' ? i + 2 : i + 1;
            break;
        }
        Current = new TextRange(start, end - start);
        _next = end;
        return true;
    }
}
