namespace Darkraise.Css.Syntax;

/// <summary>A sheet's tokens with the offset each starts at, and the offsets lines start at, for source positions.</summary>
internal sealed class CssTokenStream(List<CssToken> tokens, List<int> offsets, int[] lineStarts)
{
    private int[]? _ends;

    internal List<CssToken> Tokens { get; } = tokens;

    // The index just past the token that closes the block or function opened at openIndex (the end of the stream when
    // none does), matched as the parser matches them: only the innermost open block's closer closes. Built once, in one
    // pass, so a parser can look past a block without reading it.
    internal int EndOf(int openIndex)
    {
        _ends ??= BuildEnds(Tokens);
        return _ends[openIndex];
    }

    private static int[] BuildEnds(List<CssToken> tokens)
    {
        var ends = new int[tokens.Count];
        var open = new Stack<(int Index, CssTokenKind Closing)>();
        for (int i = 0; i < tokens.Count; i++)
        {
            CssTokenKind kind = tokens[i].Kind;
            if (open.Count > 0 && kind == open.Peek().Closing)
            {
                ends[open.Pop().Index] = i + 1;
                continue;
            }
            CssTokenKind? closing = kind switch
            {
                CssTokenKind.OpenParenthesis or CssTokenKind.Function => CssTokenKind.CloseParenthesis,
                CssTokenKind.OpenBracket => CssTokenKind.CloseBracket,
                CssTokenKind.OpenBrace => CssTokenKind.CloseBrace,
                _ => null,
            };
            if (closing is { } close)
                open.Push((i, close));
        }
        while (open.Count > 0)
            ends[open.Pop().Index] = tokens.Count;
        return ends;
    }

    internal CssSourcePosition PositionOf(int index)
    {
        if (index >= offsets.Count)
            return new CssSourcePosition(lineStarts.Length, 1);
        int offset = offsets[index];
        int line = Array.BinarySearch(lineStarts, offset);
        if (line < 0)
            line = ~line - 1;
        return new CssSourcePosition(line + 1, offset - lineStarts[line] + 1);
    }
}
