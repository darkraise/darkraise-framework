namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Case-insensitive SQL tokenizer covering keywords, types, constants, single-quoted strings
/// (with doubled-quote escapes), quoted/bracketed identifiers, numbers, line and block comments,
/// and operators. Block comments carry across lines via <see cref="TokenizerState"/>.
/// </summary>
public sealed class SqlTokenizer : ISyntaxTokenizer
{
    private const int CtxNone = 0;
    private const int CtxBlockComment = 1;

    public CodeLanguage Language => CodeLanguage.Sql;

    private static readonly HashSet<string> _keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT",
        "FROM",
        "WHERE",
        "INSERT",
        "INTO",
        "VALUES",
        "UPDATE",
        "SET",
        "DELETE",
        "CREATE",
        "ALTER",
        "DROP",
        "TABLE",
        "VIEW",
        "INDEX",
        "TRIGGER",
        "PROCEDURE",
        "FUNCTION",
        "DATABASE",
        "SCHEMA",
        "JOIN",
        "INNER",
        "LEFT",
        "RIGHT",
        "FULL",
        "OUTER",
        "CROSS",
        "ON",
        "USING",
        "GROUP",
        "BY",
        "ORDER",
        "HAVING",
        "LIMIT",
        "OFFSET",
        "TOP",
        "DISTINCT",
        "AS",
        "AND",
        "OR",
        "NOT",
        "IS",
        "IN",
        "LIKE",
        "BETWEEN",
        "EXISTS",
        "ALL",
        "ANY",
        "SOME",
        "UNION",
        "INTERSECT",
        "EXCEPT",
        "CASE",
        "WHEN",
        "THEN",
        "ELSE",
        "END",
        "PRIMARY",
        "FOREIGN",
        "KEY",
        "REFERENCES",
        "CONSTRAINT",
        "UNIQUE",
        "CHECK",
        "DEFAULT",
        "CASCADE",
        "ASC",
        "DESC",
        "WITH",
        "RETURNING",
        "OVER",
        "PARTITION",
        "GRANT",
        "REVOKE",
        "BEGIN",
        "COMMIT",
        "ROLLBACK",
        "TRANSACTION",
    };

    private static readonly HashSet<string> _types = new(StringComparer.OrdinalIgnoreCase)
    {
        "INT",
        "INTEGER",
        "SMALLINT",
        "BIGINT",
        "TINYINT",
        "DECIMAL",
        "NUMERIC",
        "FLOAT",
        "REAL",
        "DOUBLE",
        "BIT",
        "BOOLEAN",
        "BOOL",
        "CHAR",
        "VARCHAR",
        "NVARCHAR",
        "TEXT",
        "NTEXT",
        "DATE",
        "TIME",
        "DATETIME",
        "TIMESTAMP",
        "BLOB",
        "MONEY",
        "UUID",
        "JSON",
        "SERIAL",
    };

    private static readonly HashSet<string> _constants = new(StringComparer.OrdinalIgnoreCase)
    {
        "NULL",
        "TRUE",
        "FALSE",
        "CURRENT_TIMESTAMP",
        "CURRENT_DATE",
        "CURRENT_USER",
    };

    private static readonly string[] _completionWords = [.. _keywords, .. _types, .. _constants];

    public IReadOnlyCollection<string> CompletionWords => _completionWords;

    public void Tokenize(string line, ref TokenizerState state, List<CodeToken> output)
    {
        var c = new LexerCursor(line);

        if (state.Context == CtxBlockComment)
        {
            int commentStart = c.Pos;
            bool closed = c.ScanUntil("*/");
            if (c.Pos > commentStart)
                output.Add(new CodeToken(commentStart, c.Pos - commentStart, TokenKind.Comment));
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

            if (ch == '-' && c.Peek() == '-')
            {
                c.ScanToEnd();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Comment));
                continue;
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

            if (ch == '\'')
            {
                ScanSqlString(ref c);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.StringLiteral));
                continue;
            }

            if (ch == '"')
            {
                c.ScanString('"', '\0');
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Property));
                continue;
            }

            if (ch == '[')
            {
                c.Advance();
                c.ScanUntil("]");
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Property));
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
                output.Add(new CodeToken(start, c.Pos - start, Classify(text, in c)));
                continue;
            }

            if (IsOperatorChar(ch))
            {
                ScanOperator(ref c);
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Operator));
                continue;
            }

            if (IsPunctuation(ch))
            {
                c.Advance();
                output.Add(new CodeToken(start, c.Pos - start, TokenKind.Punctuation));
                continue;
            }

            c.Advance();
            output.Add(new CodeToken(start, c.Pos - start, TokenKind.Default));
            if (c.Pos == start)
                c.Advance();
        }
    }

    private static void ScanSqlString(ref LexerCursor c)
    {
        c.Advance(); // opening quote
        while (!c.Eof)
        {
            if (c.Current == '\'')
            {
                if (c.Peek() == '\'')
                {
                    c.Advance(2); // doubled quote escape stays inside the string
                    continue;
                }
                c.Advance(); // closing quote
                return;
            }
            c.Advance();
        }
    }

    private static void ScanOperator(ref LexerCursor c)
    {
        if (c.StartsWith("<>") || c.StartsWith("!=") || c.StartsWith("<=") || c.StartsWith(">="))
        {
            c.Advance(2);
            return;
        }
        c.Advance();
    }

    private static TokenKind Classify(string text, in LexerCursor c)
    {
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_types.Contains(text))
            return TokenKind.Type;
        if (_constants.Contains(text))
            return TokenKind.Constant;

        int i = c.Pos;
        while (i < c.Length && (c.Line[i] == ' ' || c.Line[i] == '\t'))
            i++;
        if (i < c.Length && c.Line[i] == '(')
            return TokenKind.Function;

        return TokenKind.Default;
    }

    private static bool IsOperatorChar(char c) => c is '=' or '<' or '>' or '!' or '+' or '-' or '*' or '/' or '%';

    private static bool IsPunctuation(char c) => c is '(' or ')' or ',' or ';' or '.' or '{' or '}' or '[' or ']' or ':';
}
