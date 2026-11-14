using System.Globalization;
using System.Text;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Objects;

public enum ObjectStoreUnsupportedReason
{
    None,
    Sha256,
    PartialClone,
    ReplaceRefs,
    Grafts,
    IncrementalMultiPackIndex,
    Reftable,
}

public static class ObjectStoreSupport
{
    // git's own include depth limit.
    private const int MaxIncludeDepth = 10;

    public static ObjectStoreUnsupportedReason Check(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (layout.ObjectFormat == ObjectFormat.Sha256)
            return ObjectStoreUnsupportedReason.Sha256;

        var objectDirectories = ObjectDirectories.Resolve(Path.Combine(layout.CommonDir, "objects"));
        // Ordinal: a skipped include could hide a promisor and report None; a case variant read twice is
        // harmless, and MaxIncludeDepth still ends cycles through case variants.
        var visited = new HashSet<string>(StringComparer.Ordinal);
        if (
            ConfigFileDeclaresPromisor(Path.Combine(layout.CommonDir, "config"), 0, visited)
            || ConfigFileDeclaresPromisor(Path.Combine(layout.GitDir, "config.worktree"), 0, visited)
            || objectDirectories.Any(HasPromisorPack)
        )
            return ObjectStoreUnsupportedReason.PartialClone;

        // Replace refs cannot be listed from a reftable without parsing it, and this check never starts git.
        if (layout.RefStorage == RefStorage.Reftable)
            return ObjectStoreUnsupportedReason.Reftable;

        if (HasReplaceRefs(layout.CommonDir))
            return ObjectStoreUnsupportedReason.ReplaceRefs;

        if (File.Exists(Path.Combine(layout.CommonDir, "info", "grafts")))
            return ObjectStoreUnsupportedReason.Grafts;

        if (objectDirectories.Any(HasIncrementalMultiPackIndex))
            return ObjectStoreUnsupportedReason.IncrementalMultiPackIndex;

        return ObjectStoreUnsupportedReason.None;
    }

    internal readonly record struct ConfigEntry(string Section, string? Subsection, string Key, string? Value);

    internal static bool ConfigDeclaresPromisor(string? config) => config is not null && DeclaresPromisor(ParseConfig(config));

    // git marks a remote as a promisor when any of its promisor values is true (a later false does not
    // unmark it) or when it has a partial-clone filter; older clones set extensions.partialClone instead.
    private static bool DeclaresPromisor(IReadOnlyList<ConfigEntry> entries) =>
        entries.Any(entry =>
            (
                entry.Section == "remote"
                && entry.Subsection is not null
                && (
                    (entry.Key == "promisor" && IsTrue(entry.Value))
                    || (entry.Key == "partialclonefilter" && !string.IsNullOrEmpty(entry.Value))
                )
            ) || (entry.Section == "extensions" && entry.Key == "partialclone" && !string.IsNullOrEmpty(entry.Value))
        );

    private static bool ConfigFileDeclaresPromisor(string path, int depth, HashSet<string> visited)
    {
        if (depth > MaxIncludeDepth || !ObjectDirectories.TryNormalize(path, out var normalized) || !visited.Add(normalized))
            return false;

        var text = ObjectDirectories.ReadShared(path);
        if (text is null)
            return false;

        var entries = ParseConfig(text);
        if (DeclaresPromisor(entries))
            return true;

        foreach (var entry in entries)
        {
            if (entry.Key != "path" || entry.Section is not ("include" or "includeif") || string.IsNullOrEmpty(entry.Value))
                continue;
            // includeIf conditions are not evaluated: following every include can add a fallback, never skip one.
            if (ConfigFileDeclaresPromisor(ResolveIncludePath(path, entry.Value), depth + 1, visited))
                return true;
        }
        return false;
    }

