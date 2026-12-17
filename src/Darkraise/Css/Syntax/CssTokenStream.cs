namespace Darkraise.Css.Syntax;

/// <summary>A sheet's tokens with the offset each starts at, and the offsets lines start at, for source positions.</summary>
internal sealed class CssTokenStream(List<CssToken> tokens, List<int> offsets, int[] lineStarts)
{
    internal List<CssToken> Tokens { get; } = tokens;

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
