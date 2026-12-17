using System.Globalization;
using System.Text;

namespace Darkraise.Assets;

// The YAML Unity writes in .meta, .mat and other serialized files, read line by line: enough for the keys the readers
// look up, not a general YAML parser.
internal static class UnityYaml
{
    public static Dictionary<string, double>? Map(string text)
    {
        ReadOnlySpan<char> body = text.AsSpan().Trim();
        if (body.Length < 2 || body[0] != '{' || body[^1] != '}')
            return null;

        var map = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (Range part in body[1..^1].Split(','))
        {
            ReadOnlySpan<char> pair = body[1..^1][part];
            int colon = pair.IndexOf(':');
            if (colon < 0 || Number(pair[(colon + 1)..].ToString()) is not { } value)
                return null;
            map[pair[..colon].Trim().ToString()] = value;
        }

        return map;
    }

    public static int? Integer(string text) =>
        int.TryParse(text.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)
            ? value
            : null;

    public static double? Number(string text) =>
        double.TryParse(text.AsSpan().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
        && double.IsFinite(value)
            ? value
            : null;

    // A plain, single-quoted ('' for a quote) or double-quoted (backslash escapes) YAML scalar on one line.
    public static string Scalar(string text)
    {
        string value = text.Trim();
        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
            return value[1..^1].Replace("''", "'", StringComparison.Ordinal);
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"')
            return value;

        var builder = new StringBuilder(value.Length);
        for (int i = 1; i < value.Length - 1; i++)
        {
            char c = value[i];
            if (c != '\\' || i + 1 >= value.Length - 1)
            {
                builder.Append(c);
                continue;
            }

            char escape = value[++i];
            switch (escape)
            {
                case 'n':
                    builder.Append('\n');
                    break;
                case 't':
                    builder.Append('\t');
                    break;
                case '0':
                    builder.Append('\0');
                    break;
                case 'x' or 'u' or 'U':
                    int digits =
                        escape == 'x' ? 2
                        : escape == 'u' ? 4
                        : 8;
                    if (
                        i + digits <= value.Length - 2
                        && int.TryParse(
                            value.AsSpan(i + 1, digits),
                            NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture,
                            out int code
                        )
                        && (digits <= 4 || Rune.IsValid(code))
                    )
                    {
                        // \x and \u are UTF-16 code units (a pair of \u escapes is one character); \U is a scalar value.
                        if (digits <= 4)
                            builder.Append((char)code);
                        else
                            builder.Append(char.ConvertFromUtf32(code));
                        i += digits;
                    }
                    else
                    {
                        builder.Append('\\').Append(escape);
                    }

                    break;
                default:
                    builder.Append(escape);
                    break;
            }
        }

        return builder.ToString();
    }

    // A "key: value" line; a list item's "- " counts as indentation, so its first key sits at the item's inner indent.
    public readonly record struct Line(int Indent, bool IsItem, string Key, string Value);

    public static List<Line> Lines(string text)
    {
        var lines = new List<Line>();
        foreach (Range range in text.AsSpan().Split('\n'))
        {
            ReadOnlySpan<char> raw = text.AsSpan()[range].TrimEnd('\r');
            int indent = 0;
            while (indent < raw.Length && raw[indent] == ' ')
                indent++;
            if (indent == raw.Length)
                continue;

            ReadOnlySpan<char> rest = raw[indent..];
            bool item = false;
            if (rest.StartsWith("- ") || rest.SequenceEqual("-".AsSpan()))
            {
                item = true;
                rest = rest.Length > 2 ? rest[2..] : [];
            }

            int colon = rest.IndexOf(": ");
            string key;
            string value;
            if (colon >= 0 && !rest.StartsWith("{") && !rest.StartsWith("- "))
            {
                key = rest[..colon].ToString();
                value = rest[(colon + 2)..].ToString();
            }
            else if (rest.EndsWith(":") && !rest.StartsWith("{"))
            {
                key = rest[..^1].ToString();
                value = "";
            }
            else
            {
                key = "";
                value = rest.ToString();
            }

            lines.Add(new Line(indent, item, key, value));
            if (item && key.Length > 0)
            {
                // The item's first key belongs to the item's body: record the marker, then the key two columns in.
                lines[^1] = new Line(indent, true, "", "");
                lines.Add(new Line(indent + 2, false, key, value));
            }
        }

        return lines;
    }

    /// <summary>The text pairs of a one-line flow mapping such as <c>{fileID: 2800000, guid: 0a1b, type: 3}</c>; null when it is not one.</summary>
    public static Dictionary<string, string>? Pairs(string text)
    {
        ReadOnlySpan<char> body = text.AsSpan().Trim();
        if (body.Length < 2 || body[0] != '{' || body[^1] != '}')
            return null;

        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        ReadOnlySpan<char> inner = body[1..^1];
        foreach (Range part in inner.Split(','))
        {
            ReadOnlySpan<char> pair = inner[part];
            int colon = pair.IndexOf(':');
            if (colon < 0)
                return null;
            pairs[pair[..colon].Trim().ToString()] = pair[(colon + 1)..].Trim().ToString();
        }

        return pairs;
    }

    /// <summary>The body of a top-level block: the lines after <paramref name="start"/> indented deeper than it, or list items at its indent.</summary>
    public static int BlockEnd(List<Line> lines, int start)
    {
        int indent = lines[start].Indent;
        int end = start + 1;
        while (end < lines.Count && (lines[end].Indent > indent || (lines[end].Indent == indent && lines[end].IsItem)))
            end++;
        return end;
    }
}
