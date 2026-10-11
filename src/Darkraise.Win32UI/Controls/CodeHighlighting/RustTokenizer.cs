namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for Rust. Handles line comments, nested block comments, doc comments
/// (<c>///</c>, <c>//!</c>, <c>/** */</c>, <c>/*! */</c>), attributes (<c>#[...]</c> / <c>#![...]</c>),
/// char literals and string literals, raw strings (<c>r"..."</c> / <c>r#"..."#</c>), byte strings,
/// lifetimes, numeric literals, macro calls, and classifies identifiers into keywords, control
/// keywords, types, constants and call sites. Nested block comments and raw strings carry across
/// lines via <see cref="TokenizerState"/>.
/// </summary>
public sealed class RustTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxDocBlockComment = 2;
    private const int CtxRawString = 3;

    private static readonly HashSet<string> _keywords = new()
    {
        "as",
        "async",
        "await",
        "const",
        "crate",
        "dyn",
        "enum",
        "extern",
        "fn",
        "impl",
        "let",
        "mod",
        "move",
        "mut",
        "pub",
        "ref",
        "self",
        "Self",
        "static",
        "struct",
        "super",
        "trait",
        "type",
        "union",
        "unsafe",
        "use",
        "where",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "else",
        "match",
        "loop",
        "while",
        "for",
        "in",
        "break",
        "continue",
        "return",
        "yield",
    };

    private static readonly HashSet<string> _constants = new() { "true", "false", "None", "Some", "Ok", "Err" };

    private static readonly HashSet<string> _types = new()
    {
        "i8",
        "i16",
        "i32",
        "i64",
        "i128",
        "isize",
        "u8",
        "u16",
        "u32",
        "u64",
        "u128",
        "usize",
        "f32",
        "f64",
        "bool",
        "char",
        "str",
        "String",
        "Vec",
        "Option",
        "Result",
        "Box",
        "Rc",
        "Arc",
        "Cell",
        "RefCell",
        "HashMap",
        "HashSet",
        "BTreeMap",
        "BTreeSet",
    };

    public CodeLanguage Language => CodeLanguage.Rust;

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _types, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxBlockComment || state.Context == CtxDocBlockComment)
        {
            var kind = state.Context == CtxDocBlockComment ? TokenKind.DocComment : TokenKind.Comment;
            int start = c.Pos;
            int depth = state.Data;
            bool closed = ResumeBlockComment(ref c, ref depth);
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, kind));
            if (!closed)
            {
                state.Data = depth;
                return;
            }
            state = default;
        }
        else if (state.Context == CtxRawString)
        {
            int start = c.Pos;
            int hashes = state.Data;
            bool closed = ResumeRawString(ref c, hashes);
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

            int loopStart = c.Pos;
            char ch = c.Current;

            // Line and doc comments.
            if (ch == '/' && c.Peek() == '/')
            {
                int start = c.Pos;
                char third = c.Peek(2);
                // /// is a doc comment, but //// (or more) is an ordinary comment again.
                bool isDoc = (third == '/' && c.Peek(3) != '/') || (third == '!');
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, isDoc ? TokenKind.DocComment : TokenKind.Comment));
                break;
            }

            // Block / nested block comments, including /** */ and /*! */ doc blocks.
            if (ch == '/' && c.Peek() == '*')
            {
                int start = c.Pos;
                char third = c.Peek(2);
                bool isDoc = (third == '*' && c.Peek(3) != '*' && c.Peek(3) != '/') || (third == '!');
                c.Advance(2);
                int depth = 1;
                bool closed = ResumeBlockComment(ref c, ref depth);
                output.Add(new CodeToken(start, c.Pos - start, isDoc ? TokenKind.DocComment : TokenKind.Comment));
                if (!closed)
                {
                    state.Context = isDoc ? CtxDocBlockComment : CtxBlockComment;
                    state.Data = depth;
                    return;
                }
                continue;
            }

            // Attributes: #[...] and inner attributes #![...].
            if (ch == '#' && (c.Peek() == '[' || (c.Peek() == '!' && c.Peek(2) == '[')))
            {
                int start = c.Pos;
                c.Advance(c.Peek() == '!' ? 2 : 1); // consume '#' (and optional '!')
                ScanBalancedBracket(ref c);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Annotation));
                continue;
            }

            // Raw / byte-raw strings: r"...", r#"..."#, br"...", br#"..."#.
            if (TryScanRawStringStart(ref c, ref state, output))
                continue;

            // Byte string b"..." and byte char b'...'.
            if ((ch == 'b') && (c.Peek() == '"' || c.Peek() == '\''))
            {
                int start = c.Pos;
                c.Advance(); // 'b'
                c.ScanString(c.Current);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                continue;
            }

            if (ch == '"')
            {
                int start = c.Pos;
                c.ScanString('"');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                continue;
            }

            // Single quote: either a char literal ('x', '\n') or a lifetime ('a, 'static).
            if (ch == '\'')
            {
                int start = c.Pos;
                if (IsCharLiteral(in c))
                {
                    c.ScanString('\'');
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                }
                else
                {
                    c.Advance(); // the apostrophe
                    if (LexerCursor.IsIdentifierStart(c.Current))
                        c.ScanIdentifier();
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Annotation));
                }
                continue;
            }

            if (LexerCursor.IsDigit(ch) || (ch == '.' && LexerCursor.IsDigit(c.Peek())))
            {
                int start = c.Pos;
                c.ScanNumber();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
                continue;
            }

            if (LexerCursor.IsIdentifierStart(ch))
            {
                int start = c.Pos;
                string text = c.ScanIdentifier();
                output.Add(new CodeToken(start, c.Pos - start, Classify(text, in c)));
                continue;
            }

            if (IsOperatorChar(ch))
            {
                int start = c.Pos;
                c.Advance();
                output.Add(new CodeToken(start, 1, TokenKind.Operator));
                continue;
            }

            if (IsPunctuationChar(ch))
            {
                int start = c.Pos;
                c.Advance();
                output.Add(new CodeToken(start, 1, TokenKind.Punctuation));
                continue;
            }

            {
                int start = c.Pos;
                c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
            }

            if (c.Pos == loopStart)
                c.Advance();
        }
    }

    /// <summary>
    /// Determine whether a <c>'</c> at the cursor opens a char literal rather than a lifetime. A char
    /// literal is either an escape (<c>'\</c>) or a single non-quote glyph followed by a closing quote.
    /// </summary>
    private static bool IsCharLiteral(in LexerCursor c)
    {
        char next = c.Peek();
        if (next == '\\')
            return true; // '\n', '\'', '\\' …
        if (next == '\0' || next == '\'')
            return false;
        // 'x' is a char; 'x (no closing quote) is a lifetime.
        return c.Peek(2) == '\'';
    }

    private static bool TryScanRawStringStart(ref LexerCursor c, ref TokenizerState state, List<CodeToken> output)
    {
        int start = c.Pos;
        int i = 0;
        if (c.Peek(i) == 'b')
            i++; // br"..."
        if (c.Peek(i) != 'r')
            return false;
        i++;
        int hashes = 0;
        while (c.Peek(i) == '#')
        {
            hashes++;
            i++;
        }
        if (c.Peek(i) != '"')
            return false;

        c.Advance(i + 1); // prefix + opening quote
        bool closed = ResumeRawString(ref c, hashes);
        output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
        if (!closed)
        {
            state.Context = CtxRawString;
            state.Data = hashes;
        }
        return true;
    }

    /// <summary>
    /// Scan a raw-string body up to and including a closing <c>"</c> followed by <paramref name="hashes"/>
    /// <c>#</c> characters. Returns true if it closed on this line, false if it runs to end of line.
    /// </summary>
    private static bool ResumeRawString(ref LexerCursor c, int hashes)
    {
        while (!c.Eof)
        {
            if (c.Current == '"' && HashRunAhead(in c, hashes))
            {
                c.Advance(1 + hashes);
                return true;
            }
            c.Advance();
        }
        return false;
    }

    private static bool HashRunAhead(in LexerCursor c, int hashes)
    {
        for (int k = 1; k <= hashes; k++)
            if (c.Peek(k) != '#')
                return false;
        return true;
    }

    /// <summary>
    /// Resume a (possibly nested) block comment, honouring <c>/* */</c> nesting. The cursor sits inside
    /// the comment; <paramref name="depth"/> carries the current nesting level. Returns true once the
    /// outermost comment closes on this line, false if it continues past end of line.
    /// </summary>
    private static bool ResumeBlockComment(ref LexerCursor c, ref int depth)
    {
        while (!c.Eof)
        {
            if (c.Current == '/' && c.Peek() == '*')
            {
                depth++;
                c.Advance(2);
                continue;
            }
            if (c.Current == '*' && c.Peek() == '/')
            {
                depth--;
                c.Advance(2);
                if (depth <= 0)
                    return true;
                continue;
            }
            c.Advance();
        }
        return false;
    }

    private static void ScanBalancedBracket(ref LexerCursor c)
    {
        if (c.Current != '[')
        {
            // Malformed attribute — consume to end so we never stall.
            c.ScanToEnd();
            return;
        }
        int depth = 0;
        while (!c.Eof)
        {
            char ch = c.Current;
            if (ch == '[')
                depth++;
            else if (ch == ']')
            {
                depth--;
                c.Advance();
                if (depth <= 0)
                    return;
                continue;
            }
            c.Advance();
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

        // A macro invocation: identifier immediately followed by '!' (e.g. println!).
        if (c.Current == '!')
            return TokenKind.Function;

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

    private static bool IsPunctuationChar(char ch) =>
        ch is '.' or ',' or ';' or '(' or ')' or '{' or '}' or '[' or ']' or '#' or '@';
}