    private static string ResolveIncludePath(string includingFile, string value)
    {
        if (value.StartsWith("~/", StringComparison.Ordinal))
        {
            var home =
                Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, value[2..]);
        }
        return Path.IsPathFullyQualified(value) ? value : Path.Combine(Path.GetDirectoryName(includingFile)!, value);
    }

    // The subset of git's config syntax these keys need: [section], [section "subsection"], [section.subsection],
    // bare keys, quoted values with \" \\ \n \t \b escapes, backslash-newline continuation, # and ; comments.
    internal static List<ConfigEntry> ParseConfig(string text)
    {
        var entries = new List<ConfigEntry>();
        var section = string.Empty;
        string? subsection = null;
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }
            if (c is '#' or ';')
            {
                SkipLine(text, ref i);
                continue;
            }
            if (c == '[')
            {
                (section, subsection) = ParseSectionHeader(text, ref i);
                continue;
            }
            if (!char.IsAsciiLetter(c))
            {
                SkipLine(text, ref i);
                continue;
            }

            var keyStart = i;
            while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '-'))
                i++;
            var key = text[keyStart..i].ToLowerInvariant();
            while (i < text.Length && text[i] is ' ' or '\t')
                i++;

            string? value = null;
            if (i < text.Length && text[i] == '=')
            {
                i++;
                value = ParseValue(text, ref i);
            }
            else
            {
                SkipLine(text, ref i);
            }
            entries.Add(new ConfigEntry(section, subsection, key, value));
        }
        return entries;
    }

    private static (string Section, string? Subsection) ParseSectionHeader(string text, ref int i)
    {
        i++;
        var nameStart = i;
        while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '-' or '.'))
            i++;
        var name = text[nameStart..i];
        string section;
        string? subsection = null;
        var dot = name.IndexOf('.');
        if (dot >= 0)
        {
            section = name[..dot].ToLowerInvariant();
            subsection = name[(dot + 1)..].ToLowerInvariant();
        }
        else
        {
            section = name.ToLowerInvariant();
        }

        while (i < text.Length && text[i] is ' ' or '\t')
            i++;
        if (i < text.Length && text[i] == '"')
        {
            i++;
            var quoted = new StringBuilder();
            while (i < text.Length && text[i] is not ('"' or '\n'))
            {
                if (text[i] == '\\' && i + 1 < text.Length)
                    i++;
                quoted.Append(text[i]);
                i++;
            }
            subsection = quoted.ToString();
            if (i < text.Length && text[i] == '"')
                i++;
        }

        while (i < text.Length && text[i] is not (']' or '\n'))
            i++;
        if (i < text.Length && text[i] == ']')
            i++;
        return (section, subsection);
    }

    private static string ParseValue(string text, ref int i)
    {
        var value = new StringBuilder();
        var pendingSpaces = 0;
        var quoted = false;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\n' || (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n'))
                break;
            if (!quoted && c is '#' or ';')
            {
                SkipLine(text, ref i);
                break;
            }
            if (!quoted && c is ' ' or '\t' or '\r')
            {
                // Whitespace outside quotes is kept only between other characters, one space per character.
                if (value.Length > 0)
                    pendingSpaces++;
                i++;
                continue;
            }

            value.Append(' ', pendingSpaces);
            pendingSpaces = 0;
            if (c == '"')
            {
                quoted = !quoted;
                i++;
                continue;
            }
            if (c == '\\' && i + 1 < text.Length)
            {
                var next = text[i + 1];
                if (next == '\n')
                {
                    i += 2;
                    continue;
                }
                if (next == '\r' && i + 2 < text.Length && text[i + 2] == '\n')
                {
                    i += 3;
                    continue;
                }
                value.Append(
                    next switch
                    {
                        'n' => '\n',
                        't' => '\t',
                        'b' => '\b',
                        _ => next,
                    }
                );
                i += 2;
                continue;
            }
            value.Append(c);
            i++;
        }
        return value.ToString();
    }

    private static void SkipLine(string text, ref int i)
    {
        while (i < text.Length && text[i] != '\n')
            i++;
    }

    // git's boolean rules: no '=' is true, an empty value is false, words are matched case-insensitively,
    // and any other value is an integer (k, m, g suffixes allowed) that is true unless zero.
    internal static bool IsTrue(string? value)
    {
        if (value is null)
            return true;
        if (value.Length == 0)
            return false;
        if (
            value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || value.Equals("on", StringComparison.OrdinalIgnoreCase)
        )
            return true;
        if (
            value.Equals("false", StringComparison.OrdinalIgnoreCase)
            || value.Equals("no", StringComparison.OrdinalIgnoreCase)
            || value.Equals("off", StringComparison.OrdinalIgnoreCase)
        )
            return false;

        var digits = value.TrimEnd('k', 'K', 'm', 'M', 'g', 'G');
        if (long.TryParse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
            return number != 0;
        // git rejects anything else as a bad boolean; treating it as true keeps the repository on the CLI.
        return true;
    }

    private static bool HasPromisorPack(string objectsDirectory)
    {
        var pack = Path.Combine(objectsDirectory, "pack");
        return Directory.Exists(pack) && ObjectDirectories.GetFiles(pack, "*.promisor").Length > 0;
    }

    private static bool HasIncrementalMultiPackIndex(string objectsDirectory) =>
        File.Exists(Path.Combine(objectsDirectory, "pack", "multi-pack-index.d", "multi-pack-index-chain"));

    private static bool HasReplaceRefs(string commonDir)
    {
        var loose = Path.Combine(commonDir, "refs", "replace");
        if (Directory.Exists(loose))
        {
            try
            {
                if (
                    Directory
                        .EnumerateFiles(loose, "*", SearchOption.AllDirectories)
                        .Any(file => !file.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
                )
                    return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // An unlistable refs/replace may hide a replacement git would apply; only the CLI can tell.
                return true;
            }
        }

        var packedPath = Path.Combine(commonDir, "packed-refs");
        if (!File.Exists(packedPath))
            return false;

        var packed = ObjectDirectories.ReadShared(packedPath);
        // Present but unreadable: it may list a replace ref, so stay on the CLI.
        return packed is null || packed.Contains(" refs/replace/", StringComparison.Ordinal);
    }
}
