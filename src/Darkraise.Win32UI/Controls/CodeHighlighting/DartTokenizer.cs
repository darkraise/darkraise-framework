namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for Dart. Handles line, block and triple-slash documentation comments,
/// annotations (<c>@override</c>), raw / single- / double-quoted strings, triple-quoted
/// multi-line strings, numeric literals, and classifies identifiers into keywords, control
/// keywords, types, constants, and call sites. Block comments and triple-quoted strings carry
/// across lines via <see cref="TokenizerState"/>.
/// </summary>
public sealed class DartTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxDocBlockComment = 2;
    private const int CtxTripleString = 3;

    // Packed into state.Data while a triple-quoted string carries: low byte = quote char, bit 8 = raw.
    private const int RawFlag = 0x100;

    private static readonly HashSet<string> _keywords = new()
    {
        "abstract",
        "as",
        "async",
        "await",
        "class",
        "const",
        "covariant",
        "deferred",
        "enum",
        "export",
        "extends",
        "extension",
        "external",
        "factory",
        "final",
        "get",
        "hide",
        "implements",
        "import",
        "interface",
        "late",
        "library",
        "mixin",
        "new",
        "on",
        "operator",
        "part",
        "required",
        "sealed",
        "set",
        "show",
        "static",
        "super",
        "sync",
        "this",
        "typedef",
        "var",
        "with",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "assert",
        "break",
        "case",
        "catch",
        "continue",
        "default",
        "do",
        "else",
        "finally",
        "for",
        "if",
        "in",
        "is",
        "rethrow",
        "return",
        "switch",
        "throw",
        "try",
        "while",
        "yield",
    };

    private static readonly HashSet<string> _constants = new() { "true", "false", "null" };

    private static readonly HashSet<string> _types = new()
    {
        "int",
        "double",
        "num",
        "bool",
        "String",
        "List",
        "Map",
        "Set",
        "Iterable",
        "Object",
        "Future",
        "Stream",
        "void",
        "dynamic",
        "Never",
        "Function",
        "Symbol",
        "Record",
        "Type",
    };

    public CodeLanguage Language => CodeLanguage.Dart;

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _types, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context is CtxBlockComment or CtxDocBlockComment)
        {
            var kind = state.Context == CtxDocBlockComment ? TokenKind.DocComment : TokenKind.Comment;
            int start = c.Pos;
            bool closed = c.ScanUntil("*/");
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, kind));
            if (!closed)
                return;
            state = default;
        }
        else if (state.Context == CtxTripleString)
        {
            char quote = (char)(state.Data & 0xFF);
            bool raw = (state.Data & RawFlag) != 0;
            int start = c.Pos;
            bool closed = ScanTripleBody(ref c, quote, raw);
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

            int start = c.Pos;
            char ch = c.Current;

            if (ch == '/' && c.Peek() == '/')
            {
                var kind = c.Peek(2) == '/' ? TokenKind.DocComment : TokenKind.Comment;
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, kind));
                break;
            }

            if (ch == '/' && c.Peek() == '*')
            {
                bool doc = c.Peek(2) == '*';
                c.Advance(2);
                bool closed = c.ScanUntil("*/");
                output.Add(new CodeToken(start, c.Pos - start, doc ? TokenKind.DocComment : TokenKind.Comment));
                if (!closed)
                {
                    state.Context = doc ? CtxDocBlockComment : CtxBlockComment;
                    return;
                }
                continue;
            }

            if (ch == '@' && LexerCursor.IsIdentifierStart(c.Peek()))
            {
                ScanAnnotation(ref c, output);
                continue;
            }

            // Raw string: r"..." / r'...' (including triple-quoted raw strings).
            if ((ch is 'r' or 'R') && c.Peek() is '"' or '\'')
            {
                c.Advance(); // 'r'
                bool closed = ScanStringLiteral(ref c, ref state, raw: true);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                if (!closed && state.Context == CtxTripleString)
                    return;
                continue;
            }

            if (ch is '"' or '\'')
            {
                bool closed = ScanStringLiteral(ref c, ref state, raw: false);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                if (!closed && state.Context == CtxTripleString)
                    return;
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
            if (c.Pos == start)
                c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
        }
    }

    private static void ScanAnnotation(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        c.Advance(); // '@'
        c.ScanIdentifier();
        while (c.Current == '.' && LexerCursor.IsIdentifierStart(c.Peek()))
        {
            c.Advance();
            c.ScanIdentifier();
        }
        output.Add(new CodeToken(start, c.Pos - start, TokenKind.Annotation));
    }

    /// <summary>
    /// Scan a string literal whose opening quote sits at the cursor. Returns true when the literal
    /// closed on this line; false when a triple-quoted string runs to end of line (carry recorded
    /// in <paramref name="state"/>). The cursor's preceding <c>r</c> prefix (if any) is already
    /// consumed; <paramref name="raw"/> disables escape handling.
    /// </summary>
    private static bool ScanStringLiteral(ref LexerCursor c, ref TokenizerState state, bool raw)
    {
        char quote = c.Current;
        if (c.Peek(1) == quote && c.Peek(2) == quote)
        {
            c.Advance(3);
            bool closed = ScanTripleBody(ref c, quote, raw);
            if (closed)
                state = default;
            else
            {
                state.Context = CtxTripleString;
                state.Data = quote | (raw ? RawFlag : 0);
            }
            return closed;
        }

        c.ScanString(quote, raw ? '\0' : '\\');
        return true;
    }

    /// <summary>
    /// Advance through the body of a triple-quoted string (the opening triple, if present, is
    /// already consumed by the caller). Returns true when the closing triple is found on this line.
    /// </summary>
    private static bool ScanTripleBody(ref LexerCursor c, char quote, bool raw)
    {
        string terminator = new string(quote, 3);
        while (!c.Eof)
        {
            if (!raw && c.Current == '\\')
            {
                c.Advance(2);
                continue;
            }
            if (c.StartsWith(terminator))
            {
                c.Advance(3);
                return true;
            }
            c.Advance();
        }
        return false;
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

        int i = c.Pos;
        while (i < c.Length && (c.Line[i] == ' ' || c.Line[i] == '\t'))
            i++;
        if (i < c.Length && c.Line[i] == '(')
            return TokenKind.Function;

        return TokenKind.Default;
    }

    private static bool IsOperatorChar(char ch) =>
        ch is '+' or '-' or '*' or '/' or '%' or '=' or '!' or '<' or '>' or '&' or '|' or '^' or '~' or '?' or ':';

    private static bool IsPunctuationChar(char ch) => ch is '.' or ',' or ';' or '(' or ')' or '{' or '}' or '[' or ']';
}
