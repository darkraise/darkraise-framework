using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Sql;

/// <summary>Recognises a raw text that runs procedural code, which may commit by itself.</summary>
[Experimental("DRDATA001")]
internal static class ProcedureCall
{
    /// <summary>
    /// Whether the first word of <paramref name="sql"/> after white space and comments is <c>CALL</c> or, on PostgreSQL,
    /// <c>DO</c>, whose block may commit; MySQL's <c>DO</c> evaluates expressions and cannot. <paramref name="mySql"/> takes MySQL's comments: <c>#</c>, <c>--</c> only before white space, block comments that do
    /// not nest, and <c>/*! … */</c>, whose content MySQL runs. PostgreSQL's block comments nest.
    /// </summary>
    public static bool Leads(string sql, bool mySql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        ReadOnlySpan<char> rest = sql;
        while (!rest.IsEmpty)
        {
            if (char.IsWhiteSpace(rest[0]))
                rest = rest[1..];
            else if (IsLineComment(rest, mySql))
                rest = rest.IndexOfAny('\n', '\r') is >= 0 and int end ? rest[(end + 1)..] : [];
            else if (mySql && rest.StartsWith("/*!", StringComparison.Ordinal))
                rest = rest[3..].TrimStart("0123456789");
            else if (rest.StartsWith("/*", StringComparison.Ordinal))
                rest = AfterBlockComment(rest, nests: !mySql);
            else
                break;
        }
        return StartsWithWord(rest, "CALL") || (!mySql && StartsWithWord(rest, "DO"));
    }

    private static bool StartsWithWord(ReadOnlySpan<char> text, string word) =>
        text.StartsWith(word, StringComparison.OrdinalIgnoreCase)
        && (text.Length == word.Length || !(char.IsLetterOrDigit(text[word.Length]) || text[word.Length] is '_' or '$'));

    private static bool IsLineComment(ReadOnlySpan<char> text, bool mySql) =>
        mySql
            ? text[0] == '#' || (text.StartsWith("--", StringComparison.Ordinal) && (text.Length == 2 || text[2] <= ' '))
            : text.StartsWith("--", StringComparison.Ordinal);

    // Empty when the comment does not end.
    private static ReadOnlySpan<char> AfterBlockComment(ReadOnlySpan<char> text, bool nests)
    {
        int depth = 1;
        text = text[2..];
        while (depth > 0 && !text.IsEmpty)
        {
            bool ends = text.StartsWith("*/", StringComparison.Ordinal);
            bool begins = nests && text.StartsWith("/*", StringComparison.Ordinal);
            depth +=
                begins ? 1
                : ends ? -1
                : 0;
            text = text[(begins || ends ? 2 : 1)..];
        }
        return text;
    }
}
