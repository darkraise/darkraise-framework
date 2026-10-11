namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Syntax tokenizer for PHP. Handles <c>&lt;?php</c> / <c>?&gt;</c> tags, line comments
/// (<c>//</c> and <c>#</c>), block and <c>/** */</c> doc comments, single- and double-quoted
/// strings (interpolation kept whole), <c>$</c>-sigil variables, numeric literals, and classifies
/// identifiers into declaration keywords, control keywords, types, constants, and call sites.
/// Block / doc comments and heredoc / nowdoc bodies carry across lines via <see cref="TokenizerState"/>.
/// </summary>
public sealed class PhpTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;
    private const int CtxDocComment = 2;
    private const int CtxHeredoc = 3;
    private const int CtxDoubleString = 4;
    private const int CtxSingleString = 5;

    public CodeLanguage Language => CodeLanguage.Php;

    private static readonly HashSet<string> _keywords = new()
    {
        "abstract",
        "as",
        "class",
        "clone",
        "const",
        "declare",
        "default",
        "echo",
        "enum",
        "extends",
        "final",
        "fn",
        "function",
        "global",
        "implements",
        "include",
        "include_once",
        "instanceof",
        "insteadof",
        "interface",
        "namespace",
        "new",
        "print",
        "private",
        "protected",
        "public",
        "readonly",
        "require",
        "require_once",
        "static",
        "trait",
        "use",
        "var",
    };

    private static readonly HashSet<string> _controlKeywords = new()
    {
        "if",
        "else",
        "elseif",
        "endif",
        "switch",
        "endswitch",
        "case",
        "for",
        "endfor",
        "foreach",
        "endforeach",
        "while",
        "endwhile",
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
        "match",
        "and",
        "or",
        "xor",
    };

    private static readonly HashSet<string> _constants = new() { "true", "false", "null", "TRUE", "FALSE", "NULL" };

    private static readonly HashSet<string> _types = new()
    {
        "int",
        "float",
        "string",
        "bool",
        "array",
        "object",
        "callable",
        "iterable",
        "void",
        "mixed",
        "never",
        "self",
        "parent",
        "static",
        "false",
        "true",
        "null",
    };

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
        else if (state.Context == CtxDoubleString || state.Context == CtxSingleString)
        {
            int start = c.Pos;
            char quote = state.Context == CtxSingleString ? '\'' : '"';
            bool closed = ResumeString(ref c, quote);
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            if (!closed)
                return;
            state = default;
        }
        else if (state.Context == CtxHeredoc)
        {
            if (IsHeredocClose(line))
            {
                output.Add(new CodeToken(0, line.Length, TokenKind.StringLiteral));
                state = default;
                return;
            }
            else if (line.Length > 0)
            {
                output.Add(new CodeToken(0, line.Length, TokenKind.StringLiteral));
                return;
            }
            else
            {
                return;
            }
        }

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int loopStart = c.Pos;
            char ch = c.Current;

            if (ch == '<' && (c.Peek() == '?'))
            {
                int start = c.Pos;
                if (c.StartsWith("<?php"))
                    c.Advance(5);
                else if (c.StartsWith("<?="))
                    c.Advance(3);
                else
                    c.Advance(2);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Preprocessor));
                continue;
            }

            if (ch == '?' && c.Peek() == '>')
            {
                int start = c.Pos;
                c.Advance(2);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Preprocessor));
                continue;
            }

            if (ch == '/' && c.Peek() == '/')
            {
                int start = c.Pos;
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                break;
            }

            if (ch == '#' && c.Peek() == '[')
            {
                int start = c.Pos;
                c.Advance(2);
                int depth = 1;
                while (!c.Eof && depth > 0)
                {
                    if (c.Current == '[')
                        depth++;
                    else if (c.Current == ']')
                        depth--;
                    c.Advance();
                }
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Annotation));
                continue;
            }

            if (ch == '#')
            {
                int start = c.Pos;
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                break;
            }

            if (ch == '/' && c.Peek() == '*')
            {
                int start = c.Pos;
                bool doc = c.Peek(2) == '*' && c.Peek(3) != '/';
                c.Advance(doc ? 3 : 2);
                bool closed = c.ScanUntil("*/");
                output.Add(new CodeToken(start, c.Pos - start, doc ? TokenKind.DocComment : TokenKind.Comment));
                if (!closed)
                {
                    state.Context = doc ? CtxDocComment : CtxBlockComment;
                    return;
                }
                continue;
            }

            if (ch == '<' && c.Peek() == '<' && c.Peek(2) == '<')
            {
                if (TryScanHeredoc(ref c, ref state, output))
                {
                    if (state.Context == CtxHeredoc)
                        return;
                    continue;
                }
            }

            if (ch == '"')
            {
                int start = c.Pos;
                bool closed = c.ScanString('"');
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
                bool closed = c.ScanString('\'');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                if (!closed)
                {
                    state.Context = CtxSingleString;
                    return;
                }
                continue;
            }

            if (ch == '$' && LexerCursor.IsIdentifierStart(c.Peek()) && c.Peek() != '$')
            {
                int start = c.Pos;
                c.Advance();
                c.ScanIdentifier();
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
                output.Add(new CodeToken(start, 1, TokenKind.Default));
            }

            if (c.Pos == loopStart)
                c.Advance();
        }
    }

    private static bool TryScanHeredoc(ref LexerCursor c, ref TokenizerState state, List<CodeToken> output)
    {
        int start = c.Pos;
        int save = c.Pos;
        c.Advance(3); // <<<
        c.SkipWhitespace();

        char openQuote = '\0';
        if (c.Current is '"' or '\'')
        {
            openQuote = c.Current;
            c.Advance();
        }

        if (!LexerCursor.IsIdentifierStart(c.Current))
        {
            c.Pos = save; // not a heredoc after all
            return false;
        }

        c.ScanIdentifier();
        if (openQuote != '\0')
        {
            if (c.Current != openQuote)
            {
                c.Pos = save;
                return false;
            }
            c.Advance();
        }

        output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
        state.Context = CtxHeredoc;
        return true;
    }

    // Resume a quoted string carried over from a previous line. The cursor sits on the body (the
    // opening quote was consumed earlier), so this scans the remainder honouring '\' escapes and
    // returns true when the closing quote is reached on this line.
    private static bool ResumeString(ref LexerCursor c, char quote)
    {
        while (!c.Eof)
        {
            char ch = c.Current;
            if (ch == '\\')
            {
                c.Advance(2); // escape + escaped char
                continue;
            }
            c.Advance();
            if (ch == quote)
                return true;
        }
        return false;
    }

    private static bool IsHeredocClose(string line)
    {
        int i = 0;
        while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
            i++;
        if (i >= line.Length || !LexerCursor.IsIdentifierStart(line[i]) || line[i] == '$')
            return false;
        i++;
        while (i < line.Length && LexerCursor.IsIdentifierPart(line[i]) && line[i] != '$')
            i++;
        while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
            i++;
        return i >= line.Length || line[i] == ';' || line[i] == ',' || line[i] == ')';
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

    private static bool IsOperatorChar(char ch) =>
        ch is '+' or '-' or '*' or '/' or '%' or '=' or '!' or '<' or '>' or '&' or '|' or '^' or '~' or '?' or ':' or '.' or '@';

    private static bool IsPunctuationChar(char ch) => ch is ',' or ';' or '(' or ')' or '{' or '}' or '[' or ']' or '\\';
}
