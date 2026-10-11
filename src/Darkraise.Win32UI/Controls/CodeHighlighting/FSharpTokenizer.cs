namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for F# (ML-family .NET). Handles <c>//</c> line and <c>///</c> doc comments,
/// nesting <c>(* ... *)</c> block comments, regular / verbatim (<c>@"..."</c>) / triple-quoted
/// strings, <c>[&lt; ... &gt;]</c> attributes, <c>#</c> directives, numbers, and
/// classifies identifiers into keywords, control keywords, types, constants, and call sites.
/// Block comments (with nesting depth), verbatim / triple-quoted strings, and multi-line
/// attributes carry across lines via <see cref="TokenizerState"/>.
/// </summary>
public sealed class FSharpTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxVerbatimString = 2;
    private const int CtxTripleString = 3;
    private const int CtxAttribute = 4;

    public CodeLanguage Language => CodeLanguage.FSharp;

    private static readonly HashSet<string> _keywords = new()
    {
        "let",
        "mutable",
        "rec",
        "module",
        "namespace",
        "open",
        "type",
        "member",
        "val",
        "new",
        "inherit",
        "interface",
        "abstract",
        "override",
        "default",
        "fun",
        "function",
        "and",
        "as",
        "of",
        "static",
        "internal",
        "public",
        "private",
        "extern",
        "delegate",
        "enum",
        "exception",
        "lazy",
        "inline",
        "use",
        "downcast",
        "upcast",
        "params",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "then",
        "elif",
        "else",
        "for",
        "to",
        "downto",
        "while",
        "do",
        "done",
        "match",
        "when",
        "with",
        "try",
        "finally",
        "return",
        "yield",
        "in",
        "begin",
        "end",
    };

    private static readonly HashSet<string> _constants = new() { "None", "Some", "Ok", "Error", "true", "false", "null" };

    private static readonly HashSet<string> _types = new()
    {
        "int",
        "int8",
        "int16",
        "int32",
        "int64",
        "uint",
        "uint8",
        "uint16",
        "uint32",
        "uint64",
        "byte",
        "sbyte",
        "nativeint",
        "float",
        "float32",
        "double",
        "single",
        "decimal",
        "bool",
        "char",
        "string",
        "unit",
        "obj",
        "list",
        "array",
        "option",
        "seq",
        "voption",
        "Result",
    };

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _types, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxBlockComment)
        {
            int start = c.Pos;
            int depth = state.Data;
            depth = ScanBlockComment(ref c, depth);
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
            if (depth > 0)
            {
                state.Data = depth;
                return;
            }
            state = default;
        }
        else if (state.Context == CtxVerbatimString)
        {
            int start = c.Pos;
            bool closed = ScanVerbatimBody(ref c);
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            if (!closed)
                return;
            state = default;
        }
        else if (state.Context == CtxTripleString)
        {
            int start = c.Pos;
            bool closed = c.ScanUntil("\"\"\"");
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            if (!closed)
                return;
            state = default;
        }
        else if (state.Context == CtxAttribute)
        {
            int start = c.Pos;
            bool closed = c.ScanUntil(">]");
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Annotation));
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

            if (ch == '/' && c.Peek() == '/')
            {
                int start = c.Pos;
                bool doc = c.Peek(2) == '/';
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, doc ? TokenKind.DocComment : TokenKind.Comment));
                break;
            }

            if (ch == '(' && c.Peek() == '*' && c.Peek(2) != ')')
            {
                int start = c.Pos;
                int depth = ScanBlockComment(ref c, 0);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                if (depth > 0)
                {
                    state.Context = CtxBlockComment;
                    state.Data = depth;
                    return;
                }
                continue;
            }

            if (ch == '[' && c.Peek() == '<')
            {
                int start = c.Pos;
                c.Advance(2);
                bool closed = c.ScanUntil(">]");
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Annotation));
                if (!closed)
                {
                    state.Context = CtxAttribute;
                    return;
                }
                continue;
            }

            if (ch == '#' && IsDirectiveStart(in c))
            {
                int start = c.Pos;
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Preprocessor));
                break;
            }

            if (ch == '@' && c.Peek() == '"')
            {
                int start = c.Pos;
                c.Advance(2);
                bool closed = ScanVerbatimBody(ref c);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                if (!closed)
                {
                    state.Context = CtxVerbatimString;
                    return;
                }
                continue;
            }

            if (ch == '"' && c.Peek() == '"' && c.Peek(2) == '"')
            {
                int start = c.Pos;
                c.Advance(3);
                bool closed = c.ScanUntil("\"\"\"");
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                if (!closed)
                {
                    state.Context = CtxTripleString;
                    return;
                }
                continue;
            }

            if (ch == '"')
            {
                int start = c.Pos;
                c.ScanString('"');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                continue;
            }

            if (ch == '\'' && IsCharLiteral(in c))
            {
                int start = c.Pos;
                c.ScanString('\'');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                continue;
            }

            if (LexerCursor.IsDigit(ch) || (ch == '.' && LexerCursor.IsDigit(c.Peek())))
            {
                int start = c.Pos;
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

            if (IsOperatorChar(ch))
            {
                int start = c.Pos;
                c.Advance();
                while (!c.Eof && IsOperatorChar(c.Current))
                    c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Operator));
                continue;
            }

            if (IsPunctuationChar(ch))
            {
                int start = c.Pos;
                c.Advance();
                output.Add(new CodeToken(start, 1, TokenKind.Punctuation));
                continue;
            }

            c.Advance();
            output.Add(new CodeToken(pos, 1, TokenKind.Default));

            if (c.Pos == pos)
                c.Advance();
        }
    }

    /// <summary>
    /// Scan a (possibly nested) <c>(* ... *)</c> block comment body starting at the cursor, beginning
    /// from an existing nesting <paramref name="depth"/> (0 when the opener is at the cursor). Returns
    /// the remaining open depth at end of line (0 when the comment closed on this line).
    /// </summary>
    private static int ScanBlockComment(ref LexerCursor c, int depth)
    {
        while (!c.Eof)
        {
            if (c.Current == '(' && c.Peek() == '*')
            {
                c.Advance(2);
                depth++;
                continue;
            }
            if (c.Current == '*' && c.Peek() == ')')
            {
                c.Advance(2);
                if (depth > 0)
                    depth--;
                if (depth == 0)
                    return 0;
                continue;
            }
            c.Advance();
        }
        return depth == 0 ? 1 : depth;
    }

    private static bool ScanVerbatimBody(ref LexerCursor c)
    {
        while (!c.Eof)
        {
            if (c.Current == '"')
            {
                if (c.Peek() == '"')
                {
                    c.Advance(2);
                    continue;
                }
                c.Advance();
                return true;
            }
            c.Advance();
        }
        return false;
    }

    private static bool IsDirectiveStart(in LexerCursor c)
    {
        char next = c.Peek();
        return char.IsLetter(next) || next == '!';
    }

    private static bool IsCharLiteral(in LexerCursor c)
    {
        char a = c.Peek(1);
        if (a == '\\')
            return true;
        return a != '\0' && a != '\'' && c.Peek(2) == '\'';
    }

    private static TokenKind Classify(string text, in LexerCursor c)
    {
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_controlKeywords.Contains(text))
            return TokenKind.ControlKeyword;
        if (_constants.Contains(text))
            return TokenKind.Constant;
        if (_types.Contains(text) || char.IsUpper(text[0]))
            return TokenKind.Type;

        if (NextNonSpaceIsCall(in c))
            return TokenKind.Function;

        return TokenKind.Default;
    }

    private static bool NextNonSpaceIsCall(in LexerCursor c)
    {
        int i = c.Pos;
        while (i < c.Length && (c.Line[i] == ' ' || c.Line[i] == '\t'))
            i++;
        return i < c.Length && c.Line[i] == '(';
    }

    private static bool IsOperatorChar(char ch) =>
        ch is '+' or '-' or '*' or '/' or '%' or '=' or '!' or '<' or '>' or '&' or '|' or '^' or '~' or '?' or ':' or '@' or '.';

    private static bool IsPunctuationChar(char ch) => ch is ',' or ';' or '(' or ')' or '{' or '}' or '[' or ']';
}
