using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace Darkraise.Audio.Metadata;

/// <summary>What the formats have in common in how they write numbers and lists as text.</summary>
internal static class TagFields
{
    /// <summary>Reads a text without the character 0, which some programs write behind it and which no text can have.</summary>
    internal static string Decode(Encoding encoding, ReadOnlySpan<byte> bytes) =>
        encoding.GetString(bytes).Replace("\0", "", StringComparison.Ordinal);

    /// <summary>Reads <c>3</c> or <c>3/12</c>.</summary>
    internal static (int? Number, int? Count) ReadPair(string? text)
    {
        if (text is null)
            return (null, null);
        int slash = text.IndexOf('/', StringComparison.Ordinal);
        return slash < 0 ? (ReadNumber(text), null) : (ReadNumber(text.AsSpan(0, slash)), ReadNumber(text.AsSpan(slash + 1)));
    }

    internal static int? ReadNumber(ReadOnlySpan<char> text) =>
        int.TryParse(
            text,
            NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            CultureInfo.InvariantCulture,
            out int number
        ) && number is > 0 and <= ushort.MaxValue
            ? number
            : null;

    internal static string? WritePair(int? number, int? count) =>
        (number, count) switch
        {
            (null, null) => null,
            (_, null) => Write(number.Value),
            _ => $"{Write(number ?? 0)}/{Write(count.Value)}",
        };

    internal static string Write(int number) => number.ToString(CultureInfo.InvariantCulture);

    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> Others(IEnumerable<(string Name, string Value)> texts)
    {
        var all = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, string value) in texts)
        {
            if (!all.TryGetValue(name, out IReadOnlyList<string>? values))
                all.Add(name, values = new List<string>());
            ((List<string>)values).Add(value);
        }

        return new ReadOnlyDictionary<string, IReadOnlyList<string>>(all);
    }
}
