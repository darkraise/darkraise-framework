namespace Darkraise.Games.DontStarve.Lua;

internal enum CaretContextKind
{
    Identifier,
    Member,
    String,
}

internal readonly record struct ChainSegment(string Name, bool IsCall);

/// <summary>
/// What the caret is in. Identifier: a bare name (Prefix). Member: Root, then Members, then Separator ('.' or ':') and
/// the partial name Prefix. String: inside a short string whose opening quote is at QuoteColumn; Function is the
/// called name before it ("AddComponent", "require", or "components[" for an index), and AfterListSeparator is set when
/// only a '{', a ',' or the line start precede the quote.
/// </summary>
internal sealed class CaretContext
{
    public required CaretContextKind Kind { get; init; }

    public string Prefix { get; init; } = "";

    public int PrefixStart { get; init; }

    public string Root { get; init; } = "";

    public bool RootIsCall { get; init; }

    public List<ChainSegment> Members { get; init; } = [];

    public char Separator { get; init; }

    public string Function { get; init; } = "";

    public int QuoteColumn { get; init; } = -1;

    public bool AfterListSeparator { get; init; }
}

internal static class LuaCaretContext
{
    private enum ScanState
    {
        Code,
        String,
        LongBracket,
        Comment,
    }

    /// <summary>The context at <paramref name="column"/> of one line, or null inside a comment, a long string, or
    /// after a number.</summary>
    public static CaretContext? At(string line, int column)
    {
        ArgumentNullException.ThrowIfNull(line);
        column = Math.Clamp(column, 0, line.Length);
        var state = Scan(line, column, out int quote);
        if (state is ScanState.Comment or ScanState.LongBracket)
            return null;
        if (state == ScanState.String)
            return StringContext(line, column, quote);
        int start = column;
        while (start > 0 && LuaLexer.IsNameChar(line[start - 1]))
            start--;
        string prefix = line[start..column];
        if (prefix.Length > 0 && char.IsAsciiDigit(prefix[0]))
            return null;
        if (start > 0 && line[start - 1] is '.' or ':' && !(start > 1 && line[start - 1] == '.' && line[start - 2] == '.'))
            return MemberContext(line, start - 1, prefix, start);
        return new CaretContext
        {
            Kind = CaretContextKind.Identifier,
            Prefix = prefix,
            PrefixStart = start,
        };
    }

    private static ScanState Scan(string line, int column, out int quote)
    {
        quote = -1;
        char quoteChar = '\0';
        int i = 0;
        while (i < column)
        {
            char c = line[i];
            if (quote >= 0)
            {
                if (c == '\\')
                {
                    i += 2;
                    continue;
                }
                if (c == quoteChar)
                    quote = -1;
                i++;
                continue;
            }
            if (c == '-' && i + 1 < line.Length && line[i + 1] == '-')
            {
                int level = i + 2 < line.Length && line[i + 2] == '[' ? LongLevel(line, i + 2) : -1;
                if (level < 0)
                    return ScanState.Comment;
                int closed = CloseOf(line, i + 2, level);
                if (closed < 0 || closed > column)
                    return ScanState.Comment;
                i = closed;
                continue;
            }
            if (c is '"' or '\'')
            {
                quote = i;
                quoteChar = c;
                i++;
                continue;
            }
            if (c == '[' && LongLevel(line, i) is >= 0 and var stringLevel)
            {
                int closed = CloseOf(line, i, stringLevel);
                if (closed < 0 || closed > column)
                    return ScanState.LongBracket;
                i = closed;
                continue;
            }
            i++;
        }
        return quote >= 0 ? ScanState.String : ScanState.Code;
    }

    private static int LongLevel(string line, int at)
    {
        int i = at + 1;
        int level = 0;
        while (i < line.Length && line[i] == '=')
        {
            level++;
            i++;
        }
        return i < line.Length && line[i] == '[' ? level : -1;
    }

    // The index just past the long bracket's closer, or -1 when it does not close on this line.
    private static int CloseOf(string line, int open, int level)
    {
        string closer = "]" + new string('=', level) + "]";
        int from = Math.Min(line.Length, open + level + 2);
        int at = line.IndexOf(closer, from, StringComparison.Ordinal);
        return at < 0 ? -1 : at + closer.Length;
    }

    private static CaretContext StringContext(string line, int column, int quote)
    {
        int j = quote - 1;
        while (j >= 0 && line[j] is ' ' or '\t')
            j--;
        string function = "";
        bool afterList = false;
        if (j < 0)
            afterList = true;
        else if (line[j] == '(')
            function = NameBefore(line, j);
        else if (line[j] == '[')
            function = NameBefore(line, j) == "components" ? "components[" : "";
        else if (line[j] is '{' or ',')
            afterList = true;
        else if (LuaLexer.IsNameChar(line[j]))
            function = NameBefore(line, j + 1);
        return new CaretContext
        {
            Kind = CaretContextKind.String,
            Prefix = line[(quote + 1)..column],
            PrefixStart = quote + 1,
            Function = function,
            QuoteColumn = quote,
            AfterListSeparator = afterList,
        };
    }

    private static string NameBefore(string line, int end)
    {
        int e = end;
        while (e > 0 && line[e - 1] is ' ' or '\t')
            e--;
        int s = e;
        while (s > 0 && LuaLexer.IsNameChar(line[s - 1]))
            s--;
        return line[s..e];
    }

    private static CaretContext? MemberContext(string line, int separator, string prefix, int prefixStart)
    {
        var members = new List<ChainSegment>();
        int end = separator;
        while (true)
        {
            int j = end - 1;
            bool isCall = false;
            if (j >= 0 && line[j] == ')')
            {
                int open = MatchBackward(line, j, '(', ')');
                if (open < 0)
                    return null;
                isCall = true;
                j = open - 1;
            }
            if (j >= 0 && line[j] == ']')
            {
                int open = MatchBackward(line, j, '[', ']');
                if (open < 0)
                    return null;
                members.Insert(0, new ChainSegment(Unquote(line[(open + 1)..j].Trim()) ?? "?", isCall));
                end = open;
                continue;
            }
            int nameEnd = j + 1;
            int nameStart = nameEnd;
            while (nameStart > 0 && LuaLexer.IsNameChar(line[nameStart - 1]))
                nameStart--;
            string name = line[nameStart..nameEnd];
            if (name.Length == 0 || char.IsAsciiDigit(name[0]))
                return null;
            if (nameStart > 0 && line[nameStart - 1] is '.' or ':' && !(nameStart > 1 && line[nameStart - 2] == '.'))
            {
                members.Insert(0, new ChainSegment(name, isCall));
                end = nameStart - 1;
                continue;
            }
            return new CaretContext
            {
                Kind = CaretContextKind.Member,
                Prefix = prefix,
                PrefixStart = prefixStart,
                Root = name,
                RootIsCall = isCall,
                Members = members,
                Separator = line[separator],
            };
        }
    }

    private static int MatchBackward(string line, int close, char open, char closer)
    {
        int depth = 0;
        for (int i = close; i >= 0; i--)
        {
            if (line[i] == closer)
                depth++;
            else if (line[i] == open && --depth == 0)
                return i;
        }
        return -1;
    }

    private static string? Unquote(string inner) =>
        inner.Length >= 2 && inner[0] is '"' or '\'' && inner[^1] == inner[0] ? inner[1..^1] : null;
}
