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

    // Text that shows nothing, however long it is, costs no more than this.
    private const int MaxRead = 8 * MaxLength;

    // A host has 253 characters at most.
    private const int MaxSite = 80;

    // What a host looks like when it is what it seems: letters of one script, or those that are written together in one language.
    private static readonly UnicodeScript[][] Together =
    [
        [UnicodeScript.Latin, UnicodeScript.Han, UnicodeScript.Hiragana, UnicodeScript.Katakana],
        [UnicodeScript.Latin, UnicodeScript.Han, UnicodeScript.Bopomofo],
        [UnicodeScript.Latin, UnicodeScript.Han, UnicodeScript.Hangul],
    ];

    // Small letters of Cyrillic, then of Greek, that look like a Latin one.
    private static readonly SearchValues<char> LatinLookalikes = SearchValues.Create("асԁеһіјӏорԗԛѕԝхуъьҽпгѵѡ" + "αικνρυωηοτς");

    // Letters by their class that read as a mark, as nothing or as a Latin letter: the clicks "!" and "|", glottal stops, fillers of
    // Hangul, vowels of Khmer that are not seen, "ɑ" and "ɡ".
    private static readonly SearchValues<char> FalseLetters = SearchValues.Create(
        "\u01C0\u01C1\u01C2\u01C3\u0251\u0261\u0294\u0295\u115F\u1160\u17B4\u17B5\u3006\u3164\uA78C\uA78F"
    );

    // Letters of Chinese and Japanese that are one stroke, which between Latin letters is a slash, a hyphen or a dot.
    private static readonly SearchValues<char> Strokes = SearchValues.Create("一丨丶丿乀乁亅ノソゾンーヽヾゝゞヘへ々");

    private static readonly SearchValues<char> Escapes = SearchValues.Create("/?#");

    /// <summary>Gets a text as one line of at most <see cref="MaxLength"/> characters: a title, a file's name, a message.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The line; empty when nothing of the text can be seen.</returns>
    public static string Line(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var line = new StringBuilder(Math.Min(text.Length, MaxLength));
        int read = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            if ((read += rune.Utf16SequenceLength) > MaxRead)
            {
                if (line.Length > 0)
                    line.Append('…');
                break;
            }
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
            else if (rune.Value is 0x200C or 0x200D || !IsHidden(rune))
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
        if (Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) && uri.IsFile)
            return Line(uri.LocalPath);
        return Line(WebText(uri, address) ?? address);
    }

    /// <summary>
    /// Gets an address as <see cref="Address"/> does, but whole and for a text box: what cannot be seen is escaped and not left out,
    /// so that the text leads to the same place. One longer than any that is taken is cut.
    /// </summary>
    /// <param name="address">The address, or a path.</param>
    /// <returns>The text.</returns>
    public static string Editable(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        string text;
        if (Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) && uri.IsFile)
            text = uri.LocalPath.EnumerateRunes().Any(rune => IsHidden(rune) || rune.Value != ' ' && Rune.IsWhiteSpace(rune))
                ? LocalPath.ToAddress(uri.LocalPath)
                : uri.LocalPath;
        else
            text = Escaped(WebText(uri, address) ?? address);
        return text.Length <= KeptText.MaxAddress ? text : text[..KeptText.MaxAddress] + "…";
    }

    // The web address with its host as HostOf gives it, and without a user name and a password; null for any other.
    private static string? WebText(Uri? uri, string address)
    {
        if (uri is null)
            return WebOrigin.Of(address) is { IsOpaque: false } origin ? $"{origin}/…" : null;
        int after = address.IndexOf("//", StringComparison.Ordinal);
        if (uri.Scheme is not ("http" or "https") || after < 0)
            return null;
        after += 2;
        int end = address.AsSpan(after).IndexOfAny(Escapes);
        string rest = end < 0 ? "" : address[(after + end)..];
        return $"{uri.Scheme}://{HostOf(uri)}{(uri.IsDefaultPort ? "" : $":{uri.Port}")}{rest}";
    }

    private static string Escaped(string address)
    {
        if (!address.EnumerateRunes().Any(IsUnseen))
            return address;
        var text = new StringBuilder(address.Length);
        foreach (Rune rune in address.EnumerateRunes())
            text.Append(IsUnseen(rune) ? Uri.EscapeDataString(rune.ToString()) : rune.ToString());
        return text.ToString();

        static bool IsUnseen(Rune rune) => IsHidden(rune) || Rune.IsWhiteSpace(rune);
    }

    private static bool IsHidden(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned;

    /// <summary>
    /// Gets the host of an address as a sentence or a caption names it: one that is long loses its front, never its end, which says
    /// whose it is.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns><see cref="Host"/>, with "…" in place of the names at its front.</returns>
    public static string Site(string address)
    {
        string host = Host(address);
        if (host.Length <= MaxSite)
            return host;
        // The name of a file has its kind at its end.
        if (WebOrigin.Of(address).IsOpaque)
            return "…" + host[^MaxSite..].TrimStart();
        int from = host.Length - MaxSite;
        // The site's own name may be longer: two names at the end stay in any case.
        int last = host.LastIndexOf('.', Math.Max(0, host.LastIndexOf('.') - 1));
        int dot = host.IndexOf('.', from);
        return dot < 0 || last < 0 ? host : "…" + host[(Math.Min(dot, last) + 1)..];
    }

    /// <summary>
    /// Gets the host of a web address: with the letters of its language, or in its <c>xn--</c> form when it may look like another one:
    /// when it has anything but letters and digits between its dots, mixes scripts that no language writes together, or has a word of
    /// another script whose letters all look Latin.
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
            labels.All(label => Ascii.IsValid(label) || IsOfLetters(label) && IsOfOneLanguage(label))
            && !(Ascii.IsValid(labels[^1]) && labels.SkipLast(1).Any(LooksLatin))
            && Line(host) == host
            ? host
            : ascii;
    }

    // Letters, marks, digits and the hyphen, as a word is written: "com⁄login" has a sign that reads as the end of the host.
    private static bool IsOfLetters(string label)
    {
        bool isLatin = false;
        bool isLatinAlone = false;
        foreach (Rune rune in label.EnumerateRunes())
        {
            if (rune.IsAscii ? !(Rune.IsLetterOrDigit(rune) || rune.Value == '-') : !IsLetter(rune))
                return false;
            isLatin |= rune.IsAscii && Rune.IsLetter(rune);
            isLatinAlone |=
                rune.IsBmp && Strokes.Contains((char)rune.Value)
                || !rune.IsAscii && Rune.GetUnicodeCategory(rune) == UnicodeCategory.DecimalDigitNumber;
        }
        return !(isLatin && isLatinAlone);
    }

    // Not the letters that stand for another one in a wide, a narrow or a mathematical form, nor small capitals, nor marks that are
    // laid over a letter of any script.
    private static bool IsLetter(Rune rune) =>
        rune.IsBmp
            ? !FalseLetters.Contains((char)rune.Value)
                && rune.Value
                    is not (
                        >= 0x0300
                        and <= 0x036F
                        or >= 0x1D00
                        and <= 0x1DFF
                        or >= 0x20D0
                        and <= 0x214F
                        or >= 0x2C60
                        and <= 0x2C7F
                        or >= 0xA720
                        and <= 0xA78A
                        or >= 0xF900
                        and <= 0xFFFF
                    )
                && Rune.GetUnicodeCategory(rune)
                    is UnicodeCategory.LowercaseLetter
                        or UnicodeCategory.OtherLetter
                        or UnicodeCategory.NonSpacingMark
                        or UnicodeCategory.SpacingCombiningMark
                        or UnicodeCategory.DecimalDigitNumber
                || rune.Value is 0x0E46 or 0x3005 or 0x309D or 0x309E or (>= 0x30FC and <= 0x30FE)
            : rune.Value is >= 0x20000 and < 0x2F800;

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
