// Ported from cmark-gfm 0.29.0.gfm.13 (table.c, ext_scanners.re), BSD-2-Clause License, Copyright (c) 2017 GitHub, Inc.

namespace Darkraise.Documents.Markdown.Parsing;

/// <summary>A row of a table: the text of its cells, in which a pipe has lost its backslash.</summary>
internal sealed class TableRow
{
    /// <summary>
    /// How many cells that the rows of a document lack are added, unless the document has more characters. Further rows are
    /// text.
    /// </summary>
    internal const int EmptyCells = 1 << 16;

    private const string Spaces = " \t\v\f";

    internal List<string> Cells { get; } = [];

    /// <summary>Reads a line; null when it has no cells.</summary>
    internal static TableRow? Read(ReadOnlySpan<char> line)
    {
        var row = new TableRow();
        for (int at = PipeAt(line, 0); at < line.Length; )
        {
            int end = at;
            // A backslash keeps a pipe in its cell, also after another backslash.
            while (end < line.Length && (line[end] != '|' || (end > at && line[end - 1] == '\\')))
                end++;
            int pipe = PipeAt(line, end);
            if (row.Cells.Count == ushort.MaxValue)
                return null;
            row.Cells.Add(line[at..end].ToString().Replace("\\|", "|", StringComparison.Ordinal).Trim([.. Spaces]));
            at = end + pipe;
        }

        return row.Cells.Count == 0 ? null : row;
    }

    /// <summary>Whether a line is the one between the headings of a table and its rows.</summary>
    internal static bool IsDelimiter(ReadOnlySpan<char> line)
    {
        if (line.StartsWith("|"))
            line = line[1..];
        while (true)
        {
            line = line.TrimStart(Spaces);
            if (line.StartsWith(":"))
                line = line[1..];
            int marks = line.IndexOfAnyExcept('-');
            marks = marks < 0 ? line.Length : marks;
            if (marks == 0)
                return false;
            line = line[marks..];
            if (line.StartsWith(":"))
                line = line[1..];
            line = line.TrimStart(Spaces);
            if (line.IsEmpty)
                return true;
            if (line[0] != '|')
                return false;
            line = line[1..];
            if (line.TrimStart(Spaces).IsEmpty)
                return true;
        }
    }

    /// <summary>What a cell of the line between headings and rows tells about its column.</summary>
    internal static MarkdownAlignment AlignmentOf(string cell) =>
        (cell.StartsWith(':'), cell.EndsWith(':')) switch
        {
            (true, true) => MarkdownAlignment.Center,
            (true, _) => MarkdownAlignment.Left,
            (_, true) => MarkdownAlignment.Right,
            _ => MarkdownAlignment.None,
        };

    // A pipe with the spaces after it.
    private static int PipeAt(ReadOnlySpan<char> line, int at) =>
        at < line.Length && line[at] == '|' ? line.Length - at - line[(at + 1)..].TrimStart(Spaces).Length : 0;
}
