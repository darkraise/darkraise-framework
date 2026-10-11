namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for Kotlin. Handles line comments, block comments, KDoc doc comments,
/// annotations, single/double-quoted strings, triple-quoted raw strings, character literals,
/// numeric literals, and classifies identifiers into keywords, control keywords, types,
/// constants, and call sites. Block comments, KDoc, and raw strings carry across lines via
/// <see cref="TokenizerState"/>.
/// </summary>
public sealed class KotlinTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxDocComment = 2;
    private const int CtxRawString = 3;

    private static readonly HashSet<string> _keywords = new()
    {
        "fun",
        "val",
        "var",
        "class",
        "object",
        "interface",
        "data",
        "sealed",
        "enum",
        "annotation",
        "companion",
        "init",
        "constructor",
        "open",
        "abstract",
        "final",
        "override",
        "private",
        "protected",
        "public",
        "internal",
        "inline",
        "noinline",
        "crossinline",
        "lateinit",
        "const",
        "vararg",
        "suspend",
        "operator",
        "infix",
        "external",
        "tailrec",
        "reified",
        "package",
        "import",
        "typealias",
        "by",
        "where",
        "out",
        "in",
        "is",
        "as",
        "this",
        "super",
        "field",
        "get",
        "set",
        "value",
        "actual",
        "expect",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "else",
        "when",
        "for",
        "while",
        "do",
        "break",
        "continue",
        "return",
        "throw",
        "try",
        "catch",
        "finally",
        "yield",
    };

    private static readonly HashSet<string> _constants = new() { "true", "false", "null" };

    private static readonly HashSet<string> _types = new()
    {
        "Int",
        "Long",
        "Short",
        "Byte",
        "Float",
        "Double",
        "Boolean",
        "Char",
        "String",
        "Unit",
        "Nothing",
        "Any",
        "Array",
        "List",
        "MutableList",
        "Map",
        "MutableMap",
        "Set",
        "MutableSet",
        "Collection",
        "Iterable",
        "Sequence",
        "Pair",
        "Triple",
        "Number",
    };

    public CodeLanguage Language => CodeLanguage.Kotlin;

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
        else if (state.Context == CtxDocComment)
        {
            int start = c.Pos;
            bool closed = c.ScanUntil("*/");
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.DocComment));
            if (!closed)
                return;
            state.Context = CtxNone;
        }
        else if (state.Context == CtxRawString)
        {
            int start = c.Pos;
            bool closed = c.ScanUntil("\"\"\"");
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
                bool isDoc = c.Peek(2) == '*' && c.Peek(3) != '/';
                c.Advance(2);
                bool closed = c.ScanUntil("*/");
                TokenKind kind = isDoc ? TokenKind.DocComment : TokenKind.Comment;
                output.Add(new CodeToken(start, c.Pos - start, kind));
                if (!closed)
                {
                    state.Context = isDoc ? CtxDocComment : CtxBlockComment;
                    return;
                }
                continue;
            }

            if (ch == '"' && c.Peek() == '"' && c.Peek(2) == '"')
            {
                c.Advance(3);
                bool closed = c.ScanUntil("\"\"\"");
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

            if (ch == '@' && LexerCursor.IsIdentifierStart(c.Peek()))
            {
                ScanAnnotation(ref c, output);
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
            if (c.Pos == start)
                c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
        }
    }

    private static void ScanAnnotation(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        c.Advance(); // '@'
        if (LexerCursor.IsIdentifierStart(c.Current))
        {
            c.ScanIdentifier();
            while (c.Current == '.' && LexerCursor.IsIdentifierStart(c.Peek()))
            {
                c.Advance();
                c.ScanIdentifier();
            }
        }
        output.Add(new CodeToken(start, c.Pos - start, TokenKind.Annotation));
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
