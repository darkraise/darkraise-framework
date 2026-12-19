using System.Globalization;

namespace Darkraise.Tests.Unicode;

// Reads the Unicode Character Database files committed under tools/unicode/ucd, independently of the generator that
// wrote the tables from them.
internal static class UcdFiles
{
    internal const int CodePoints = 0x110000;

    private static readonly Lazy<string> Root = new(() =>
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return Path.Combine(
            dir ?? throw new InvalidOperationException("The repository root was not found."),
            "tools",
            "unicode",
            "ucd"
        );
    });

    internal static string PathOf(string name) => Path.Combine(Root.Value, name);

    // Each data line's fields, comments and blank lines left out.
    internal static IEnumerable<string[]> Lines(string name)
    {
        foreach (string line in File.ReadLines(PathOf(name)))
        {
            string body = line.Split('#', 2)[0].Trim();
            if (body.Length > 0)
                yield return [.. body.Split(';').Select(field => field.Trim())];
        }
    }

    internal static (int Start, int End) Range(string text)
    {
        string[] parts = text.Split("..");
        int start = int.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (start, parts.Length > 1 ? int.Parse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture) : start);
    }

    internal static int Hex(string text) => int.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    // Every alias of each value of a property, mapped to the value's short name.
    internal static Dictionary<string, string> Aliases(string property)
    {
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string[] fields in Lines("PropertyValueAliases.txt").Where(fields => fields[0] == property))
        {
            foreach (string alias in fields.Skip(1))
                aliases[alias] = fields[1];
        }
        return aliases;
    }

    // An enumerated property per code point: its '# @missing' lines in order, then its data lines over them. With a
    // selector, only the lines whose second field names it count, and the value is the third field.
    internal static string[] Enumerated(string name, Dictionary<string, string>? aliases, string? selector = null)
    {
        var values = new string[CodePoints];
        foreach (
            string line in File.ReadLines(PathOf(name)).Where(line => line.StartsWith("# @missing:", StringComparison.Ordinal))
        )
        {
            string[] fields = [.. line["# @missing:".Length..].Split(';').Select(field => field.Trim())];
            if (selector is not null && fields[1] != selector)
                continue;
            Fill(values, fields[0], fields[selector is null ? 1 : 2], aliases);
        }
        foreach (string[] fields in Lines(name))
        {
            if (selector is null)
                Fill(values, fields[0], fields[1], aliases);
            else if (fields.Length > 2 && fields[1] == selector)
                Fill(values, fields[0], fields[2], aliases);
        }
        return values;
    }

    internal static bool[] Binary(string name, string property)
    {
        var flags = new bool[CodePoints];
        foreach (string[] fields in Lines(name).Where(fields => fields.Length > 1 && fields[1] == property))
        {
            (int start, int end) = Range(fields[0]);
            Array.Fill(flags, true, start, end - start + 1);
        }
        return flags;
    }

    // UnicodeData.txt's fields per code point, its First and Last lines expanded; null where it lists nothing.
    internal static string[]?[] UnicodeData()
    {
        var rows = new string[]?[CodePoints];
        int? first = null;
        foreach (string[] fields in Lines("UnicodeData.txt"))
        {
            int code = Hex(fields[0]);
            if (fields[1].EndsWith(", First>", StringComparison.Ordinal))
            {
                first = code;
                continue;
            }
            int start = fields[1].EndsWith(", Last>", StringComparison.Ordinal) ? first!.Value : code;
            first = null;
            for (int c = start; c <= code; c++)
                rows[c] = fields;
        }
        return rows;
    }

    private static void Fill(string[] values, string range, string value, Dictionary<string, string>? aliases)
    {
        (int start, int end) = Range(range);
        string resolved = aliases is not null && aliases.TryGetValue(value, out string? shortName) ? shortName : value;
        Array.Fill(values, resolved, start, end - start + 1);
    }
}
