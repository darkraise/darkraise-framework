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

    internal static bool IsLfsHook(string hook) =>
        hook.Split('\n').SelectMany(ReadCommands).Select(StripCommandPrefixes).Any(IsLfsPrePush);

    // FirstQuoted is the index in Text of the first character that came from quotes or a backslash escape, or -1.
    private readonly record struct Word(string Text, int FirstQuoted);

    // Splits a line into commands of words the way sh does: quotes group text and are removed, and ; && || | & { }
    // end a command and # starts a comment only outside them. A lone & ends a command unless it follows an unquoted,
    // unescaped > or <, as in 2>&1. A | right after such a > is the >| clobber redirection, not a pipe. A hook that
    // echoes "x; git lfs pre-push" runs no such command.
    private static IEnumerable<List<Word>> ReadCommands(string line)
    {
        var words = new List<Word>();
        var word = new StringBuilder();
        var inWord = false;
        var firstQuoted = -1;
        var afterRedirect = false;
        for (var i = 0; i < line.Length; i++)
        {
            var character = line[i];
            var followsRedirect = afterRedirect;
            afterRedirect = false;
            if (character == '\'')
            {
                inWord = true;
                if (firstQuoted < 0)
                    firstQuoted = word.Length;
                var close = line.IndexOf('\'', i + 1);
                var end = close < 0 ? line.Length : close;
                word.Append(line, i + 1, end - i - 1);
                i = end;
            }
            else if (character == '"')
            {
                inWord = true;
                if (firstQuoted < 0)
                    firstQuoted = word.Length;
                for (i++; i < line.Length && line[i] != '"'; i++)
                {
                    if (line[i] == '\\' && i + 1 < line.Length && line[i + 1] is '"' or '\\' or '$' or '`')
                        i++;
                    word.Append(line[i]);
                }
            }
            else if (character == '\\')
            {
                inWord = true;
                if (firstQuoted < 0)
                    firstQuoted = word.Length;
                if (i + 1 < line.Length)
                    word.Append(line[++i]);
            }
            else if (character == '#' && !inWord)
            {
                break;
            }
            else if (char.IsWhiteSpace(character) || IsCommandEnd(line, i, followsRedirect))
            {
                if (inWord)
                {
                    words.Add(new Word(word.ToString(), firstQuoted));
                    word.Clear();
                    inWord = false;
                    firstQuoted = -1;
                }
                if (!char.IsWhiteSpace(character))
                {
                    if (character is '&' or '|' && i + 1 < line.Length && line[i + 1] == character)
                        i++;
                    if (words.Count > 0)
                    {
                        yield return words;
                        words = [];
                    }
                }
            }
            else
            {
                inWord = true;
                afterRedirect = character is '>' or '<';
                word.Append(character);
            }
        }
        if (inWord)
            words.Add(new Word(word.ToString(), firstQuoted));
        if (words.Count > 0)
            yield return words;
    }

    // followsRedirect is true only for a > or < that sh reads as a redirection: unquoted and not escaped.
    private static bool IsCommandEnd(string line, int index, bool followsRedirect) =>
        line[index] is ';' or '{' or '}'
        || (line[index] == '|' && !(followsRedirect && index > 0 && line[index - 1] == '>'))
        || (line[index] == '&' && ((index + 1 < line.Length && line[index + 1] == '&') || !followsRedirect));

    // Words that may stand before the command itself: a shell keyword ("then git lfs pre-push"), exec, or an
    // environment assignment such as GIT_TRACE=1. A quoted keyword or a quoted assignment is an ordinary word;
    // exec and time are prefixes either way: sh runs a quoted time as the time program, which runs the rest as its
    // command. Options right after time (time -p) belong to time, not to the command it runs.
    private static List<Word> StripCommandPrefixes(List<Word> command)
    {
        var skip = 0;
        while (skip < command.Count && IsPrefix(command[skip]))
        {
            var afterTime = command[skip].Text == "time";
            skip++;
            while (afterTime && skip < command.Count && command[skip].Text.StartsWith('-'))
                skip++;
        }
        return command.GetRange(skip, command.Count - skip);
    }

    private static bool IsPrefix(Word word)
    {
        if (word.Text is "exec" or "time")
            return true;
        if (word.Text is "then" or "do" or "else" or "!")
            return word.FirstQuoted < 0;
        return IsAssignment(word.Text) && (word.FirstQuoted < 0 || word.Text.IndexOf('=') < word.FirstQuoted);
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
    private static bool IsLfsPrePush(List<Word> words)
    {
        if (words.Count == 0)
            return false;
        var command = words.ConvertAll(word => word.Text);
        var program = command[0];
        return program[(program.LastIndexOf('/') + 1)..] switch
        {
            "git" => command.Count >= 3 && command[1] == "lfs" && command[2] == "pre-push",
            "git-lfs" => command.Count >= 2 && command[1] == "pre-push",
            _ => false,
        };
    }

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
