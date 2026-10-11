namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for Python source. Handles <c>#</c> comments, decorators, string prefixes
/// (<c>r/b/f/u</c> combinations), triple-quoted strings carried across lines via
/// <see cref="TokenizerState"/>, numbers, keywords, control keywords, constants, built-ins, and
/// operators/punctuation.
/// </summary>
public sealed class PythonTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxTripleString = 1;

    public CodeLanguage Language => CodeLanguage.Python;

    private static readonly HashSet<string> _keywords = new()
    {
        "def",
        "class",
        "return",
        "lambda",
        "yield",
        "import",
        "from",
        "as",
        "with",
        "pass",
        "del",
        "global",
        "nonlocal",
        "assert",
        "async",
        "await",
        "raise",
        "and",
        "or",
        "not",
        "in",
        "is",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "elif",
        "else",
        "for",
        "while",
        "break",
        "continue",
        "try",
        "except",
        "finally",
        "match",
        "case",
    };

    private static readonly HashSet<string> _constants = new() { "True", "False", "None", "NotImplemented", "Ellipsis" };

    private static readonly HashSet<string> _builtins = new()
    {
        "int",
        "str",
        "float",
        "bool",
        "list",
        "dict",
        "set",
        "tuple",
        "bytes",
        "object",
        "type",
        "print",
        "len",
        "range",
        "enumerate",
        "zip",
        "map",
        "filter",
        "open",
        "super",
        "isinstance",
    };

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _builtins, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxTripleString)
        {
            char delim = (char)state.Data;
            string terminator = new string(delim, 3);
            int start = c.Pos;
            bool closed = c.ScanUntil(terminator);
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            if (!closed)
                return;
            state = default;
        }

        bool atLineStart = true;

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int pos = c.Pos;
            char current = c.Current;

            if (current == '#')
            {
                int start = c.Pos;
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                atLineStart = false;
                continue;
            }

            if (current == '@' && atLineStart && LexerCursor.IsIdentifierStart(c.Peek()))
            {
                ScanDecorator(ref c, output);
                atLineStart = false;
                continue;
            }

            if (TryScanString(ref c, ref state, output))
            {
                atLineStart = false;
                continue;
            }

            if (LexerCursor.IsIdentifierStart(current))
            {
                int start = c.Pos;
                string text = c.ScanIdentifier();
                output.Add(new CodeToken(start, c.Pos - start, ClassifyIdentifier(text, in c)));
                atLineStart = false;
                continue;
            }

            if (LexerCursor.IsDigit(current) || (current == '.' && LexerCursor.IsDigit(c.Peek())))
            {
                int start = c.Pos;
                c.ScanNumber();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Number));
                atLineStart = false;
                continue;
            }

            EmitFallback(ref c, output);
            atLineStart = false;

            if (c.Pos == pos)
                c.Advance();
        }
    }

    private static void ScanDecorator(ref LexerCursor c, List<CodeToken> output)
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

    private static bool TryScanString(ref LexerCursor c, ref TokenizerState state, List<CodeToken> output)
    {
        int start = c.Pos;
        int prefixLength = 0;

        while (prefixLength < 2 && c.Peek(prefixLength) is var p && IsStringPrefixChar(p))
            prefixLength++;

        char quoteCandidate = c.Peek(prefixLength);
        if (quoteCandidate is not ('\'' or '"'))
            return false;

        c.Advance(prefixLength);

        char quote = c.Current;
        if (c.Peek(1) == quote && c.Peek(2) == quote)
        {
            string terminator = new string(quote, 3);
            c.Advance(3);
            if (c.ScanUntil(terminator))
            {
                state = default;
            }
            else
            {
                state.Context = CtxTripleString;
                state.Data = quote;
            }
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            return true;
        }

        c.ScanString(quote);
        output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
        return true;
    }

    private static bool IsStringPrefixChar(char c) => c is 'r' or 'R' or 'b' or 'B' or 'f' or 'F' or 'u' or 'U';

    private static TokenKind ClassifyIdentifier(string text, in LexerCursor c)
    {
        if (text is "self" or "cls")
            return TokenKind.Variable;
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_controlKeywords.Contains(text))
            return TokenKind.ControlKeyword;
        if (_constants.Contains(text))
            return TokenKind.Constant;

        bool isCall = NextNonSpaceIsCall(in c);
        if (_builtins.Contains(text))
            return isCall ? TokenKind.Function : TokenKind.Type;
        if (char.IsUpper(text[0]))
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
        c is '+' or '-' or '*' or '/' or '%' or '=' or '<' or '>' or '!' or '&' or '|' or '^' or '~' or '@';
}
