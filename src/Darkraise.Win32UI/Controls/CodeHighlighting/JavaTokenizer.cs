namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for Java. Handles line and block comments, Javadoc doc comments
/// (<c>/** */</c>), annotations (<c>@Override</c>), string and character literals, numeric
/// literals, and classifies identifiers into keywords, control keywords, types, constants
/// (<c>true</c>/<c>false</c>/<c>null</c>) and call sites. Block comments and text blocks
/// (<c>"""</c>) carry across lines via <see cref="TokenizerState"/>.
/// </summary>
public sealed class JavaTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxDocComment = 2;
    private const int CtxTextBlock = 3;

    private static readonly HashSet<string> _keywords = new()
    {
        "abstract",
        "assert",
        "class",
        "const",
        "default",
        "enum",
        "exports",
        "extends",
        "final",
        "implements",
        "import",
        "instanceof",
        "interface",
        "module",
        "native",
        "new",
        "open",
        "opens",
        "package",
        "permits",
        "private",
        "protected",
        "provides",
        "public",
        "record",
        "requires",
        "sealed",
        "static",
        "strictfp",
        "super",
        "synchronized",
        "this",
        "to",
        "transient",
        "transitive",
        "uses",
        "var",
        "volatile",
        "with",
        "yield",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "else",
        "switch",
        "case",
        "for",
        "while",
        "do",
        "break",
        "continue",
        "return",
        "goto",
        "throw",
        "throws",
        "try",
        "catch",
        "finally",
    };

    private static readonly HashSet<string> _constants = new() { "true", "false", "null" };

    private static readonly HashSet<string> _types = new()
    {
        "boolean",
        "byte",
        "char",
        "double",
        "float",
        "int",
        "long",
        "short",
        "void",
        "String",
        "Object",
        "Integer",
        "Long",
        "Double",
        "Float",
        "Boolean",
        "Character",
        "Byte",
        "Short",
        "Number",
        "List",
        "Map",
        "Set",
        "Collection",
    };

    public CodeLanguage Language => CodeLanguage.Java;

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _types, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxBlockComment || state.Context == CtxDocComment)
        {
            var kind = state.Context == CtxDocComment ? TokenKind.DocComment : TokenKind.Comment;
            int start = c.Pos;
            bool closed = c.ScanUntil("*/");
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, kind));
            if (!closed)
                return;
            state = default;
        }
        else if (state.Context == CtxTextBlock)
        {
            int start = c.Pos;
            bool closed = ScanTextBlockBody(ref c);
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

            if (ch == '/' && c.Peek() == '/')
            {
                c.ScanToEnd();
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.Comment));
                break;
            }

            if (ch == '/' && c.Peek() == '*')
            {
                bool isDoc = c.Peek(2) == '*' && c.Peek(3) != '/';
                c.Advance(isDoc ? 3 : 2);
                bool closed = c.ScanUntil("*/");
                output.Add(new CodeToken(pos, c.Pos - pos, isDoc ? TokenKind.DocComment : TokenKind.Comment));
                if (!closed)
                {
                    state.Context = isDoc ? CtxDocComment : CtxBlockComment;
                    return;
                }
                continue;
            }

            if (ch == '@' && LexerCursor.IsIdentifierStart(c.Peek()))
            {
                ScanAnnotation(ref c, output);
                continue;
            }

            if (ch == '"' && c.Peek() == '"' && c.Peek(2) == '"')
            {
                c.Advance(3);
                bool closed = ScanTextBlockBody(ref c);
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.StringLiteral));
                if (!closed)
                {
                    state.Context = CtxTextBlock;
                    return;
                }
                continue;
            }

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
            if (c.Pos == pos)
                c.Advance();
            output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.Default));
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

    /// <summary>
    /// Scan a text-block (<c>"""</c>) body from after the opening fence. Returns true if the
    /// closing fence is found on this line, false if it continues to the next line.
    /// </summary>
    private static bool ScanTextBlockBody(ref LexerCursor c)
    {
        while (!c.Eof)
        {
            char ch = c.Current;
            if (ch == '\\')
            {
                c.Advance(2);
                continue;
            }
            if (ch == '"' && c.Peek() == '"' && c.Peek(2) == '"')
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
        ch is '+' or '-' or '*' or '/' or '%' or '=' or '!' or '<' or '>' or '&' or '|' or '^' or '~' or '?' or ':';

    private static bool IsPunctuationChar(char ch) => ch is '.' or ',' or ';' or '(' or ')' or '{' or '}' or '[' or ']';
}
