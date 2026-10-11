namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for Swift. Handles line and doc-line comments, nesting block / doc block
/// comments, single-line and triple-quoted multi-line strings, numeric literals, attributes
/// (<c>@available</c>), compiler directives (<c>#if</c>, <c>#selector</c>), and classifies
/// identifiers into declaration / modifier keywords, control keywords, types, constants and call
/// sites. Nesting block comments and multi-line strings carry across lines via
/// <see cref="TokenizerState"/>; <see cref="TokenizerState.Data"/> holds the block-comment nesting
/// depth while inside a comment.
/// </summary>
public sealed class SwiftTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxDocBlockComment = 2;
    private const int CtxMultilineString = 3;

    private static readonly HashSet<string> _keywords = new()
    {
        "associatedtype",
        "class",
        "deinit",
        "enum",
        "extension",
        "fileprivate",
        "func",
        "import",
        "init",
        "inout",
        "internal",
        "let",
        "open",
        "operator",
        "private",
        "protocol",
        "public",
        "rethrows",
        "static",
        "struct",
        "subscript",
        "typealias",
        "var",
        "actor",
        "async",
        "await",
        "convenience",
        "dynamic",
        "final",
        "indirect",
        "lazy",
        "mutating",
        "nonmutating",
        "optional",
        "override",
        "postfix",
        "precedence",
        "prefix",
        "required",
        "weak",
        "unowned",
        "as",
        "is",
        "some",
        "any",
        "where",
        "willSet",
        "didSet",
        "get",
        "set",
        "self",
        "Self",
        "super",
        "throws",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "else",
        "guard",
        "switch",
        "case",
        "default",
        "for",
        "in",
        "while",
        "repeat",
        "do",
        "break",
        "continue",
        "fallthrough",
        "return",
        "throw",
        "try",
        "catch",
        "defer",
        "yield",
    };

    private static readonly HashSet<string> _constants = new() { "true", "false", "nil" };

    private static readonly HashSet<string> _types = new()
    {
        "Int",
        "Int8",
        "Int16",
        "Int32",
        "Int64",
        "UInt",
        "UInt8",
        "UInt16",
        "UInt32",
        "UInt64",
        "Float",
        "Float32",
        "Float64",
        "Double",
        "Bool",
        "String",
        "Character",
        "Array",
        "Dictionary",
        "Set",
        "Optional",
        "Void",
        "Any",
        "AnyObject",
        "Result",
        "Error",
        "Substring",
        "Data",
    };

    public CodeLanguage Language => CodeLanguage.Swift;

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _types, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context is CtxBlockComment or CtxDocBlockComment)
        {
            bool doc = state.Context == CtxDocBlockComment;
            int start = c.Pos;
            int depth = ScanBlockComment(ref c, state.Data);
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, doc ? TokenKind.DocComment : TokenKind.Comment));
            if (depth > 0)
            {
                state.Data = depth;
                return;
            }
            state = default;
        }
        else if (state.Context == CtxMultilineString)
        {
            int start = c.Pos;
            bool closed = c.ScanUntil("\"\"\"");
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            if (!closed)
                return;
            state = default;
        }

        bool afterDot = false;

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
                bool doc = c.Peek(2) == '*' && c.Peek(3) != '/';
                c.Advance(2);
                int depth = ScanBlockComment(ref c, 1);
                output.Add(new CodeToken(pos, c.Pos - pos, doc ? TokenKind.DocComment : TokenKind.Comment));
                if (depth > 0)
                {
                    state.Context = doc ? CtxDocBlockComment : CtxBlockComment;
                    state.Data = depth;
                    return;
                }
                afterDot = false;
                continue;
            }

            if (ch == '"')
            {
                if (c.Peek() == '"' && c.Peek(2) == '"')
                {
                    c.Advance(3);
                    bool closed = c.ScanUntil("\"\"\"");
                    output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.StringLiteral));
                    if (!closed)
                    {
                        state.Context = CtxMultilineString;
                        return;
                    }
                }
                else
                {
                    c.ScanString('"');
                    output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.StringLiteral));
                }
                afterDot = false;
                continue;
            }

            if (ch == '@' && LexerCursor.IsIdentifierStart(c.Peek()))
            {
                c.Advance(); // '@'
                c.ScanIdentifier();
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.Annotation));
                afterDot = false;
                continue;
            }

            if (ch == '#' && LexerCursor.IsIdentifierStart(c.Peek()))
            {
                c.Advance(); // '#'
                c.ScanIdentifier();
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.Preprocessor));
                afterDot = false;
                continue;
            }

            if (ch == '.' && c.Peek() == '.')
            {
                int len = c.Peek(2) is '.' or '<' ? 3 : 2;
                c.Advance(len);
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.Operator));
                afterDot = false;
                continue;
            }

            if (LexerCursor.IsDigit(ch) || (ch == '.' && LexerCursor.IsDigit(c.Peek())))
            {
                c.ScanNumber();
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.Number));
                afterDot = false;
                continue;
            }

            if (LexerCursor.IsIdentifierStart(ch))
            {
                string text = c.ScanIdentifier();
                output.Add(new CodeToken(pos, c.Pos - pos, Classify(text, afterDot, in c)));
                afterDot = false;
                continue;
            }

            TokenKind fallback = ClassifyChar(ch);
            c.Advance();
            output.Add(new CodeToken(pos, c.Pos - pos, fallback));
            afterDot = ch == '.';

            if (c.Pos == pos)
                c.Advance();
        }
    }

    /// <summary>
    /// Scan a (possibly nesting) block-comment body starting at the cursor, beginning with the
    /// supplied open-nesting <paramref name="depth"/>. Consumes <c>/*</c> / <c>*/</c> pairs and
    /// returns the remaining depth (0 when the comment closed on this line).
    /// </summary>
    private static int ScanBlockComment(ref LexerCursor c, int depth)
    {
        while (!c.Eof)
        {
            if (c.StartsWith("/*"))
            {
                c.Advance(2);
                depth++;
                continue;
            }
            if (c.StartsWith("*/"))
            {
                c.Advance(2);
                depth--;
                if (depth <= 0)
                    return 0;
                continue;
            }
            c.Advance();
        }
        return depth;
    }

    private static TokenKind Classify(string text, bool afterDot, in LexerCursor c)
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

        if (afterDot)
            return TokenKind.Property;

        return TokenKind.Default;
    }

    private static bool NextNonSpaceIsCall(in LexerCursor c)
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
            '+' or '-' or '*' or '/' or '%' or '=' or '<' or '>' or '!' or '&' or '|' or '^' or '~' or '?' => TokenKind.Operator,
            _ => TokenKind.Default,
        };
}
