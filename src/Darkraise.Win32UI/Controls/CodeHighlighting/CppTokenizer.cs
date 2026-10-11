namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for C++. Handles line and block comments, doc comments (<c>///</c> and
/// <c>/** */</c>), preprocessor directives, character literals, regular and raw (<c>R"(...)"</c>)
/// strings, numeric literals, and classifies identifiers into declaration keywords, control
/// keywords, built-in types, constants, and call sites. Block comments and unterminated raw
/// strings carry across lines via <see cref="TokenizerState"/>.
/// </summary>
public sealed class CppTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxDocBlockComment = 2;
    private const int CtxRawString = 3;

    public CodeLanguage Language => CodeLanguage.Cpp;

    private static readonly HashSet<string> _keywords = new()
    {
        "alignas",
        "alignof",
        "and",
        "and_eq",
        "asm",
        "auto",
        "bitand",
        "bitor",
        "class",
        "compl",
        "concept",
        "const",
        "consteval",
        "constexpr",
        "constinit",
        "const_cast",
        "decltype",
        "delete",
        "dynamic_cast",
        "enum",
        "explicit",
        "export",
        "extern",
        "friend",
        "inline",
        "mutable",
        "namespace",
        "new",
        "noexcept",
        "not",
        "not_eq",
        "operator",
        "or",
        "or_eq",
        "override",
        "private",
        "protected",
        "public",
        "register",
        "reinterpret_cast",
        "requires",
        "sizeof",
        "static",
        "static_assert",
        "static_cast",
        "struct",
        "template",
        "this",
        "thread_local",
        "typedef",
        "typeid",
        "typename",
        "union",
        "using",
        "virtual",
        "volatile",
        "xor",
        "xor_eq",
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
        "throw",
        "try",
        "catch",
        "co_await",
        "co_return",
        "co_yield",
    };

    private static readonly HashSet<string> _constants = new() { "true", "false", "nullptr", "NULL" };

    private static readonly HashSet<string> _types = new()
    {
        "bool",
        "char",
        "char8_t",
        "char16_t",
        "char32_t",
        "double",
        "float",
        "int",
        "long",
        "short",
        "signed",
        "unsigned",
        "void",
        "wchar_t",
        "size_t",
        "ssize_t",
        "ptrdiff_t",
        "intptr_t",
        "uintptr_t",
        "int8_t",
        "int16_t",
        "int32_t",
        "int64_t",
        "uint8_t",
        "uint16_t",
        "uint32_t",
        "uint64_t",
        "string",
        "wstring",
        "string_view",
        "vector",
        "map",
        "unordered_map",
        "set",
        "unordered_set",
        "array",
        "pair",
        "tuple",
        "shared_ptr",
        "unique_ptr",
        "weak_ptr",
        "optional",
        "variant",
        "function",
        "ostream",
        "istream",
    };

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _types, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxBlockComment || state.Context == CtxDocBlockComment)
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
        else if (state.Context == CtxRawString)
        {
            int start = c.Pos;
            bool closed = ScanRawBody(ref c);
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            if (!closed)
                return;
            state = default;
        }

        c.SkipWhitespace();
        if (!c.Eof && c.Current == '#')
        {
            int start = c.Pos;
            c.ScanToEnd();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Preprocessor));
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

            if (TryScanRawString(ref c, ref state, output))
                continue;

            if (ch == '"')
            {
                c.ScanString('"');
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.StringLiteral));
                continue;
            }

            if (ch == '\'')
            {
                c.ScanString('\'');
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

            if (IsOperatorChar(ch))
            {
                c.Advance();
                output.Add(new CodeToken(pos, 1, TokenKind.Operator));
                continue;
            }

            if (IsPunctuationChar(ch))
            {
                c.Advance();
                output.Add(new CodeToken(pos, 1, TokenKind.Punctuation));
                continue;
            }

            c.Advance();
            output.Add(new CodeToken(pos, 1, TokenKind.Default));

            if (c.Pos == pos)
                c.Advance();
        }
    }

    private static bool TryScanRawString(ref LexerCursor c, ref TokenizerState state, List<CodeToken> output)
    {
        // Optional encoding prefix (u8 / u / U / L) then R"delim( ... )delim".
        int rOffset = 0;
        if (c.Current is 'u' && c.Peek() == '8' && c.Peek(2) == 'R')
            rOffset = 2;
        else if (c.Current is 'u' or 'U' or 'L' && c.Peek() == 'R')
            rOffset = 1;

        bool plainR = c.Current == 'R' && c.Peek() == '"';
        bool prefixedR = rOffset > 0 && c.Peek(rOffset) == 'R' && c.Peek(rOffset + 1) == '"';
        if (!plainR && !prefixedR)
            return false;

        int start = c.Pos;
        c.Advance(rOffset); // encoding prefix
        c.Advance(2); // R"
        // Simple form: assume an empty delimiter R"( ... )". Degrade gracefully on anything else.
        bool closed = ScanRawBody(ref c);
        if (!closed)
            state.Context = CtxRawString;
        output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
        return true;
    }

    private static bool ScanRawBody(ref LexerCursor c)
    {
        while (!c.Eof)
        {
            if (c.Current == ')' && c.Peek() == '"')
            {
                c.Advance(2);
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
