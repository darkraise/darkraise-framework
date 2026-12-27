using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>
/// Gives names to the places of a document that links lead to. The links tell them as numbers of bytes, so the text is
/// one with a letter for each byte.
/// </summary>
internal static partial class MarkupPlaces
{
    // What is looked at of a tag.
    private const int MaxTag = 4096;

    // How many tags that can have no name are passed over.
    private const int MaxSkipped = 16;

    /// <summary>Gives the text with the names in it.</summary>
    /// <param name="text">The text.</param>
    /// <param name="places">The places.</param>
    /// <param name="encoding">What the bytes of the names mean.</param>
    /// <param name="names">Takes the name of each place that can have one.</param>
    internal static string Mark(string text, IEnumerable<int> places, Encoding encoding, Dictionary<int, string> names)
    {
        var known = new Dictionary<int, string>();
        var added = new List<(int At, string Text)>();
        foreach (int place in places)
        {
            (int at, int length) = FindTag(text, Math.Clamp(place, 0, text.Length));
            if (!known.TryGetValue(at, out string? name))
            {
                name = NameIn(text.AsSpan(at, length), encoding);
                if (name is null)
                {
                    name = $"p{place}";
                    added.Add(length > 0 ? (EndOfName(text, at), $" id=\"{name}\"") : (at, $"<span id=\"{name}\"></span>"));
                }

                known.Add(at, name);
            }

            if (name.Length > 0)
                names[place] = name;
        }

        added.Sort((one, other) => one.At.CompareTo(other.At));
        var marked = new StringBuilder(text.Length + added.Sum(one => one.Text.Length));
        int done = 0;
        foreach ((int at, string mark) in added)
        {
            marked.Append(text, done, at - done).Append(mark);
            done = at;
        }

        return marked.Append(text, done, text.Length - done).ToString();
    }

    // The tag that a place lies in or that follows it; without a length where a letter comes first.
    private static (int At, int Length) FindTag(string text, int place)
    {
        int back = Math.Min(place, MaxTag),
            open = text.AsSpan(place - back, back).LastIndexOfAny('<', '>'),
            at = open >= 0 && text[place - back + open] == '<' ? place - back + open : place;
        for (int i = 0; i < MaxSkipped && at < text.Length; i++)
        {
            ReadOnlySpan<char> rest = text.AsSpan(at, Math.Min(MaxTag, text.Length - at));
            int next;
            if (rest[0] != '<')
            {
                next = rest.IndexOf('<');
                if (next < 0 || !rest[..next].IsWhiteSpace())
                    return (at, 0);
            }
            else
            {
                next = rest.IndexOf('>') + 1;
                if (next == 0)
                    break;
                if (rest.Length > 1 && char.IsAsciiLetter(rest[1]) && !IsBreak(rest[..next]))
                    return (at, next);
            }

            at += next;
        }

        return (place, 0);
    }

    private static bool IsBreak(ReadOnlySpan<char> tag) => tag.Contains("pagebreak", StringComparison.OrdinalIgnoreCase);

    private static int EndOfName(string text, int at)
    {
        for (at++; at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] is ':' or '-' or '_'); at++) { }

        return at;
    }

    // As the reader of the markup gives it later; empty where nothing is left of it then.
    private static string? NameIn(ReadOnlySpan<char> tag, Encoding encoding)
    {
        if (tag.IsEmpty)
            return null;
        Match name = NamePattern().Match(tag.ToString());
        return name.Success
            ? LooseXml.Clean(WebUtility.HtmlDecode(encoding.GetString(Encoding.Latin1.GetBytes(name.Groups[1].Value))))
            : null;
    }

    [GeneratedRegex("""(?:\sid|^<a\s(?:[^>]*\s)?name)\s*=\s*["']?([^"'\s>/]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex NamePattern();
}
