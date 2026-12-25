using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Configuration;

// Finds the files an Include names. Each part of its path may hold `*`, `?` and `[...]`, none of which matches a separator.
[Experimental("DRREMOTE001")]
internal static class ConfigurationGlob
{
    private const string Wildcards = "*?[";

    // The paths that match, in the order of their characters' numbers. A path without a wildcard is its own answer, whether there
    // is such a file or not. The search ends early once it has more than MaxConfigurationFiles at a time, and the answer is
    // longer than that then.
    public static IReadOnlyList<string> Find(
        string path,
        ConfigurationState state,
        SshDirective directive,
        CancellationToken cancellationToken
    )
    {
        int wildcard = path.AsSpan().IndexOfAny(Wildcards);
        if (wildcard < 0)
        {
            return [path];
        }

        int start = wildcard;
        while (start > 0 && !state.Machine.IsSeparator(path[start - 1]))
        {
            start--;
        }

        // Each is a directory with its separator, until the last part of the path makes files of them.
        List<string> found = [path[..start]];
        while (start < path.Length && found.Count > 0)
        {
            int end = start;
            while (end < path.Length && !state.Machine.IsSeparator(path[end]))
            {
                end++;
            }

            string part = path[start..end];
            string separator = end < path.Length ? path[end..(end + 1)] : "";
            List<string> next = [];
            foreach (string directory in found)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (string name in Match(directory, part, state, directive))
                {
                    next.Add(directory + name + separator);
                    if (next.Count > state.Limits.MaxConfigurationFiles)
                    {
                        return next;
                    }
                }
            }

            found = next;
            start = end + separator.Length;
        }

        found.Sort(StringComparer.Ordinal);
        return found;
    }

    // Whether a name matches one part of a pattern. A name that starts with a dot is found only by a pattern that does too.
    internal static bool Matches(ReadOnlySpan<char> name, ReadOnlySpan<char> pattern)
    {
        if (name is ['.', ..] && pattern is not ['.', ..])
        {
            return false;
        }

        // As RemotePattern walks: back to the last '*' alone.
        int position = 0;
        int next = 0;
        int star = -1;
        int runEnd = 0;
        while (position < name.Length)
        {
            if (next < pattern.Length && pattern[next] == '*')
            {
                star = next++;
                runEnd = position;
            }
            else if (next < pattern.Length && TakesOne(pattern[next..], name[position], out int length))
            {
                next += length;
                position++;
            }
            else if (star >= 0)
            {
                next = star + 1;
                position = ++runEnd;
            }
            else
            {
                return false;
            }
        }

        return pattern[next..].IndexOfAnyExcept('*') < 0;
    }

    private static IEnumerable<string> Match(string directory, string part, ConfigurationState state, SshDirective directive) =>
        part.AsSpan().IndexOfAny(Wildcards) < 0
            ? [part]
            : state
                .Machine.ListDirectory(directory)
                .Where(name =>
                {
                    state.Count(directive, name.Length, part.Length);
                    return Matches(name, part);
                });

    // Whether the first element of a pattern takes the character, and how long that element is.
    private static bool TakesOne(ReadOnlySpan<char> pattern, char c, out int length)
    {
        length = 1;
        if (pattern[0] != '[')
        {
            return pattern[0] == '?' || pattern[0] == c;
        }

        // A `]` that comes first is one of the set. Without an end the bracket stands for itself.
        int first = pattern is [_, '!' or '^', ..] ? 2 : 1;
        int end = first + 1 < pattern.Length ? pattern[(first + 1)..].IndexOf(']') : -1;
        if (end < 0)
        {
            return c == '[';
        }

        end += first + 1;
        length = end + 1;
        bool isInSet = false;
        for (int i = first; i < end; i++)
        {
            if (i + 2 < end && pattern[i + 1] == '-')
            {
                isInSet |= c >= pattern[i] && c <= pattern[i + 2];
                i += 2;
            }
            else
            {
                isInSet |= c == pattern[i];
            }
        }

        return isInSet == (first == 1);
    }
}
