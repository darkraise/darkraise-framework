using System.Text;

namespace Darkraise.Games.DontStarve.Lua;

/// <summary>The text after an insertion, and the inserted lines in it (0-based, inclusive).</summary>
public sealed record DstAssetLineEdit(string NewText, int FirstLine, int LastLine);

/// <summary>Plans the lines that declare an unused asset file and where they go. Pure: no IO.</summary>
public static class DstAssetLineInsert
{
    public static IReadOnlyList<string> LinesFor(
        string relativePath,
        string? atlasTexturePath,
        IReadOnlySet<string> declaredLiterally
    )
    {
        var entries = new List<(string Type, string Path)>();
        switch (Path.GetExtension(relativePath).ToLowerInvariant())
        {
            case ".zip":
                bool dynamic = relativePath.StartsWith("anim/dynamic/", StringComparison.OrdinalIgnoreCase);
                entries.Add((dynamic ? "DYNAMIC_ANIM" : "ANIM", relativePath));
                break;
            case ".xml":
                if (atlasTexturePath is not null)
                {
                    entries.Add(("IMAGE", atlasTexturePath));
                }
                entries.Add(("ATLAS", relativePath));
                break;
            case ".tex":
                entries.Add(("IMAGE", relativePath));
                break;
            case ".fev":
                entries.Add(("SOUNDPACKAGE", relativePath));
                break;
            case ".fsb":
                entries.Add(("SOUND", relativePath));
                break;
            case ".ksh":
                entries.Add(("SHADER", relativePath));
                break;
            case ".dyn":
                entries.Add(("PKGREF", relativePath));
                break;
        }

        var lines = new List<string>();
        foreach (var (type, path) in entries)
        {
            if (!IsDeclared(declaredLiterally, path))
            {
                lines.Add($"Asset(\"{type}\", \"{LuaQuoted(path)}\")");
            }
        }
        return lines;
    }

    // An atlas XML names its texture in an attribute that may decode to a quote or a newline, and the line lands in the
    // modder's own Lua. Lua 5.1's \ddd escape takes up to three digits, so it is always written with three.
    private static string LuaQuoted(string value)
    {
        var quoted = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            switch (c)
            {
                case '\\':
                    quoted.Append(@"\\");
                    break;
                case '"':
                    quoted.Append("\\\"");
                    break;
                case '\n':
                    quoted.Append(@"\n");
                    break;
                case '\r':
                    quoted.Append(@"\r");
                    break;
                case '\t':
                    quoted.Append(@"\t");
                    break;
                case < ' ' or '\u007F':
                    quoted.Append('\\').Append(((int)c).ToString("D3", System.Globalization.CultureInfo.InvariantCulture));
                    break;
                default:
                    quoted.Append(c);
                    break;
            }
        }
        return quoted.ToString();
    }

    public static DstAssetLineEdit Apply(string text, DstAssetTable? table, bool appendModmainTable, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
        {
            throw new ArgumentException("There is no line to insert.", nameof(lines));
        }
        if (table is null && !appendModmainTable)
        {
            throw new ArgumentException("There is no table to insert into.", nameof(table));
        }

        string eol = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        if (table is null)
        {
            return Append(text, eol, lines);
        }

        var lineStarts = LineStarts(text);
        return table.EntryCount > 0
            ? InsertAfterLastEntry(text, table, eol, lineStarts, lines)
            : InsertIntoEmpty(text, table, eol, lineStarts, lines);
    }

    private static bool IsDeclared(IReadOnlySet<string> declaredLiterally, string path)
    {
        foreach (string declared in declaredLiterally)
        {
            if (string.Equals(declared, path, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static List<int> LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }
        return starts;
    }

    private static string LeadingWhitespace(string text, List<int> lineStarts, int line)
    {
        int start = lineStarts[line];
        int end = start;
        while (end < text.Length && text[end] is ' ' or '\t')
        {
            end++;
        }
        return text[start..end];
    }

    private static DstAssetLineEdit InsertAfterLastEntry(
        string text,
        DstAssetTable table,
        string eol,
        List<int> lineStarts,
        IReadOnlyList<string> lines
    )
    {
        int last = table.LastEntryEndLine;
        int endOffset = lineStarts[last] + table.LastEntryEndColumn;
        string indent = (table.EntryIndent ?? "") + (table.OpenLine == last ? "\t" : "");
        string comma = table.LastEntryHasComma ? "" : ",";

        var inserted = new StringBuilder();
        foreach (string line in lines)
        {
            inserted.Append(eol).Append(indent).Append(line).Append(',');
        }

        var result = new StringBuilder();
        int replaceStart;
        int replaceEnd;
        if (table.CloseLine > last)
        {
            int lineEnd = last + 1 < lineStarts.Count ? lineStarts[last + 1] - 1 : text.Length;
            if (lineEnd > endOffset && text[lineEnd - 1] == '\r')
            {
                lineEnd--;
            }
            replaceStart = lineEnd;
            replaceEnd = lineEnd;
        }
        else
        {
            int closeOffset = lineStarts[table.CloseLine] + table.CloseColumn;
            replaceStart = closeOffset;
            while (replaceStart > endOffset && text[replaceStart - 1] is ' ' or '\t')
            {
                replaceStart--;
            }
            replaceEnd = closeOffset;
            inserted.Append(eol).Append(LeadingWhitespace(text, lineStarts, table.OpenLine));
        }

        result.Append(text, 0, endOffset).Append(comma).Append(text, endOffset, replaceStart - endOffset);
        result.Append(inserted).Append(text, replaceEnd, text.Length - replaceEnd);
        return new DstAssetLineEdit(result.ToString(), last + 1, last + lines.Count);
    }

    private static DstAssetLineEdit InsertIntoEmpty(
        string text,
        DstAssetTable table,
        string eol,
        List<int> lineStarts,
        IReadOnlyList<string> lines
    )
    {
        string openIndent = LeadingWhitespace(text, lineStarts, table.OpenLine);
        int afterOpen = lineStarts[table.OpenLine] + table.OpenColumn + 1;
        int closeOffset = lineStarts[table.CloseLine] + table.CloseColumn;

        var result = new StringBuilder();
        result.Append(text, 0, afterOpen);
        foreach (string line in lines)
        {
            result.Append(eol).Append(openIndent).Append('\t').Append(line).Append(',');
        }
        result.Append(eol).Append(openIndent);
        result.Append(text, closeOffset, text.Length - closeOffset);
        return new DstAssetLineEdit(result.ToString(), table.OpenLine + 1, table.OpenLine + lines.Count);
    }

    private static DstAssetLineEdit Append(string text, string eol, IReadOnlyList<string> lines)
    {
        var result = new StringBuilder(text);
        if (text.Length > 0 && text[^1] != '\n')
        {
            result.Append(eol);
        }
        int first = 1;
        foreach (char c in result.ToString())
        {
            if (c == '\n')
            {
                first++;
            }
        }
        result.Append("Assets = {");
        foreach (string line in lines)
        {
            result.Append(eol).Append('\t').Append(line).Append(',');
        }
        result.Append(eol).Append('}').Append(eol);
        return new DstAssetLineEdit(result.ToString(), first, first + lines.Count - 1);
    }
}
