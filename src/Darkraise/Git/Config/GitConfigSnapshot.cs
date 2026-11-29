namespace Darkraise.Git.Config;

public enum GitConfigScope
{
    System,
    Global,
    Local,
    Worktree,
    Command,
}

// Key as `git config --list` prints it: section and name lower-cased, subsection as written. A key written without
// `=` (git's implicit true) has the value "true".
public sealed record GitConfigEntry(string Key, string Value, GitConfigScope Scope, string? Origin);

public sealed class GitConfigSnapshot
{
    private readonly Dictionary<string, List<string>> _values = new(StringComparer.Ordinal);

    public GitConfigSnapshot(IReadOnlyList<GitConfigEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Entries = entries;
        foreach (var entry in entries)
        {
            var key = NormalizeKey(entry.Key);
            if (!_values.TryGetValue(key, out var values))
                _values[key] = values = [];
            values.Add(entry.Value);
        }
    }

    // In git's order: system, global, local, worktree, then command-line values, includes where they appear.
    public IReadOnlyList<GitConfigEntry> Entries { get; }

    // The last value wins, as for `git config --get`.
    public string? Get(string key) => _values.TryGetValue(NormalizeKey(key), out var values) ? values[^1] : null;

    public IReadOnlyList<string> GetAll(string key) => _values.TryGetValue(NormalizeKey(key), out var values) ? values : [];

    // Null when the key is missing or its last value is not one of git's boolean spellings.
    public bool? GetBool(string key) => Get(key) is { } value ? ParseBool(value) : null;

    internal static bool? ParseBool(string value)
    {
        if (
            value.Length == 0
            || value.Equals("false", StringComparison.OrdinalIgnoreCase)
            || value.Equals("no", StringComparison.OrdinalIgnoreCase)
            || value.Equals("off", StringComparison.OrdinalIgnoreCase)
        )
            return false;
        if (
            value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || value.Equals("on", StringComparison.OrdinalIgnoreCase)
        )
            return true;
        return ParseNumericBool(value);
    }

    // git reads a number as strtoimax with base 0 does, then an optional k/m/g unit; a numeric boolean must fit a
    // 32-bit int after scaling. strtoimax skips leading C whitespace, which a quoted value can keep.
    private static bool? ParseNumericBool(string value)
    {
        var rest = value.AsSpan().TrimStart(" \t\n\v\f\r");
        var negative = rest.Length > 0 && rest[0] == '-';
        if (rest.Length > 0 && rest[0] is '+' or '-')
            rest = rest[1..];

        var radix = 10;
        if (rest.Length > 1 && rest[0] == '0' && rest[1] is 'x' or 'X')
        {
            radix = 16;
            rest = rest[2..];
        }
        else if (rest.Length > 0 && rest[0] == '0')
            radix = 8;

        long magnitude = 0;
        var digitCount = 0;
        while (digitCount < rest.Length && DigitValue(rest[digitCount]) is var digit && digit >= 0 && digit < radix)
        {
            magnitude = magnitude * radix + digit;
            if (magnitude > uint.MaxValue)
                return null;
            digitCount++;
        }
        if (digitCount == 0)
            return null;

        var unit = rest[digitCount..];
        var factor = unit switch
        {
            [] => 1L,
            ['k' or 'K'] => 1L << 10,
            ['m' or 'M'] => 1L << 20,
            ['g' or 'G'] => 1L << 30,
            _ => 0L,
        };
        if (factor == 0)
            return null;

        var scaled = negative ? -magnitude * factor : magnitude * factor;
        return scaled is >= int.MinValue and <= int.MaxValue ? scaled != 0 : null;
    }

    private static int DigitValue(char character) =>
        character switch
        {
            >= '0' and <= '9' => character - '0',
            >= 'a' and <= 'f' => character - 'a' + 10,
            >= 'A' and <= 'F' => character - 'A' + 10,
            _ => -1,
        };

    // Section and name are case-insensitive, the subsection between them is not.
    internal static string NormalizeKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var first = key.IndexOf('.');
        var last = key.LastIndexOf('.');
        if (first < 0)
            return key.ToLowerInvariant();
        return key[..first].ToLowerInvariant() + key[first..last] + key[last..].ToLowerInvariant();
    }
}
