namespace Darkraise.Text.Unicode;

/// <summary>
/// Enumerates the extended grapheme clusters of a text (<see cref="Graphemes.Enumerate"/>) in one forward pass: the
/// rules' context (the regional indicators' count, the emoji and conjunct sequences) is carried forward, never searched
/// back for.
/// </summary>
public ref struct GraphemeEnumerator
{
    private readonly ReadOnlySpan<char> _text;
    private readonly CancellationToken _cancellationToken;
    private int _index;
    private int _nextCheck;
    private GraphemeClusterBreak _previous;
    private int _regionalIndicators;
    private EmojiState _emoji;
    private ConjunctState _conjunct;

    internal GraphemeEnumerator(ReadOnlySpan<char> text, CancellationToken cancellationToken)
    {
        _text = text;
        _cancellationToken = cancellationToken;
        _nextCheck = 4096;
        Current = default;
    }

    private enum EmojiState : byte
    {
        None,
        Pictographic,
        PictographicZwj,
    }

    private enum ConjunctState : byte
    {
        None,
        Consonant,
        Linked,
    }

    /// <summary>The current cluster.</summary>
    public TextRange Current { get; private set; }

    /// <summary>The code points read so far, for the scaling tests.</summary>
    internal long Steps { get; private set; }

    /// <summary>Returns this enumerator, so a <c>foreach</c> can run over it.</summary>
    public readonly GraphemeEnumerator GetEnumerator() => this;

    /// <summary>Advances to the next cluster.</summary>
    /// <returns>Whether there was another cluster.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public bool MoveNext()
    {
        int start = _index;
        if (start >= _text.Length)
            return false;

        // GB1: no rule joins the cluster's first code point to what came before.
        Accept(Read(start, out int width));
        _index += width;
        while (_index < _text.Length)
        {
            int codePoint = Read(_index, out width);
            if (IsBoundary(codePoint))
                break;
            Accept(codePoint);
            _index += width;
        }
        Current = new TextRange(start, _index - start);
        return true;
    }

    private int Read(int index, out int width)
    {
        Steps++;
        if (index >= _nextCheck)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _nextCheck = index + 4096;
        }
        return Utf16.Read(_text, index, out width);
    }

    private readonly bool IsBoundary(int codePoint)
    {
        GraphemeClusterBreak previous = _previous;
        GraphemeClusterBreak next = UnicodeProperties.GetGraphemeClusterBreak(codePoint);
        switch (previous)
        {
            case GraphemeClusterBreak.CR when next == GraphemeClusterBreak.LF: // GB3
                return false;
            case GraphemeClusterBreak.Control or GraphemeClusterBreak.CR or GraphemeClusterBreak.LF: // GB4
                return true;
        }
        if (next is GraphemeClusterBreak.Control or GraphemeClusterBreak.CR or GraphemeClusterBreak.LF) // GB5
            return true;
        if (
            (
                previous == GraphemeClusterBreak.L
                && next is GraphemeClusterBreak.L or GraphemeClusterBreak.V or GraphemeClusterBreak.LV or GraphemeClusterBreak.LVT
            ) // GB6
            || (
                previous is GraphemeClusterBreak.LV or GraphemeClusterBreak.V
                && next is GraphemeClusterBreak.V or GraphemeClusterBreak.T
            ) // GB7
            || (previous is GraphemeClusterBreak.LVT or GraphemeClusterBreak.T && next == GraphemeClusterBreak.T) // GB8
        )
        {
            return false;
        }
        if (next is GraphemeClusterBreak.Extend or GraphemeClusterBreak.ZWJ or GraphemeClusterBreak.SpacingMark) // GB9, GB9a
            return false;
        if (previous == GraphemeClusterBreak.Prepend) // GB9b
            return false;
        if (
            _conjunct == ConjunctState.Linked
            && UnicodeProperties.GetIndicConjunctBreak(codePoint) == IndicConjunctBreak.Consonant
        ) // GB9c
            return false;
        if (_emoji == EmojiState.PictographicZwj && UnicodeProperties.IsExtendedPictographic(codePoint)) // GB11
            return false;
        if (previous == GraphemeClusterBreak.RegionalIndicator && next == GraphemeClusterBreak.RegionalIndicator) // GB12, GB13
            return (_regionalIndicators & 1) == 0;
        return true; // GB999
    }

    private void Accept(int codePoint)
    {
        GraphemeClusterBreak type = UnicodeProperties.GetGraphemeClusterBreak(codePoint);
        _regionalIndicators = type == GraphemeClusterBreak.RegionalIndicator ? _regionalIndicators + 1 : 0;

        // GB11's left side: Extended_Pictographic Extend* ZWJ.
        if (UnicodeProperties.IsExtendedPictographic(codePoint))
            _emoji = EmojiState.Pictographic;
        else if (_emoji == EmojiState.Pictographic && type == GraphemeClusterBreak.Extend)
            _emoji = EmojiState.Pictographic;
        else if (_emoji == EmojiState.Pictographic && type == GraphemeClusterBreak.ZWJ)
            _emoji = EmojiState.PictographicZwj;
        else
            _emoji = EmojiState.None;

        // GB9c's left side: Consonant [Extend Linker]* Linker [Extend Linker]*.
        _conjunct = UnicodeProperties.GetIndicConjunctBreak(codePoint) switch
        {
            IndicConjunctBreak.Consonant => ConjunctState.Consonant,
            IndicConjunctBreak.Linker when _conjunct != ConjunctState.None => ConjunctState.Linked,
            IndicConjunctBreak.Extend => _conjunct,
            _ => ConjunctState.None,
        };
        _previous = type;
    }
}
