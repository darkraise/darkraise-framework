namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for GraphQL schema definition language and queries. Handles <c>#</c> line
/// comments, single-line and triple-quoted block-string descriptions (carried across lines via
/// <see cref="TokenizerState"/>), numeric literals, <c>$</c> variables, <c>@</c> directives, and
/// classifies identifiers into keywords (<c>type</c>, <c>query</c>, …), built-in scalars / capitalized
/// types, constants, field and argument names (a name immediately before <c>:</c>), and call sites.
/// </summary>
public sealed class GraphQlTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockString = 1;

    private static readonly HashSet<string> _keywords = new()
    {
        "type",
        "query",
        "mutation",
        "subscription",
        "schema",
        "interface",
        "enum",
        "input",
        "union",
        "scalar",
        "fragment",
        "directive",
    };

    private static readonly HashSet<string> _controlKeywords = new() { "on", "implements", "extend" };

    private static readonly HashSet<string> _constants = new() { "true", "false", "null" };

    private static readonly HashSet<string> _types = new() { "Int", "Float", "String", "Boolean", "ID" };

    public CodeLanguage Language => CodeLanguage.GraphQl;

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _types, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxBlockString)
        {
            int start = c.Pos;
            bool closed = c.ScanUntil("\"\"\"");
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            if (!closed)
                return;
            state = default;
        }

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int pos = c.Pos;
            char ch = c.Current;

            if (ch == '#')
            {
                int start = c.Pos;
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                break;
            }

            if (ch == '"')
            {
                int start = c.Pos;
                if (c.Peek() == '"' && c.Peek(2) == '"')
                {
                    c.Advance(3);
                    bool closed = c.ScanUntil("\"\"\"");
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                    if (!closed)
                    {
                        state.Context = CtxBlockString;
                        return;
                    }
                }
                else
                {
                    c.ScanString('"');
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                }
                continue;
            }

            if (ch == '$' && LexerCursor.IsIdentifierStart(c.Peek()) && c.Peek() != '$')
            {
                int start = c.Pos;
                c.Advance();
                c.ScanIdentifier();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Variable));
                continue;
            }

            if (ch == '@' && LexerCursor.IsIdentifierStart(c.Peek()) && c.Peek() != '$')
            {
                int start = c.Pos;
                c.Advance();
                c.ScanIdentifier();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Annotation));
                continue;
            }

            if (LexerCursor.IsDigit(ch) || (ch == '-' && LexerCursor.IsDigit(c.Peek())))
            {
                int start = c.Pos;
                if (ch == '-')
                    c.Advance();
                c.ScanNumber();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
                continue;
            }

            if (LexerCursor.IsIdentifierStart(ch))
            {
                int start = c.Pos;
                string text = c.ScanIdentifier();
                output.Add(new CodeToken(start, c.Pos - start, Classify(text, in c)));
                continue;
            }

            EmitFallback(ref c, output);

            if (c.Pos == pos)
                c.Advance();
        }
    }

    private static TokenKind Classify(string text, in LexerCursor c)
    {
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_controlKeywords.Contains(text))
            return TokenKind.ControlKeyword;
        if (_constants.Contains(text))
            return TokenKind.Constant;

        if (NextNonSpaceIs(in c, ':'))
            return TokenKind.Property;
        if (NextNonSpaceIs(in c, '('))
            return TokenKind.Function;

        if (_types.Contains(text) || char.IsUpper(text[0]))
            return TokenKind.Type;

        return TokenKind.Default;
    }

    private static bool NextNonSpaceIs(in LexerCursor c, char target)
    {
        int i = c.Pos;
        while (i < c.Length && (c.Line[i] == ' ' || c.Line[i] == '\t'))
            i++;
        return i < c.Length && c.Line[i] == target;
    }

    private static void EmitFallback(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        char ch = c.Current;
        TokenKind kind =
            ch is '{' or '}' or '(' or ')' or '[' or ']' or ':' or ',' or ';' or '.' ? TokenKind.Punctuation
            : ch is '=' or '|' or '&' or '!' ? TokenKind.Operator
            : TokenKind.Default;
        c.Advance();
        output.Add(new CodeToken(start, c.Pos - start, kind));
    }
}
