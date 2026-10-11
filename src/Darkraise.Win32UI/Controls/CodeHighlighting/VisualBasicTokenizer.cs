namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Case-insensitive tokenizer for VB.NET. Handles single-quote line comments, <c>REM</c> comments,
/// XML doc comments (<c>'''</c>), double-quoted strings (with doubled-quote escapes, no backslash),
/// decimal / hexadecimal (<c>&amp;H</c>) / octal (<c>&amp;O</c>) numbers with type suffixes,
/// preprocessor directives (<c>#Region</c>, <c>#If</c>, …), and classifies identifiers into
/// keywords, control keywords, types, constants, and call sites. An unterminated string carries
/// across lines via <see cref="TokenizerState"/>.
/// </summary>
public sealed class VisualBasicTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxString = 1;

    public CodeLanguage Language => CodeLanguage.VisualBasic;

    private static readonly HashSet<string> _keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "Dim",
        "As",
        "Sub",
        "Function",
        "End",
        "Class",
        "Module",
        "Structure",
        "Enum",
        "Interface",
        "Namespace",
        "Imports",
        "Public",
        "Private",
        "Protected",
        "Friend",
        "Shared",
        "ReadOnly",
        "WriteOnly",
        "Const",
        "Property",
        "Get",
        "Set",
        "New",
        "Of",
        "Implements",
        "Inherits",
        "Overrides",
        "Overridable",
        "Overloads",
        "MustInherit",
        "MustOverride",
        "NotInheritable",
        "Partial",
        "Static",
        "WithEvents",
        "ByVal",
        "ByRef",
        "Optional",
        "ParamArray",
        "Me",
        "MyBase",
        "MyClass",
        "AddHandler",
        "RemoveHandler",
        "RaiseEvent",
        "Event",
        "Delegate",
        "Operator",
        "Default",
        "Handles",
        "Declare",
        "Lib",
        "Alias",
        "Custom",
        "Widening",
        "Narrowing",
        "Shadows",
        "AndAlso",
        "OrElse",
        "And",
        "Or",
        "Not",
        "Xor",
        "Mod",
        "Is",
        "IsNot",
        "Like",
        "TypeOf",
        "GetType",
        "NameOf",
        "DirectCast",
        "TryCast",
        "CType",
        "AddressOf",
        "To",
        "Step",
        "In",
        "Each",
        "With",
        "Using",
        "SyncLock",
        "Call",
        "Stop",
        "Erase",
        "Option",
        "Explicit",
        "Strict",
        "Infer",
        "Compare",
        "Binary",
        "Text",
    };

    private static readonly HashSet<string> _controlKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "If",
        "Then",
        "Else",
        "ElseIf",
        "For",
        "Next",
        "While",
        "Wend",
        "Do",
        "Loop",
        "Until",
        "Select",
        "Case",
        "Return",
        "Throw",
        "Try",
        "Catch",
        "Finally",
        "When",
        "Exit",
        "Continue",
        "GoTo",
        "Yield",
        "Await",
        "Async",
    };

    private static readonly HashSet<string> _types = new(StringComparer.OrdinalIgnoreCase)
    {
        "Integer",
        "Long",
        "Short",
        "SByte",
        "UInteger",
        "ULong",
        "UShort",
        "Byte",
        "Single",
        "Double",
        "Decimal",
        "Boolean",
        "String",
        "Char",
        "Object",
        "Date",
    };

    private static readonly HashSet<string> _constants = new(StringComparer.OrdinalIgnoreCase) { "Nothing", "True", "False" };

    private static readonly string[] _completionWords = [.. _keywords, .. _controlKeywords, .. _types, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxString)
        {
            int start = c.Pos;
            bool closed = ScanStringBody(ref c);
            if (c.Pos > start)
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
            if (!closed)
                return;
            state = default;
        }

        // A line whose first word is REM (any case) is a comment to end of line.
        int lead = c.Pos;
        c.SkipWhitespace();
        if (StartsWithRem(in c))
        {
            int start = c.Pos;
            c.ScanToEnd();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
            return;
        }

        // A '#' as the first non-whitespace character begins a preprocessor directive.
        if (!c.Eof && c.Current == '#')
        {
            int start = c.Pos;
            c.ScanToEnd();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Preprocessor));
            return;
        }
        c.Pos = lead;

        while (!c.Eof)
        {
            c.SkipWhitespace();
            if (c.Eof)
                break;

            int pos = c.Pos;
            char ch = c.Current;

            if (ch == '\'')
            {
                bool doc = c.Peek() == '\'' && c.Peek(2) == '\'';
                c.ScanToEnd();
                output.Add(new CodeToken(pos, c.Pos - pos, doc ? TokenKind.DocComment : TokenKind.Comment));
                break;
            }

            if (ch == '"')
            {
                bool closed = ScanStringBody(ref c);
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.StringLiteral));
                if (!closed)
                {
                    state.Context = CtxString;
                    return;
                }
                continue;
            }

            if (ch == '&' && (c.Peek() is 'H' or 'h' or 'O' or 'o') && IsRadixDigit(c.Peek(2), c.Peek()))
            {
                ScanRadixNumber(ref c);
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.Number));
                continue;
            }

            if (LexerCursor.IsDigit(ch) || (ch == '.' && LexerCursor.IsDigit(c.Peek())))
            {
                c.ScanNumber();
                output.Add(new CodeToken(pos, c.Pos - pos, TokenKind.Number));
                continue;
            }

            if (IsIdentifierStart(ch))
            {
                string text = ScanVbIdentifier(ref c);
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
            output.Add(new CodeToken(pos, 1, TokenKind.Default));

            if (c.Pos == pos)
                c.Advance();
        }
    }

    private static bool ScanStringBody(ref LexerCursor c)
    {
        if (c.Current == '"')
            c.Advance(); // opening quote
        while (!c.Eof)
        {
            if (c.Current == '"')
            {
                if (c.Peek() == '"')
                {
                    c.Advance(2); // doubled quote escape stays inside the string
                    continue;
                }
                c.Advance(); // closing quote
                return true;
            }
            c.Advance();
        }
        return false;
    }

    private static void ScanRadixNumber(ref LexerCursor c)
    {
        char radix = c.Peek();
        c.Advance(2); // '&' and 'H'/'O'
        if (radix is 'H' or 'h')
            while (!c.Eof && (Uri.IsHexDigit(c.Current) || c.Current == '_'))
                c.Advance();
        else
            while (!c.Eof && (c.Current is >= '0' and <= '7' or '_'))
                c.Advance();
        while (!c.Eof && IsTypeSuffixChar(c.Current))
            c.Advance();
    }

    private static bool IsRadixDigit(char first, char radix) =>
        (radix is 'H' or 'h') ? Uri.IsHexDigit(first) : first is >= '0' and <= '7';

    // VB identifiers permit a trailing type-character sigil ($ % & ! # @) and bracketed escapes [Me].
    private static string ScanVbIdentifier(ref LexerCursor c)
    {
        int start = c.Pos;
        c.Advance();
        while (!c.Eof && IsIdentifierPart(c.Current))
            c.Advance();
        return c.Line.Substring(start, c.Pos - start);
    }

    private static bool StartsWithRem(in LexerCursor c)
    {
        if (!c.StartsWith("REM", ignoreCase: true))
            return false;
        char after = c.Peek(3);
        return after is '\0' or ' ' or '\t';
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

        int i = c.Pos;
        while (i < c.Length && (c.Line[i] == ' ' || c.Line[i] == '\t'))
            i++;
        if (i < c.Length && c.Line[i] == '(')
            return TokenKind.Function;

        return TokenKind.Default;
    }

    private static bool IsIdentifierStart(char ch) => char.IsLetter(ch) || ch == '_';

    private static bool IsIdentifierPart(char ch) => char.IsLetterOrDigit(ch) || ch == '_';

    private static bool IsTypeSuffixChar(char ch) =>
        ch is 'L' or 'l' or 'S' or 's' or 'I' or 'i' or 'U' or 'u' or 'F' or 'f' or 'R' or 'r' or 'D' or 'd';

    private static bool IsOperatorChar(char ch) => ch is '+' or '-' or '*' or '/' or '\\' or '^' or '=' or '<' or '>' or '&';

    private static bool IsPunctuationChar(char ch) =>
        ch is '.' or ',' or ';' or '(' or ')' or '{' or '}' or '[' or ']' or ':' or '?';
}
