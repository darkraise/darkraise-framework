namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for TypeScript (a superset of JavaScript). Handles line and block comments,
/// single/double-quoted strings, backtick template literals, regular-expression literals, numeric
/// literals, and TypeScript keywords, modifiers, and built-in types. Block comments and template
/// literals carry across lines via <see cref="TokenizerState"/>.
/// </summary>
public sealed class TypeScriptTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxTemplate = 2;

    private const char Backtick = (char)96;

    public CodeLanguage Language => CodeLanguage.TypeScript;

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
        "interface",
        "type",
        "enum",
        "namespace",
        "module",
        "declare",
        "abstract",
        "implements",
        "public",
        "private",
        "protected",
        "readonly",
        "override",
        "keyof",
        "infer",
        "satisfies",
        "is",
        "asserts",
        "out",
        "unique",
        "accessor",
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

    private static readonly HashSet<string> _types = new()
    {
        "string",
        "number",
        "boolean",
        "any",
        "unknown",
        "never",
        "void",
        "object",
        "symbol",
        "bigint",
    };

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _types, .. _constants];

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
            {
                state.Context = CtxBlockComment;
                return;
            }
            state.Context = CtxNone;
        }
        else if (state.Context == CtxTemplate)
        {
            if (ScanTemplate(ref c, output, ref state))
                return;
        }

        bool prevWasDot = false;

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int posBefore = c.Pos;
            char cur = c.Current;

            if (cur == '/' && c.Peek() == '/')
            {
                int start = c.Pos;
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                prevWasDot = false;
            }
            else if (cur == '/' && c.Peek() == '*')
            {
                int start = c.Pos;
                bool doc = c.Peek(2) == '*';
                bool closed = c.ScanUntil("*/");
                output.Add(new CodeToken(start, c.Pos - start, doc ? TokenKind.DocComment : TokenKind.Comment));
                if (!closed)
                {
                    state.Context = CtxBlockComment;
                    return;
                }
                prevWasDot = false;
            }
            else if (cur == '"' || cur == '\'')
            {
                int start = c.Pos;
                c.ScanString(cur);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                prevWasDot = false;
            }
            else if (cur == Backtick)
            {
                int start = c.Pos;
                c.Advance();
                state.Context = CtxTemplate;
                bool closedOnLine = ScanTemplateBody(ref c, output, start, ref state);
                if (!closedOnLine)
                    return;
                prevWasDot = false;
            }
            else if (cur == '/' && RegexAllowed(output))
            {
                int start = c.Pos;
                if (TryScanRegex(ref c))
                {
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Regex));
                    prevWasDot = false;
                }
                else
                {
                    c.Pos = start;
                    c.Advance();
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Operator));
                    prevWasDot = false;
                }
            }
            else if (LexerCursor.IsDigit(cur) || (cur == '.' && LexerCursor.IsDigit(c.Peek())))
            {
                int start = c.Pos;
                c.ScanNumber();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
                prevWasDot = false;
            }
            else if (LexerCursor.IsIdentifierStart(cur))
            {
                int start = c.Pos;
                string text = c.ScanIdentifier();
                output.Add(new CodeToken(start, c.Pos - start, ClassifyIdentifier(text, prevWasDot, ref c)));
                prevWasDot = false;
            }
            else if (cur == '.')
            {
                int start = c.Pos;
                c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Punctuation));
                prevWasDot = true;
            }
            else if (IsPunctuation(cur))
            {
                int start = c.Pos;
                c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Punctuation));
                prevWasDot = false;
            }
            else if (IsOperatorChar(cur))
            {
                int start = c.Pos;
                c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Operator));
                prevWasDot = false;
            }
            else
            {
                int start = c.Pos;
                c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
                prevWasDot = false;
            }

            if (c.Pos == posBefore)
                c.Advance();
        }
    }

    private static bool ScanTemplate(ref LexerCursor c, List<CodeToken> output, ref TokenizerState state)
    {
        int start = c.Pos;
        return !ScanTemplateBody(ref c, output, start, ref state);
    }

    private static bool ScanTemplateBody(ref LexerCursor c, List<CodeToken> output, int start, ref TokenizerState state)
    {
        while (!c.Eof)
        {
            char ch = c.Current;
            if (ch == '\\')
            {
                c.Advance(2);
                continue;
            }
            if (ch == Backtick)
            {
                c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                state.Context = CtxNone;
                return true;
            }
            c.Advance();
        }
        if (c.Pos > start)
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
        state.Context = CtxTemplate;
        return false;
    }

    private static bool TryScanRegex(ref LexerCursor c)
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
                while (!c.Eof && char.IsLetter(c.Current))
                    c.Advance();
                return true;
            }
            c.Advance();
        }
        return false;
    }

    private static bool RegexAllowed(List<CodeToken> output)
    {
        for (int i = output.Count - 1; i >= 0; i--)
        {
            var kind = output[i].Kind;
            if (kind == TokenKind.Comment || kind == TokenKind.DocComment)
                continue;
            return kind switch
            {
                TokenKind.Number => false,
                TokenKind.StringLiteral => false,
                TokenKind.Regex => false,
                TokenKind.Default => false,
                TokenKind.Type => false,
                TokenKind.Variable => false,
                TokenKind.Property => false,
                TokenKind.Constant => false,
                TokenKind.Punctuation => true,
                TokenKind.Operator => true,
                TokenKind.Keyword => true,
                TokenKind.ControlKeyword => true,
                _ => true,
            };
        }
        return true;
    }

    private static TokenKind ClassifyIdentifier(string text, bool prevWasDot, ref LexerCursor c)
    {
        if (prevWasDot)
        {
            int save = c.Pos;
            c.SkipWhitespace();
            bool isCall = c.Current == '(';
            c.Pos = save;
            return isCall ? TokenKind.Function : TokenKind.Property;
        }

        if (_constants.Contains(text))
            return TokenKind.Constant;
        if (_controlKeywords.Contains(text))
            return TokenKind.ControlKeyword;
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_types.Contains(text) || char.IsUpper(text[0]))
            return TokenKind.Type;

        int savePos = c.Pos;
        c.SkipWhitespace();
        bool call = c.Current == '(';
        c.Pos = savePos;
        return call ? TokenKind.Function : TokenKind.Default;
    }

    private static bool IsPunctuation(char ch) => ch is '(' or ')' or '{' or '}' or '[' or ']' or ',' or ';' or ':';

    private static bool IsOperatorChar(char ch) =>
        ch is '+' or '-' or '*' or '/' or '%' or '=' or '<' or '>' or '!' or '&' or '|' or '^' or '~' or '?' or '.' or '@';
}
