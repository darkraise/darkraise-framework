using System.Globalization;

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
        var factor = char.ToLowerInvariant(value[^1]) switch
        {
            'k' => 1L << 10,
            'm' => 1L << 20,
            'g' => 1L << 30,
            _ => 1L,
        };
        var digits = factor == 1 ? value : value[..^1];
        if (!long.TryParse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
            return null;
        try
        {
            // git rejects a scaled value it cannot represent, so a nonzero product that overflows is not a boolean.
            return checked(number * factor) != 0;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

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
