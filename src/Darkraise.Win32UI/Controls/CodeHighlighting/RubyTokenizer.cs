namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for Ruby source. Handles <c>#</c> line comments, <c>=begin</c>/<c>=end</c>
/// block comments carried across lines via <see cref="TokenizerState"/>, single- and
/// double-quoted strings (interpolation kept whole) that may also carry across lines, symbols
/// (<c>:name</c>), instance/class/global variables (<c>@x</c>, <c>@@x</c>, <c>$x</c>), numbers,
/// keywords, control keywords, capitalized constants/classes as types, and operators/punctuation.
/// </summary>
public sealed class RubyTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxSingleString = 2;
    private const int CtxDoubleString = 3;

    public CodeLanguage Language => CodeLanguage.Ruby;

    private static readonly HashSet<string> _keywords = new()
    {
        "def",
        "class",
        "module",
        "end",
        "self",
        "super",
        "require",
        "require_relative",
        "load",
        "include",
        "extend",
        "prepend",
        "attr_accessor",
        "attr_reader",
        "attr_writer",
        "private",
        "protected",
        "public",
        "lambda",
        "proc",
        "alias",
        "undef",
        "defined?",
        "and",
        "or",
        "not",
        "then",
        "do",
        "begin",
        "rescue",
        "ensure",
        "raise",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "elsif",
        "else",
        "unless",
        "while",
        "until",
        "for",
        "in",
        "case",
        "when",
        "break",
        "next",
        "redo",
        "retry",
        "return",
        "yield",
        "loop",
    };

    private static readonly HashSet<string> _constants = new() { "nil", "true", "false", "__FILE__", "__LINE__" };

    private static readonly HashSet<string> _types = new()
    {
        "Object",
        "BasicObject",
        "Module",
        "Class",
        "Integer",
        "Float",
        "Numeric",
        "String",
        "Symbol",
        "Array",
        "Hash",
        "Range",
        "Regexp",
        "Proc",
        "Struct",
        "Comparable",
        "Enumerable",
        "Kernel",
        "Exception",
        "StandardError",
        "RuntimeError",
        "IO",
        "File",
    };

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _types, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        // Resume a multi-line construct carried over from a previous line before normal scanning.
        if (state.Context == CtxBlockComment)
        {
            // A '=begin' block stays open until a line that begins with '=end'.
            if (StartsLineWith(line, "=end"))
            {
                output.Add(new CodeToken(0, line.Length, TokenKind.Comment));
                state = default;
                return;
            }
            if (line.Length > 0)
                output.Add(new CodeToken(0, line.Length, TokenKind.Comment));
            return; // still inside the block — keep the carry
        }

        if (state.Context == CtxSingleString || state.Context == CtxDoubleString)
        {
            int s = c.Pos;
            char quote = state.Context == CtxSingleString ? '\'' : '"';
            char escape = state.Context == CtxSingleString ? '\0' : '\\';
            bool closed = ResumeQuoted(ref c, quote, escape);
            if (c.Pos > s)
                output.Add(new CodeToken(s, c.Pos - s, TokenKind.StringLiteral));
            if (!closed)
                return; // still unterminated — keep the carry
            state = default;
        }
        else if (StartsLineWith(line, "=begin"))
        {
            // A '=begin' line opens a block comment that runs until '=end'.
            output.Add(new CodeToken(0, line.Length, TokenKind.Comment));
            state.Context = CtxBlockComment;
            return;
        }

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int loopStart = c.Pos;
            char ch = c.Current;

            if (ch == '#')
            {
                int start = c.Pos;
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                continue;
            }

            if (ch == '"')
            {
                int start = c.Pos;
                c.Advance();
                bool closed = ResumeQuoted(ref c, '"', '\\');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                if (!closed)
                {
                    state.Context = CtxDoubleString;
                    return;
                }
                continue;
            }

            if (ch == '\'')
            {
                int start = c.Pos;
                c.Advance();
                bool closed = ResumeQuoted(ref c, '\'', '\\');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                if (!closed)
                {
                    state.Context = CtxSingleString;
                    return;
                }
                continue;
            }

            // Global ($x) / instance (@x, @@x) variables.
            if (ch == '$' || ch == '@')
            {
                int start = c.Pos;
                c.Advance();
                if (ch == '@' && c.Current == '@')
                    c.Advance();
                if (LexerCursor.IsIdentifierStart(c.Current))
                    c.ScanIdentifier();
                else if (ch == '$' && !c.Eof)
                    c.Advance(); // special global like $!, $0
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Variable));
                continue;
            }

            // Symbol literal (:name) — but not the '::' scope operator or a ternary ':' clause.
            if (ch == ':' && c.Peek() != ':' && LexerCursor.IsIdentifierStart(c.Peek()))
            {
                int start = c.Pos;
                c.Advance();
                c.ScanIdentifier();
                while (c.Current is '?' or '!' or '=')
                    c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Variable));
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
                string ident = c.ScanIdentifier();
                // Method names may end in ? or ! (predicates / bang methods); 'defined?' is a keyword.
                if (c.Current is '?' or '!')
                {
                    c.Advance();
                    ident = line.Substring(start, c.Pos - start);
                }
                output.Add(new CodeToken(start, c.Pos - start, Classify(ident, in c)));
                continue;
            }

            EmitFallback(ref c, output);

            if (c.Pos == loopStart)
                c.Advance();
        }

        state = default;
    }

    private static TokenKind Classify(string text, in LexerCursor c)
    {
        if (_constants.Contains(text))
            return TokenKind.Constant;
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_controlKeywords.Contains(text))
            return TokenKind.ControlKeyword;
        if (_types.Contains(text))
            return TokenKind.Type;

        bool isCall = NextNonSpaceIsCall(in c);
        // Capitalized identifiers are Ruby constants / classes.
        if (text.Length > 0 && char.IsUpper(text[0]))
            return TokenKind.Type;
        if (isCall)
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

    private static bool IsOperatorChar(char c) =>
        c is '+' or '-' or '*' or '/' or '%' or '=' or '<' or '>' or '!' or '&' or '|' or '^' or '~' or '?';

    /// <summary>
    /// Scan a quoted-string body — the cursor sits just past the opening quote (or at the start of a
    /// continuation line) — up to and including the closing <paramref name="quote"/>. Returns true if
    /// it closed on this line, false if it ran to end of line (the caller carries the string forward).
    /// </summary>
    private static bool ResumeQuoted(ref LexerCursor c, char quote, char escape)
    {
        while (!c.Eof)
        {
            char ch = c.Current;
            if (escape != '\0' && ch == escape)
            {
                c.Advance(2);
                continue;
            }
            c.Advance();
            if (ch == quote)
                return true;
        }
        return false;
    }

    /// <summary>True when <paramref name="line"/> begins with <paramref name="prefix"/> at column 0.</summary>
    private static bool StartsLineWith(string line, string prefix) =>
        line.Length >= prefix.Length && string.CompareOrdinal(line, 0, prefix, 0, prefix.Length) == 0;
}
