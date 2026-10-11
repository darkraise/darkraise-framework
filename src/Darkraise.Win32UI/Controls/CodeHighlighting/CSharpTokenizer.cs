namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for C#. Handles line and block comments, doc comments, preprocessor
/// directives, regular / interpolated / verbatim strings, char literals, numeric literals, and
/// classifies identifiers into keywords, control keywords, types, constants, and call sites.
/// Block comments and verbatim strings carry across lines via <see cref="TokenizerState"/>.
/// </summary>
public sealed class CSharpTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxVerbatimString = 2;

    private static readonly HashSet<string> _keywords = new()
    {
        "abstract",
        "as",
        "base",
        "class",
        "const",
        "delegate",
        "enum",
        "event",
        "explicit",
        "extern",
        "fixed",
        "get",
        "implicit",
        "init",
        "interface",
        "internal",
        "namespace",
        "new",
        "operator",
        "out",
        "override",
        "params",
        "partial",
        "private",
        "protected",
        "public",
        "readonly",
        "record",
        "ref",
        "sealed",
        "set",
        "stackalloc",
        "static",
        "struct",
        "this",
        "unsafe",
        "using",
        "virtual",
        "volatile",
        "where",
        "with",
        "var",
        "value",
        "async",
        "global",
        "nameof",
        "sizeof",
        "typeof",
        "checked",
        "unchecked",
        "default",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "else",
        "switch",
        "case",
        "for",
        "foreach",
        "while",
        "do",
        "break",
        "continue",
        "return",
        "goto",
        "throw",
        "try",
        "catch",
        "finally",
        "yield",
        "await",
        "lock",
        "in",
        "when",
        "is",
    };

    private static readonly HashSet<string> _constants = new() { "true", "false", "null" };

    private static readonly HashSet<string> _types = new()
    {
        "bool",
        "byte",
        "sbyte",
        "char",
        "decimal",
        "double",
        "float",
        "int",
        "uint",
        "long",
        "ulong",
        "short",
        "ushort",
        "object",
        "string",
        "void",
        "dynamic",
        "nint",
        "nuint",
    };

    public CodeLanguage Language => CodeLanguage.CSharp;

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
                return;
            state.Context = CtxNone;
        }
        else if (state.Context == CtxVerbatimString)
        {
            int start = c.Pos;
            bool closed = ScanVerbatimBody(ref c);
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            if (!closed)
                return;
            state.Context = CtxNone;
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

            int start = c.Pos;
            char ch = c.Current;

            if (ch == '/' && c.Peek() == '/')
            {
                if (c.Peek(2) == '/')
                {
                    c.ScanToEnd();
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.DocComment));
                }
                else
                {
                    c.ScanToEnd();
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                }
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

            if (ch == '@' && c.Peek() == '"')
            {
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

            if ((ch == '@' && c.Peek() == '$' && c.Peek(2) == '"') || (ch == '$' && c.Peek() == '@' && c.Peek(2) == '"'))
            {
                c.Advance(3);
                bool closed = ScanVerbatimBody(ref c);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                if (!closed)
                {
                    state.Context = CtxVerbatimString;
                    return;
                }
                continue;
            }

            if (ch == '$' && c.Peek() == '"')
            {
                c.Advance();
                c.ScanString('"');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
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
                output.Add(new CodeToken(start, c.Pos - start, Classify(text, ref c)));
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

    private static TokenKind Classify(string text, ref LexerCursor c)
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
