using System.Globalization;
using System.Text;
using System.Text.Unicode;

namespace Darkraise.Git.Lfs;

// Installed: the git-lfs binary answers "git lfs version". Enabled: git's lfs filter is configured and the
// repository's pre-push hook runs git-lfs, which is what "git lfs install" sets up. TrackedPatterns: the patterns
// the work tree's root .gitattributes gives filter=lfs, as written there.
public sealed record LfsStatus(bool Installed, bool Enabled, IReadOnlyList<string> TrackedPatterns);

public static partial class GitLfs
{
    private const int MaxPointerSize = 1024;

    private static readonly string[] Versions = ["https://git-lfs.github.com/spec/v1", "https://hawser.github.com/spec/v1"];

    // The pointer format of https://github.com/git-lfs/git-lfs/blob/main/docs/spec.md: under 1024 bytes of UTF-8,
    // "key value\n" lines, version first, the other keys sorted, oid "sha256:<64 lowercase hex>" and a decimal size
    // required. An empty file passes through LFS unchanged, so it is not reported as a pointer.
    public static bool IsPointer(ReadOnlySpan<byte> content)
    {
        if (content.IsEmpty || content.Length >= MaxPointerSize || content[^1] != (byte)'\n' || !Utf8.IsValid(content))
            return false;

        var lines = Encoding.UTF8.GetString(content[..^1]).Split('\n');
        if (lines.Length < 3 || !TrySplit(lines[0], out var firstKey, out var version))
            return false;
        if (firstKey != "version" || !Versions.Contains(version))
            return false;

        string? previous = null;
        var hasOid = false;
        var hasSize = false;
        for (var i = 1; i < lines.Length; i++)
        {
            if (!TrySplit(lines[i], out var key, out var value))
                return false;
            if (key == "version" || (previous is not null && string.CompareOrdinal(previous, key) >= 0))
                return false;
            previous = key;
            if (key == "oid")
            {
                if (!IsSha256Oid(value))
                    return false;
                hasOid = true;
            }
            else if (key == "size")
            {
                if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    return false;
                hasSize = true;
            }
        }
        return hasOid && hasSize;
    }

    // Lines are "<pattern> <attributes...>"; comments, blank lines and [attr] macro definitions are skipped. git lfs
    // writes the file with CRLF on Windows when it creates it, and writes a space in a pattern as [[:space:]].
    internal static IReadOnlyList<string> ParseTrackedPatterns(string gitattributes)
    {
        ArgumentNullException.ThrowIfNull(gitattributes);
        var patterns = new List<string>();
        foreach (var rawLine in gitattributes.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("[attr]", StringComparison.Ordinal))
                continue;
            var fields = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (fields.Skip(1).Contains("filter=lfs") && !patterns.Contains(fields[0]))
                patterns.Add(fields[0]);
        }
        return patterns;
    }

    private static readonly string[] CommandSeparators = [";", "&&", "||", "|", "{", "}"];

    internal static bool IsLfsHook(string hook) =>
        hook.Split('\n')
            .Select(StripComment)
            .SelectMany(line => line.Split(CommandSeparators, StringSplitOptions.None))
            .Select(StripCommandPrefixes)
            .Any(IsLfsPrePush);

    // Words that may stand before the command itself: a shell keyword ("then git lfs pre-push"), exec, or an
    // environment assignment such as GIT_TRACE=1.
    private static string StripCommandPrefixes(string command)
    {
        var rest = command.Trim();
        while (true)
        {
            var word = rest[..WordLength(rest)];
            if (word is not ("then" or "do" or "else" or "!" or "time" or "exec") && !IsAssignment(word))
                return rest;
            rest = rest[word.Length..].TrimStart();
        }
    }

    private static int WordLength(string text)
    {
        var length = 0;
        while (length < text.Length && !char.IsWhiteSpace(text[length]))
            length++;
        return length;
    }

    private static bool IsAssignment(string word)
    {
        var equals = word.IndexOf('=');
        if (equals <= 0 || char.IsAsciiDigit(word[0]))
            return false;
        foreach (var character in word.AsSpan(0, equals))
        {
            if (!(char.IsAsciiLetterOrDigit(character) || character == '_'))
                return false;
        }
        return true;
    }

    // The program may be named by a path such as /usr/bin/git.
    private static bool IsLfsPrePush(string command)
    {
        var program = command[..WordLength(command)];
        var arguments = command[program.Length..];
        return program[(program.LastIndexOf('/') + 1)..] switch
        {
            "git" => IsPrePushCommand(arguments, " lfs pre-push"),
            "git-lfs" => IsPrePushCommand(arguments, " pre-push"),
            _ => false,
        };
    }

    private static string StripComment(string line)
    {
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '#' && (i == 0 || char.IsWhiteSpace(line[i - 1])))
                return line[..i];
        }
        return line;
    }

    private static bool IsPrePushCommand(string command, string prefix) =>
        command.StartsWith(prefix, StringComparison.Ordinal)
        && (command.Length == prefix.Length || char.IsWhiteSpace(command[prefix.Length]));

    internal static bool IsLfsVersion(string output) => output.StartsWith("git-lfs/", StringComparison.Ordinal);

    // Exactly one space between key and value; keys use [a-z0-9.-]; values hold no CR.
    private static bool TrySplit(string line, out string key, out string value)
    {
        key = "";
        value = "";
        var space = line.IndexOf(' ');
        if (space <= 0 || space == line.Length - 1 || line[space + 1] == ' ' || line.Contains('\r'))
            return false;
        key = line[..space];
        value = line[(space + 1)..];
        foreach (var character in key)
        {
            if (!(char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '.' or '-'))
                return false;
        }
        return true;
    }

    private static bool IsSha256Oid(string value)
    {
        const string prefix = "sha256:";
        if (!value.StartsWith(prefix, StringComparison.Ordinal) || value.Length != prefix.Length + 64)
            return false;
        foreach (var character in value.AsSpan(prefix.Length))
        {
            if (!(char.IsAsciiDigit(character) || character is >= 'a' and <= 'f'))
                return false;
        }
        return true;
    }
}
