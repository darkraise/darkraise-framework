using System.Buffers;
using System.Globalization;
using System.Text;
using Darkraise.Text.Unicode;
using Darkraise.Web.Networking;

namespace Darkraise.Browser.Model;

/// <summary>
/// Makes a text that a page or a server chose one that can stand among the browser's own: one line, without marks that hide or
/// turn text. Every title, file name and address goes through here before a control shows it.
/// </summary>
public static class DisplayText
{
    /// <summary>The most characters of a text that is shown.</summary>
    public const int MaxLength = 512;

    // What a host looks like when it is what it seems: letters of one script, or those that are written together in one language.
    private static readonly UnicodeScript[][] Together =
    [
        [UnicodeScript.Latin, UnicodeScript.Han, UnicodeScript.Hiragana, UnicodeScript.Katakana],
        [UnicodeScript.Latin, UnicodeScript.Han, UnicodeScript.Bopomofo],
        [UnicodeScript.Latin, UnicodeScript.Han, UnicodeScript.Hangul],
    ];

    // Small letters of Cyrillic, then of Greek, that look like a Latin one.
    private static readonly SearchValues<char> LatinLookalikes = SearchValues.Create("асԁеһіјӏорԗԛѕԝхуъьҽпгѵѡ" + "αικνρυωηοτς");

    private static readonly SearchValues<char> Escapes = SearchValues.Create("/?#");

    /// <summary>Gets a text as one line of at most <see cref="MaxLength"/> characters: a title, a file's name, a message.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The line; empty when nothing of the text can be seen.</returns>
    public static string Line(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var line = new StringBuilder(Math.Min(text.Length, MaxLength));
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (line.Length + rune.Utf16SequenceLength > MaxLength)
            {
                line.Append('…');
                break;
            }
            if (Rune.IsWhiteSpace(rune))
            {
                if (line.Length > 0 && line[^1] != ' ')
                    line.Append(' ');
            }
            // The two joiners shape Arabic, Indic scripts and emoji.
            else if (
                rune.Value is 0x200C or 0x200D
                || Rune.GetUnicodeCategory(rune)
                    is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned)
            )
                line.Append(rune);
        }
        return line.ToString().Trim(' ', '\u200C', '\u200D');
    }

    /// <summary>
    /// Gets an address as the address bar shows it: the host as <see cref="Host"/> gives it, the rest as it is written, without
    /// a user name and a password; of a <c>file:</c> address the path.
    /// </summary>
    /// <param name="address">The address, or a path.</param>
    /// <returns>The text; the address to go to, to copy and to keep is never this one.</returns>
    public static string Address(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri))
            return WebOrigin.Of(address) is { IsOpaque: false } origin ? $"{origin}/…" : Line(address);
        if (uri.IsFile)
            return Line(uri.LocalPath);
        if (uri.Scheme is not ("http" or "https"))
            return Line(address);
        int after = address.IndexOf("//", StringComparison.Ordinal);
        if (after < 0)
            return Line(address);
        after += 2;
        int end = address.AsSpan(after).IndexOfAny(Escapes);
        string rest = end < 0 ? "" : address[(after + end)..];
        return Line($"{uri.Scheme}://{HostOf(uri)}{(uri.IsDefaultPort ? "" : $":{uri.Port}")}{rest}");
    }

    /// <summary>
    /// Gets the host of a web address: with the letters of its language, or in its <c>xn--</c> form when it may look like another one:
    /// when it mixes scripts that no language writes together, or has a word of another script whose letters all look Latin.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>The host without its port; of a file its name; empty for any other address.</returns>
    public static string Host(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri))
            return WebOrigin.Of(address).Host;
        if (uri.IsFile)
            return Line(Path.GetFileName(uri.LocalPath.Replace('\\', '/')));
        return uri.Scheme is "http" or "https" ? HostOf(uri) : "";
    }

    private static string HostOf(Uri uri)
    {
        string ascii = uri.HostNameType == UriHostNameType.Dns ? uri.IdnHost : uri.Host;
        if (!ascii.Contains("xn--", StringComparison.OrdinalIgnoreCase))
            return ascii;
        string host;
        try
        {
            host = new IdnMapping().GetUnicode(ascii);
        }
        catch (ArgumentException)
        {
            return ascii;
        }
        string[] labels = host.Split('.');
        return
            labels.All(IsOfOneLanguage)
            && !(Ascii.IsValid(labels[^1]) && labels.SkipLast(1).Any(LooksLatin))
            && Line(host) == host
            ? host
            : ascii;
    }

    // A word that is written in another script and reads as a Latin one, as "аррӏе" does.
    private static bool LooksLatin(string label) =>
        !Ascii.IsValid(label)
        && label.All(letter => char.IsAsciiDigit(letter) || letter == '-' || LatinLookalikes.Contains(letter));

    private static bool IsOfOneLanguage(string label)
    {
        var scripts = new HashSet<UnicodeScript>();
        foreach (ScriptRun run in ScriptRuns.Enumerate(label))
            if (run.Script is not (UnicodeScript.Common or UnicodeScript.Inherited))
                scripts.Add(run.Script);
        return scripts.Count <= 1 || Together.Any(scripts.IsSubsetOf);
    }
}
