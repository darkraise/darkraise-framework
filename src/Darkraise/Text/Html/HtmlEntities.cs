namespace Darkraise.Text.Html;

/// <summary>The named characters of HTML.</summary>
internal static partial class HtmlEntities
{
    /// <summary>The length of the longest name that needs no semicolon.</summary>
    internal const int LongestOpenName = 6;

    /// <summary>The length of the longest name.</summary>
    internal const int LongestName = 31;

    /// <summary>What each name stands for, which has a semicolon behind it that is not in the name here.</summary>
    internal static Dictionary<string, string> All { get; } = ReadAll();

    /// <summary>The names that need no semicolon, whatever follows them.</summary>
    internal static HashSet<string> Open { get; } = new(OpenText.Split(' '), StringComparer.Ordinal);

    /// <summary>The names of XHTML 1.0.</summary>
    internal static IEnumerable<string> Xhtml => XhtmlText.Split(' ');

    private static Dictionary<string, string> ReadAll()
    {
        string[] words = AllText.Split(' ');
        var all = new Dictionary<string, string>(words.Length / 2, StringComparer.Ordinal);
        for (int i = 0; i < words.Length; i += 2)
            all.Add(words[i], words[i + 1]);
        return all;
    }
}
