namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for PowerShell scripts. Recognises hash line comments, block comments
/// (<c>&lt;# … #&gt;</c>) carried across lines, dollar variables, the automatic constants
/// (<c>$true</c>, <c>$false</c>, <c>$null</c>), expandable / literal strings, here-strings
/// (<c>@" … "@</c> and <c>@' … '@</c>) carried across lines, numbers, keywords, control-flow
/// keywords, .NET type accelerators in <c>[brackets]</c>, Verb-Noun cmdlets, and the word
/// operators that begin with a hyphen (<c>-eq</c>, <c>-match</c>, <c>-and</c>, …).
/// </summary>
public sealed class PowerShellTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxHereStringDouble = 2;
    private const int CtxHereStringSingle = 3;

    private static readonly HashSet<string> _keywords = new()
    {
        "function",
        "filter",
        "param",
        "begin",
        "process",
        "end",
        "dynamicparam",
        "class",
        "enum",
        "using",
        "namespace",
        "module",
        "static",
        "hidden",
        "data",
        "configuration",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "elseif",
        "else",
        "switch",
        "foreach",
        "for",
        "while",
        "do",
        "until",
        "try",
        "catch",
        "finally",
        "throw",
        "return",
        "break",
        "continue",
        "trap",
        "exit",
    };

    private static readonly HashSet<string> _constants = new() { "true", "false", "null" };

    private static readonly HashSet<string> _types = new()
    {
        "int",
        "long",
        "string",
        "char",
        "byte",
        "bool",
        "double",
        "decimal",
        "float",
        "single",
        "array",
        "hashtable",
        "object",
        "void",
        "datetime",
        "switch",
        "regex",
        "xml",
        "scriptblock",
        "pscustomobject",
        "psobject",
    };

    public CodeLanguage Language => CodeLanguage.PowerShell;

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _types, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxBlockComment)
        {
            int start = c.Pos;
            bool closed = c.ScanUntil("#>");
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
            if (!closed)
                return;
            state = default;
        }
        else if (state.Context == CtxHereStringDouble || state.Context == CtxHereStringSingle)
        {
            char quote = state.Context == CtxHereStringSingle ? '\'' : '"';
            if (ResumeHereString(ref c, quote, output))
                state = default;
            else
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

            if (ch == '<' && c.Peek() == '#')
            {
                int start = c.Pos;
                c.Advance(2);
                bool closed = c.ScanUntil("#>");
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                if (!closed)
                {
                    state.Context = CtxBlockComment;
                    return;
                }
                continue;
            }

            // Here-strings: @" / @' on their own to end of line, body resumes on later lines.
            if (ch == '@' && (c.Peek() == '"' || c.Peek() == '\'') && RestIsWhitespace(line, c.Pos + 2))
            {
                int start = c.Pos;
                bool single = c.Peek() == '\'';
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                state.Context = single ? CtxHereStringSingle : CtxHereStringDouble;
                return;
            }

            if (ch == '$')
            {
                ScanVariable(ref c, output);
                continue;
            }

            if (ch == '"' || ch == '\'')
            {
                int start = c.Pos;
                char escape = ch == '"' ? '`' : '\0';
                c.ScanString(ch, escape);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                continue;
            }

            // Type accelerator in brackets, e.g. [int], [System.IO.Path].
            if (ch == '[' && IsTypeStart(c.Peek()))
            {
                int start = c.Pos;
                c.Advance();
                int nameStart = c.Pos;
                while (!c.Eof && c.Current != ']')
                    c.Advance();
                int typeLength = c.Pos - nameStart;
                if (!c.Eof && c.Current == ']')
                {
                    c.Advance();
                    output.Add(new CodeToken(start, 1, TokenKind.Punctuation));
                    if (typeLength > 0)
                        output.Add(new CodeToken(nameStart, typeLength, TokenKind.Type));
                    output.Add(new CodeToken(c.Pos - 1, 1, TokenKind.Punctuation));
                    continue;
                }
                // Not a closed type literal — treat the bracket as punctuation and rewind.
                c.Pos = start;
                c.Advance();
                output.Add(new CodeToken(start, 1, TokenKind.Punctuation));
                continue;
            }

            // Word operators and parameter names both begin with '-'.
            if (ch == '-' && LexerCursor.IsIdentifierStart(c.Peek()))
            {
                int start = c.Pos;
                c.Advance();
                string word = c.ScanIdentifier();
                output.Add(
                    new CodeToken(start, c.Pos - start, _wordOperators.Contains(word) ? TokenKind.Operator : TokenKind.Default)
                );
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

                // Verb-Noun cmdlet, e.g. Get-ChildItem — capitalized verb, hyphen, capitalized noun.
                if (
                    c.Current == '-'
                    && char.IsUpper(text[0])
                    && char.IsUpper(c.Peek())
                    && !_keywords.Contains(text)
                    && !_controlKeywords.Contains(text)
                )
                {
                    c.Advance(); // '-'
                    c.ScanIdentifier();
                    output.Add(new CodeToken(start, c.Pos - start, TokenKind.Function));
                    continue;
                }

                output.Add(new CodeToken(start, c.Pos - start, ClassifyIdentifier(text, in c)));
                continue;
            }

            EmitFallback(ref c, output);

            if (c.Pos == loopStart)
                c.Advance();
        }
    }

    private static void ScanVariable(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        c.Advance(); // '$'

        // ${arbitrary name}
        if (c.Current == '{')
        {
            c.Advance();
            while (!c.Eof && c.Current != '}')
                c.Advance();
            if (!c.Eof)
                c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Variable));
            return;
        }

        // Scope qualifier (e.g. $script:, $env:, $global:) then the name.
        while (!c.Eof && (LexerCursor.IsIdentifierPart(c.Current) || c.Current == ':'))
        {
            if (c.Current == '$')
                break;
            c.Advance();
        }

        if (c.Pos == start + 1)
        {
            // A bare '$' (or $? / $$ / $^ special variables).
            if (c.Current is '?' or '$' or '^' or '_')
                c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Variable));
            return;
        }

        string name = c.Line.Substring(start + 1, c.Pos - start - 1);
        TokenKind kind = _constants.Contains(name) ? TokenKind.Constant : TokenKind.Variable;
        output.Add(new CodeToken(start, c.Pos - start, kind));
    }

    private static bool ResumeHereString(ref LexerCursor c, char quote, List<CodeToken> output)
    {
        int start = c.Pos;
        // The terminator is the quote then '@' at the very start of a line.
        if (c.Pos == 0 && c.Current == quote && c.Peek() == '@')
        {
            c.Advance(2);
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            return true;
        }
        c.ScanToEnd();
        if (c.Pos > start)
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
        return false;
    }

    private static TokenKind ClassifyIdentifier(string text, in LexerCursor c)
    {
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_controlKeywords.Contains(text))
            return TokenKind.ControlKeyword;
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

    private static bool IsTypeStart(char ch) => char.IsLetter(ch) || ch == '_';

    private static bool RestIsWhitespace(string line, int from)
    {
        for (int i = from; i < line.Length; i++)
            if (line[i] != ' ' && line[i] != '\t')
                return false;
        return true;
    }

    private static void EmitFallback(ref LexerCursor c, List<CodeToken> output)
    {
        int start = c.Pos;
        char ch = c.Current;
        TokenKind kind =
            ch is '(' or ')' or '[' or ']' or '{' or '}' or ',' or ';' or '.' ? TokenKind.Punctuation
            : IsOperatorChar(ch) ? TokenKind.Operator
            : TokenKind.Default;
        c.Advance();
        output.Add(new CodeToken(start, c.Pos - start, kind));
    }

    private static bool IsOperatorChar(char ch) =>
        ch is '+' or '-' or '*' or '/' or '%' or '=' or '<' or '>' or '!' or '&' or '|' or '@' or '?' or ':' or '`';

    private static readonly HashSet<string> _wordOperators = new()
    {
        "eq",
        "ne",
        "gt",
        "ge",
        "lt",
        "le",
        "like",
        "notlike",
        "match",
        "notmatch",
        "contains",
        "notcontains",
        "in",
        "notin",
        "replace",
        "split",
        "join",
        "is",
        "isnot",
        "as",
        "and",
        "or",
        "xor",
        "not",
        "band",
        "bor",
        "bxor",
        "bnot",
        "shl",
        "shr",
        "f",
    };
}
