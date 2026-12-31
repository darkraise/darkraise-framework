using Darkraise.Remote;

namespace Darkraise.Tests.Remote;

public sealed class RemotePatternTests
{
    [Theory]
    [InlineData("", "", true)]
    [InlineData("", "*", true)]
    [InlineData("", "?", false)]
    [InlineData("a", "", false)]
    [InlineData("db1.example.org", "db1.example.org", true)]
    [InlineData("db1.example.org", "db1.example", false)]
    [InlineData("db1.example", "db1.example.org", false)]
    [InlineData("db1.example.org", "*.example.org", true)]
    [InlineData("example.org", "*.example.org", false)]
    [InlineData("db1.example.org.evil.example", "*.example.org", false)]
    [InlineData("db1.example.org", "db?.example.org", true)]
    [InlineData("db.example.org", "db?.example.org", false)]
    [InlineData("db12.example.org", "db?.example.org", false)]
    [InlineData("192.168.0.17", "192.168.0.*", true)]
    [InlineData("192.168.01.17", "192.168.0.*", false)]
    [InlineData("[db1.example.org]:2222", "[*.example.org]:2222", true)]
    [InlineData("[db1.example.org]:2222", "*.example.org", false)]
    [InlineData("db1.example.org", "*", true)]
    // Nothing but these two characters is special: a dot, a backslash and a bracket stand for themselves.
    [InlineData("db1xexample.org", "db1.example.org", false)]
    [InlineData("a*", "a\\*", false)]
    [InlineData("a", "[a]", false)]
    public void A_pattern_covers_the_whole_text(string text, string pattern, bool expected) =>
        Assert.Equal(expected, RemotePattern.Matches(text, pattern, ignoreCase: false));

    // Only the ASCII letters have two forms. '@' and '`' or '[' and '{' differ by the same bit as 'A' and 'a' do.
    [Theory]
    [InlineData("DB1.Example.ORG", "db?.eXAMPLE.*", true)]
    [InlineData("db1.example.org", "DB1.EXAMPLE.ORG", true)]
    [InlineData("É", "é", false)]
    [InlineData("\u212A", "k", false)]
    [InlineData("@", "`", false)]
    [InlineData("[", "{", false)]
    public void Case_is_ignored_for_ascii_letters_alone(string text, string pattern, bool ignored)
    {
        Assert.Equal(ignored, RemotePattern.Matches(text, pattern, ignoreCase: true));
        Assert.False(RemotePattern.Matches(text, pattern, ignoreCase: false));
    }

    [Fact]
    public void Every_short_pattern_agrees_with_the_definition()
    {
        List<string> texts = Words("ab", 5);
        List<string> patterns = Words("ab*?", 5);
        var wrong = new List<string>();
        foreach (string pattern in patterns)
        {
            foreach (string text in texts)
            {
                if (RemotePattern.Matches(text, pattern, ignoreCase: false) != ByDefinition(text, pattern))
                {
                    wrong.Add($"'{text}' against '{pattern}'");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join(", ", wrong));
    }

    // A line of a known_hosts file may be 64 KiB long. A recursive walk would end the process here, one that tries every
    // split would not come back.
    [Fact]
    public void A_line_full_of_stars_is_walked_at_once()
    {
        string host = new('a', 255);

        Assert.True(RemotePattern.Matches(host, new string('*', 65_536), ignoreCase: false));
        Assert.False(RemotePattern.Matches(host, new string('*', 65_535) + "b", ignoreCase: false));
        Assert.False(RemotePattern.Matches(host, string.Concat(Enumerable.Repeat("*a", 32_767)) + "b", ignoreCase: false));
        Assert.False(RemotePattern.Matches(host, string.Concat(Enumerable.Repeat("*a", 127)) + "*b", ignoreCase: false));
        Assert.True(RemotePattern.Matches(host, string.Concat(Enumerable.Repeat("*a", 255)) + "*", ignoreCase: false));
    }

    // Which prefixes of the text the pattern read so far covers, worked out one pattern character after the other.
    private static bool ByDefinition(string text, string pattern)
    {
        bool[] covered = new bool[text.Length + 1];
        covered[0] = true;
        foreach (char p in pattern)
        {
            bool[] next = new bool[covered.Length];
            for (int length = 0; length < next.Length; length++)
            {
                next[length] =
                    p == '*'
                        ? covered[length] || (length > 0 && next[length - 1])
                        : length > 0 && covered[length - 1] && (p == '?' || p == text[length - 1]);
            }

            covered = next;
        }

        return covered[^1];
    }

    private static List<string> Words(string alphabet, int longest)
    {
        List<string> words = [""];
        int start = 0;
        for (int length = 1; length <= longest; length++)
        {
            for (int end = words.Count; start < end; start++)
            {
                foreach (char c in alphabet)
                {
                    words.Add(words[start] + c);
                }
            }
        }

        return words;
    }
}
