using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

// One pattern of OpenSSH's files: '*' stands for any run of characters, none included, '?' for exactly one, everything
// else for itself. There is no escape. An iterative walk that goes back to the last '*' alone, because a line may hold
// 64 KiB of them: no recursion, no Regex.
[Experimental("DRREMOTE001")]
internal static class RemotePattern
{
    // ignoreCase folds the ASCII letters and nothing else, as OpenSSH does: a wider folding would take two hosts for one.
    public static bool Matches(ReadOnlySpan<char> text, ReadOnlySpan<char> pattern, bool ignoreCase)
    {
        int position = 0;
        int next = 0;
        // The '*' that takes up what follows, and where in the text its run ends for now.
        int star = -1;
        int runEnd = 0;
        while (position < text.Length)
        {
            if (next < pattern.Length && pattern[next] == '*')
            {
                star = next++;
                runEnd = position;
            }
            else if (next < pattern.Length && (pattern[next] == '?' || Same(pattern[next], text[position], ignoreCase)))
            {
                next++;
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

    private static bool Same(char a, char b, bool ignoreCase) => a == b || (ignoreCase && Lower(a) == Lower(b));

    private static char Lower(char c) => char.IsAsciiLetterUpper(c) ? (char)(c | 0x20) : c;
}
