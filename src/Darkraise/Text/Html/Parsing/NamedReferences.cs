namespace Darkraise.Text.Html.Parsing;

/// <summary>The named character references of the HTML standard.</summary>
internal static partial class NamedReferences
{
    private static readonly (Dictionary<string, string> Texts, HashSet<string> Bare) Tables = Read();

    private static readonly int LongestName = Tables.Texts.Keys.Max(static name => name.Length);

    /// <summary>The text of every name, which is written without its <c>;</c>.</summary>
    internal static Dictionary<string, string> Texts => Tables.Texts;

    /// <summary>The names a reference may give without a closing <c>;</c>.</summary>
    internal static HashSet<string> NamesWithoutSemicolon => Tables.Bare;

    /// <summary>
    /// The text of the longest reference that <paramref name="source"/>, which follows an <c>&amp;</c>, starts with, or
    /// null when it starts with none (WHATWG HTML §13.2.5.73).
    /// </summary>
    /// <param name="source">What follows the <c>&amp;</c>.</param>
    /// <param name="inAttributeValue">
    /// Whether a name without its <c>;</c> is left as written when <c>=</c>, a letter or a digit follows it.
    /// </param>
    /// <param name="length">The reference's length in <paramref name="source"/>.</param>
    internal static string? Match(ReadOnlySpan<char> source, bool inAttributeValue, out int length)
    {
        int run = 0;
        while (run < source.Length && run < LongestName && char.IsAsciiLetterOrDigit(source[run]))
        {
            run++;
        }

        var texts = Tables.Texts.GetAlternateLookup<ReadOnlySpan<char>>();
        if (run < source.Length && source[run] == ';' && texts.TryGetValue(source[..run], out string? text))
        {
            length = run + 1;
            return text;
        }

        var bare = Tables.Bare.GetAlternateLookup<ReadOnlySpan<char>>();
        for (length = run; length > 0; length--)
        {
            if (!bare.Contains(source[..length]))
            {
                continue;
            }

            char next = length < source.Length ? source[length] : '\0';
            return inAttributeValue && (next == '=' || char.IsAsciiLetterOrDigit(next)) ? null : texts[source[..length]];
        }

        return null;
    }

    private static (Dictionary<string, string> Texts, HashSet<string> Bare) Read()
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        var bare = new HashSet<string>(StringComparer.Ordinal);
        foreach (string entry in Data.Split(' '))
        {
            int end = entry.AsSpan().IndexOfAny(';', ',');
            string name = entry[..end];
            texts.Add(name, entry[(end + 1)..]);
            if (entry[end] == ',')
            {
                bare.Add(name);
            }
        }

        return (texts, bare);
    }
}
