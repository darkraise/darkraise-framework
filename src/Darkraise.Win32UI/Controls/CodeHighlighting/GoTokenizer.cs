namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for Go. Handles line and block comments, interpreted strings (with escapes),
/// raw backtick strings, rune literals, numeric literals (hex/octal/binary/float/imaginary), and
/// classifies identifiers into keywords, control keywords, built-in functions and primitive types,
/// constants and call sites. Block comments and raw strings carry across lines via
/// <see cref="TokenizerState"/>.
/// </summary>
public sealed class GoTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxRawString = 2;

    private static readonly HashSet<string> _keywords = new()
    {
        "package",
        "import",
        "func",
        "var",
        "const",
        "type",
        "struct",
        "interface",
        "map",
        "chan",
        "defer",
        "go",
        "range",
        "fallthrough",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "else",
        "for",
        "switch",
        "case",
        "default",
        "select",
        "break",
        "continue",
        "return",
        "goto",
    };

    private static readonly HashSet<string> _constants = new() { "nil", "true", "false", "iota" };

    // Lowercase primitive types are highlighted as types (unlike Go's identifier-only convention).
    private static readonly HashSet<string> _types = new()
    {
        "bool",
        "string",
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
        "uintptr",
        "byte",
        "rune",
        "float32",
        "float64",
        "complex64",
        "complex128",
        "error",
        "any",
        "comparable",
    };

    // Built-in functions; treated as types so call sites stay distinct from the primitive set.
    private static readonly HashSet<string> _builtins = new()
    {
        "make",
        "new",
        "len",
        "cap",
        "append",
        "copy",
        "delete",
        "panic",
        "recover",
        "close",
        "complex",
        "real",
        "imag",
        "print",
        "println",
        "min",
        "max",
        "clear",
    };

    public CodeLanguage Language => CodeLanguage.Go;

    private static readonly string[] _completionWords =
    [
        .. _keywords,
        .. _controlKeywords,
        .. _types,
        .. _builtins,
        .. _constants,
    ];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxBlockComment)
        {
            int start = c.Pos;
            bool closed = c.ScanUntil("*/");
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
            if (!closed)
                return;
            state.Context = CtxNone;
        }
        else if (state.Context == CtxRawString)
        {
            int start = c.Pos;
            bool closed = c.ScanUntil("`");
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            if (!closed)
                return;
            state.Context = CtxNone;
        }

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int start = c.Pos;
            char ch = c.Current;

            if (ch == '/' && c.Peek() == '/')
            {
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                break;
            }

            if (ch == '/' && c.Peek() == '*')
            {
                c.Advance(2);
                bool closed = c.ScanUntil("*/");
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                if (!closed)
                {
                    state.Context = CtxBlockComment;
                    return;
                }
                continue;
            }

            if (ch == '`')
            {
                c.Advance();
                bool closed = c.ScanUntil("`");
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                if (!closed)
                {
                    state.Context = CtxRawString;
                    return;
                }
                continue;
            }

            if (ch == '"')
            {
                c.ScanString('"');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                continue;
            }

            if (ch == '\'')
            {
                c.ScanString('\'');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                continue;
            }

            if (LexerCursor.IsDigit(ch) || (ch == '.' && LexerCursor.IsDigit(c.Peek())))
            {
                c.ScanNumber();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
                continue;
            }

            if (LexerCursor.IsIdentifierStart(ch))
            {
                string text = c.ScanIdentifier();
                output.Add(new CodeToken(start, c.Pos - start, Classify(text, in c)));
                continue;
            }

            if (IsOperatorChar(ch))
            {
                c.Advance();
                output.Add(new CodeToken(start, 1, TokenKind.Operator));
                continue;
            }

            if (IsPunctuationChar(ch))
            {
                c.Advance();
                output.Add(new CodeToken(start, 1, TokenKind.Punctuation));
                continue;
            }

            c.Advance();
            output.Add(new CodeToken(start, 1, TokenKind.Default));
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

        bool isCall = NextNonSpaceIsCall(in c);
        if (_builtins.Contains(text))
            return isCall ? TokenKind.Function : TokenKind.Type;
        if (_types.Contains(text))
            return TokenKind.Type;
        if (char.IsUpper(text[0]))
            return TokenKind.Type;
        if (isCall)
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
        ch is '+' or '-' or '*' or '/' or '%' or '=' or '!' or '<' or '>' or '&' or '|' or '^' or '~' or ':';

    private static bool IsPunctuationChar(char ch) => ch is '.' or ',' or ';' or '(' or ')' or '{' or '}' or '[' or ']';
}
