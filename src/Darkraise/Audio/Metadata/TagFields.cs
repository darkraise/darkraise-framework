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

    /// <summary>The time of some seconds; null when no sound plays that long.</summary>
    internal static TimeSpan? ReadSeconds(double seconds) => seconds < 1e10 ? TimeSpan.FromSeconds(seconds) : null;

    /// <summary>Puts new parts in the place of the first with the same name, and takes out the others with it.</summary>
    /// <param name="items">The parts.</param>
    /// <param name="nameOf">The name of a part; null for one that stays.</param>
    /// <param name="changes">The names, which differ in more than upper and lower case, and their new parts.</param>
    internal static void Replace<T>(List<T> items, Func<T, string?> nameOf, IReadOnlyList<(string Name, T[] Parts)> changes)
    {
        if (changes.Count == 0)
            return;
        Dictionary<string, T[]> byName = changes.ToDictionary(
            one => one.Name,
            one => one.Parts,
            StringComparer.OrdinalIgnoreCase
        );
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = new List<T>(items.Count);
        foreach (T item in items)
        {
            if (nameOf(item) is not { } name || !byName.TryGetValue(name, out T[]? parts))
                all.Add(item);
            else if (done.Add(name))
                all.AddRange(parts);
        }

        foreach ((string name, T[] parts) in changes)
        {
            if (!done.Contains(name))
                all.AddRange(parts);
        }

        items.Clear();
        items.AddRange(all);
    }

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
