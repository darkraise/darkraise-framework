namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for C source. Handles line and block comments, doc comments
/// (<c>///</c>, <c>/** */</c>), preprocessor directives (with the include target coloured as a
/// string), string and character literals, numeric literals, and classifies identifiers into
/// keywords, control keywords, built-in types, constants, and call sites. Block comments carry
/// across lines via <see cref="TokenizerState"/>. Capitalized identifiers are <b>not</b>
/// auto-classified as types (C has no such convention).
/// </summary>
public sealed class CTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxDocBlockComment = 2;

    public CodeLanguage Language => CodeLanguage.C;

    private static readonly HashSet<string> _keywords = new()
    {
        "auto",
        "const",
        "enum",
        "extern",
        "inline",
        "register",
        "restrict",
        "signed",
        "sizeof",
        "static",
        "struct",
        "typedef",
        "union",
        "unsigned",
        "volatile",
        "_Alignas",
        "_Alignof",
        "_Atomic",
        "_Noreturn",
        "_Static_assert",
        "_Thread_local",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "else",
        "switch",
        "case",
        "default",
        "for",
        "while",
        "do",
        "break",
        "continue",
        "return",
        "goto",
    };

    private static readonly HashSet<string> _types = new()
    {
        "char",
        "short",
        "int",
        "long",
        "float",
        "double",
        "void",
        "bool",
        "_Bool",
        "_Complex",
        "_Imaginary",
        "size_t",
        "ssize_t",
        "ptrdiff_t",
        "wchar_t",
        "int8_t",
        "int16_t",
        "int32_t",
        "int64_t",
        "uint8_t",
        "uint16_t",
        "uint32_t",
        "uint64_t",
        "intptr_t",
        "uintptr_t",
        "FILE",
        "va_list",
    };

    private static readonly HashSet<string> _constants = new() { "NULL", "true", "false", "EOF" };

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _types, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context is CtxBlockComment or CtxDocBlockComment)
        {
            bool doc = state.Context == CtxDocBlockComment;
            int start = c.Pos;
            bool closed = c.ScanUntil("*/");
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, doc ? TokenKind.DocComment : TokenKind.Comment));
            if (!closed)
                return;
            state = default;
        }

        c.SkipWhitespace();
        if (!c.Eof && c.Current == '#')
        {
            ScanPreprocessor(ref c, output);
            return;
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
                bool doc = c.Peek(2) == '/';
                c.ScanToEnd();
                output.Add(new CodeToken(pos, c.Pos - pos, doc ? TokenKind.DocComment : TokenKind.Comment));
                break;
            }

            if (ch == '/' && c.Peek() == '*')
            {
                bool doc = c.Peek(2) == '*';
                c.Advance(2);
                bool closed = c.ScanUntil("*/");
                output.Add(new CodeToken(pos, c.Pos - pos, doc ? TokenKind.DocComment : TokenKind.Comment));
                if (!closed)
                {
                    state.Context = doc ? CtxDocBlockComment : CtxBlockComment;
                    return;
                }
                continue;
            }

            // String / char literals, allowing the C11 prefixes L, u, U, u8.
            if (ch is '"' or '\'')
            {
                c.ScanString(ch);
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.StringLiteral));
                continue;
            }

            if (TryStringPrefix(in c, out int prefixLength))
            {
                c.Advance(prefixLength);
                c.ScanString(c.Current);
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.StringLiteral));
                continue;
            }

            if (LexerCursor.IsDigit(ch) || (ch == '.' && LexerCursor.IsDigit(c.Peek())))
            {
                c.ScanNumber();
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.Number));
                continue;
            }

            if (LexerCursor.IsIdentifierStart(ch))
            {
                string text = c.ScanIdentifier();
                output.Add(new CodeToken(pos, c.Pos - pos, Classify(text, in c)));
                continue;
            }

            EmitFallback(ref c, output);

            if (c.Pos == pos)
                c.Advance();
        }
    }

    private static void ScanPreprocessor(ref LexerCursor c, List<CodeToken> output)
    {
        int hashStart = c.Pos;
        c.Advance(); // '#'
        c.SkipWhitespace();
        int directiveStart = c.Pos;
        while (!c.Eof && LexerCursor.IsIdentifierPart(c.Current))
            c.Advance();
        bool isInclude = c.Pos > directiveStart && c.Line.Substring(directiveStart, c.Pos - directiveStart) == "include";
        output.Add(new CodeToken(hashStart, c.Pos - hashStart, TokenKind.Preprocessor));

        if (!isInclude)
        {
            if (c.Pos < c.Length)
                output.Add(new CodeToken(c.Pos, c.Length - c.Pos, TokenKind.Preprocessor));
            c.ScanToEnd();
            return;
        }

        c.SkipWhitespace();
        if (!c.Eof && c.Current == '<')
        {
            int start = c.Pos;
            c.ScanUntil(">");
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
        }
        else if (!c.Eof && c.Current == '"')
        {
            int start = c.Pos;
            c.ScanString('"');
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
        }

        if (c.Pos < c.Length)
            output.Add(new CodeToken(c.Pos, c.Length - c.Pos, TokenKind.Preprocessor));
        c.ScanToEnd();
    }

    private static bool TryStringPrefix(in LexerCursor c, out int prefixLength)
    {
        prefixLength = 0;
        if (c.Current == 'L' && c.Peek() is '"' or '\'')
            prefixLength = 1;
        else if (c.Current is 'u' or 'U' && c.Peek() is '"' or '\'')
            prefixLength = 1;
        else if (c.Current == 'u' && c.Peek() == '8' && c.Peek(2) == '"')
            prefixLength = 2;
        return prefixLength > 0;
    }

    private static TokenKind Classify(string text, in LexerCursor c)
    {
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_controlKeywords.Contains(text))
            return TokenKind.ControlKeyword;
        if (_constants.Contains(text))
            return TokenKind.Constant;
        if (_types.Contains(text))
            return TokenKind.Type;

        int i = c.Pos;
        while (i < c.Length && (c.Line[i] == ' ' || c.Line[i] == '\t'))
            i++;
        if (i < c.Length && c.Line[i] == '(')
            return TokenKind.Function;

        return TokenKind.Default;
    }

    private static void EmitFallback(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        char ch = c.Current;
        TokenKind kind =
            ch is '(' or ')' or '[' or ']' or '{' or '}' or ',' or ';' or ':' or '.' ? TokenKind.Punctuation
            : IsOperatorChar(ch) ? TokenKind.Operator
            : TokenKind.Default;
        c.Advance();
        output.Add(new CodeToken(start, c.Pos - start, kind));
    }

    private static bool IsOperatorChar(char ch) =>
        ch is '+' or '-' or '*' or '/' or '%' or '=' or '!' or '<' or '>' or '&' or '|' or '^' or '~' or '?';
}
