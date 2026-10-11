namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for JavaScript. Handles line and block comments, single/double-quoted
/// strings, multi-line template literals, regex literals (disambiguated from division by the
/// previous significant token), numbers, keywords, control keywords, constants, types,
/// functions and properties. Block comments and template literals carry across lines via
/// <see cref="TokenizerState"/>.
/// </summary>
public sealed class JavaScriptTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxTemplate = 2;

    private static readonly HashSet<string> _keywords = new()
    {
        "var",
        "let",
        "const",
        "function",
        "class",
        "extends",
        "static",
        "get",
        "set",
        "new",
        "delete",
        "typeof",
        "instanceof",
        "void",
        "in",
        "of",
        "this",
        "super",
        "import",
        "export",
        "from",
        "as",
        "default",
        "async",
        "with",
        "debugger",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "else",
        "for",
        "while",
        "do",
        "switch",
        "case",
        "break",
        "continue",
        "return",
        "throw",
        "try",
        "catch",
        "finally",
        "await",
        "yield",
    };

    private static readonly HashSet<string> _constants = new() { "true", "false", "null", "undefined", "NaN", "Infinity" };

    // Built-in globals offered for completion (JS is dynamically typed, so these aren't highlighted as types).
    private static readonly HashSet<string> _globals = new()
    {
        "Array",
        "Object",
        "String",
        "Number",
        "Boolean",
        "Symbol",
        "BigInt",
        "Date",
        "RegExp",
        "Function",
        "Promise",
        "Map",
        "Set",
        "WeakMap",
        "WeakSet",
        "JSON",
        "Math",
        "Error",
        "console",
        "document",
        "window",
        "globalThis",
        "parseInt",
        "parseFloat",
        "isNaN",
        "isFinite",
    };

    public CodeLanguage Language => CodeLanguage.JavaScript;

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _constants, .. _globals];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxBlockComment)
        {
            int s = c.Pos;
            bool closed = c.ScanUntil("*/");
            if (c.Pos > s)
                output.Add(new CodeToken(s, c.Pos - s, TokenKind.Comment));
            if (!closed)
                return;
            state.Context = CtxNone;
        }
        else if (state.Context == CtxTemplate)
        {
            int s = c.Pos;
            bool closed = ScanTemplateBody(ref c);
            if (c.Pos > s)
                output.Add(new CodeToken(s, c.Pos - s, TokenKind.StringLiteral));
            if (!closed)
                return;
            state.Context = CtxNone;
        }

        TokenKind prevKind = TokenKind.Default;
        char prevChar = '\0';
        bool hasPrev = false;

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
                continue;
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
                prevKind = TokenKind.Comment;
                prevChar = '/';
                hasPrev = true;
                continue;
            }

            if (ch == '/' && IsRegexPosition(hasPrev, prevKind, prevChar))
            {
                ScanRegex(ref c);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Regex));
                prevKind = TokenKind.Regex;
                prevChar = '/';
                hasPrev = true;
                continue;
            }

            if (ch is '"' or '\'')
            {
                c.ScanString(ch);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                prevKind = TokenKind.StringLiteral;
                prevChar = ch;
                hasPrev = true;
                continue;
            }

            if (ch == '`')
            {
                bool closed = ScanTemplateBody(ref c);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                if (!closed)
                {
                    state.Context = CtxTemplate;
                    return;
                }
                prevKind = TokenKind.StringLiteral;
                prevChar = '`';
                hasPrev = true;
                continue;
            }

            if (LexerCursor.IsDigit(ch) || (ch == '.' && LexerCursor.IsDigit(c.Peek())))
            {
                c.ScanNumber();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
                prevKind = TokenKind.Number;
                prevChar = c.Pos > start ? line[c.Pos - 1] : ch;
                hasPrev = true;
                continue;
            }

            if (LexerCursor.IsIdentifierStart(ch))
            {
                bool afterDot = prevKind == TokenKind.Punctuation && prevChar == '.';
                string id = c.ScanIdentifier();
                TokenKind kind = Classify(id, afterDot, ref c);
                output.Add(new CodeToken(start, c.Pos - start, kind));
                prevKind = kind;
                prevChar = id.Length > 0 ? id[id.Length - 1] : ch;
                hasPrev = true;
                continue;
            }

            TokenKind fallback = ClassifyChar(ch);
            c.Advance();
            if (c.Pos == start)
                c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, fallback));
            prevKind = fallback;
            prevChar = ch;
            hasPrev = true;
        }
    }

    private static TokenKind Classify(string text, bool afterDot, ref LexerCursor c)
    {
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_controlKeywords.Contains(text))
            return TokenKind.ControlKeyword;
        if (_constants.Contains(text))
            return TokenKind.Constant;

        if (afterDot)
            return TokenKind.Property;

        if (text.Length > 0 && char.IsUpper(text[0]))
            return TokenKind.Type;

        if (NextNonSpaceIsCall(ref c))
            return TokenKind.Function;

        return TokenKind.Default;
    }

    private static bool NextNonSpaceIsCall(ref LexerCursor c)
    {
        int i = c.Pos;
        while (i < c.Length && (c.Line[i] == ' ' || c.Line[i] == '\t'))
            i++;
        return i < c.Length && c.Line[i] == '(';
    }

    private static TokenKind ClassifyChar(char ch) =>
        ch switch
        {
            '(' or ')' or '{' or '}' or '[' or ']' or ',' or ';' or ':' or '.' => TokenKind.Punctuation,
            '+' or '-' or '*' or '/' or '%' or '=' or '<' or '>' or '!' or '&' or '|' or '^' or '~' or '?' or '@' =>
                TokenKind.Operator,
            _ => TokenKind.Default,
        };

    private static bool IsRegexPosition(bool hasPrev, TokenKind prevKind, char prevChar)
    {
        if (!hasPrev)
            return true;
        if (
            prevKind
            is TokenKind.Default
                or TokenKind.Type
                or TokenKind.Function
                or TokenKind.Property
                or TokenKind.Variable
                or TokenKind.Constant
                or TokenKind.Number
        )
            return false;
        if (prevKind == TokenKind.Punctuation && (prevChar == ')' || prevChar == ']'))
            return false;
        return true;
    }

    private static void ScanRegex(ref LexerCursor c)
    {
        c.Advance(); // opening '/'
        bool inClass = false;
        while (!c.Eof)
        {
            char ch = c.Current;
            if (ch == '\\')
            {
                c.Advance(2);
                continue;
            }
            if (ch == '[')
                inClass = true;
            else if (ch == ']')
                inClass = false;
            else if (ch == '/' && !inClass)
            {
                c.Advance();
                break;
            }
            c.Advance();
        }
        while (!c.Eof && char.IsLetter(c.Current))
            c.Advance();
    }

    private static bool ScanTemplateBody(ref LexerCursor c)
    {
        if (c.Current == '`')
            c.Advance();
        while (!c.Eof)
        {
            char ch = c.Current;
            if (ch == '\\')
            {
                c.Advance(2);
                continue;
            }
            c.Advance();
            if (ch == '`')
                return true;
        }
        return false;
    }
}
