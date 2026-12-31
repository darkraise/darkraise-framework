using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Web.Networking;

namespace Darkraise.Browser.Model;

/// <summary>What a typed text is.</summary>
public enum AddressKind
{
    /// <summary>The address of a web page.</summary>
    Web,

    /// <summary>Words to search for.</summary>
    Search,

    /// <summary>A file of this computer.</summary>
    File,

    /// <summary>
    /// A file of another computer. Nothing opens it, for that one would be given the user's name with the question; and no server of
    /// searches hears of it.
    /// </summary>
    OtherComputer,
}

/// <summary>Where a typed text leads.</summary>
/// <param name="Kind">What the text is.</param>
/// <param name="Address">
/// Where to go: an http or https address, or the full path of a file. Of a search it is that of its results, and of a file of another
/// computer the text.
/// </param>
/// <param name="Fallback">
/// The http address to go to when nothing answers at <paramref name="Address"/>, for a text without a scheme; null for any
/// other, and for this computer. <see cref="BrowserTab.Fail"/> decides when.
/// </param>
public sealed record AddressTarget(AddressKind Kind, string Address, string? Fallback = null);

/// <summary>
/// Reads what the user typed or pasted into the address bar or the search box (<see cref="Read"/>), and what they dropped, picked or
/// gave on the command line (<see cref="ReadPlace"/>).
/// </summary>
public static class AddressText
{
    // Servers of searches take no longer address.
    private const int MaxSearch = 1500;

    // Of programs, with a number after the colon as a host has its port.
    private static readonly HashSet<string> Schemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "tel",
        "sms",
        "callto",
        "fax",
        "data",
        "about",
        "javascript",
    };

    /// <summary>
    /// Gets where a text leads. It is an address when it has no space and a scheme the browser opens (http, https, file), or is
    /// a host name with a dot, a port or <c>localhost</c>; a path of this computer is a file, spaces and all; everything else
    /// is a search, <c>javascript:</c> and <c>data:</c> included, but for a path to another computer. Without a scheme it
    /// is an https address with an http one to fall back to, but for this computer itself, where http alone is asked for.
    /// </summary>
    /// <param name="text">The text, line breaks of a paste included.</param>
    /// <param name="settings">Which search the user wants.</param>
    /// <returns>Where it leads, or null when there is no text.</returns>
    public static AddressTarget? Read(string text, SettingsValues settings)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(settings);
        (string line, string joined) = Clean(text);
        if (line.Length == 0)
            return null;
        // Explorer copies a path in quotes.
        string path = line is ['"', _, .., '"'] ? line[1..^1] : line;
        if ((LocalPath.Is(path) ? path : LocalPath.Of(path)) is { } file)
            return new AddressTarget(AddressKind.File, file);
        if (IsOfOtherComputer(path))
            return new AddressTarget(AddressKind.OtherComputer, path);
        return WebOf(line)
            ?? (joined.Contains("://", StringComparison.Ordinal) ? WebOf(joined) : null)
            ?? SearchOf(line, settings);
    }

    /// <summary>
    /// Gets where something leads that is a file or an address: one dropped, picked or given on the command line. It is never searched
    /// for, because it may name files and people.
    /// </summary>
    /// <param name="text">The path or the address.</param>
    /// <param name="settings">What the user has set.</param>
    /// <returns>Where it leads, or null when it is neither.</returns>
    public static AddressTarget? ReadPlace(string text, SettingsValues settings) =>
        Read(text, settings) is { Kind: not AddressKind.Search } place ? place : null;

    private static bool IsOfOtherComputer(string text) =>
        text.StartsWith(@"\\", StringComparison.Ordinal)
        || text.StartsWith("//", StringComparison.Ordinal) && text.LastIndexOf('/') > 2
        || text.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && text.AsSpan(5).TrimStart() is ['/' or '\\', ..];

    /// <summary>Gets the search for a text, whatever else it may be.</summary>
    /// <param name="text">The text.</param>
    /// <param name="settings">Which search the user wants.</param>
    /// <returns>The search, or null when there is no text.</returns>
    public static AddressTarget? Search(string text, SettingsValues settings)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(settings);
        string line = Clean(text).Line;
        return line.Length == 0 ? null : SearchOf(line, settings);
    }

    private static AddressTarget SearchOf(string text, SettingsValues settings)
    {
        if (text.Length > MaxSearch)
            text = text[..(char.IsHighSurrogate(text[MaxSearch - 1]) ? MaxSearch - 1 : MaxSearch)];
        string address = settings.Search switch
        {
            SearchEngine.Google => "https://www.google.com/search?q=%s",
            SearchEngine.Bing => "https://www.bing.com/search?q=%s",
            SearchEngine.Custom when BrowserSettings.IsSearchAddress(settings.SearchAddress) => settings.SearchAddress,
            _ => "https://duckduckgo.com/?q=%s",
        };
        return new AddressTarget(AddressKind.Search, address.Replace("%s", Uri.EscapeDataString(text), StringComparison.Ordinal));
    }

    private static AddressTarget? WebOf(string text)
    {
        if (text.Length > KeptText.MaxAddress || text.Any(char.IsWhiteSpace))
            return null;
        int colon = text.IndexOf(':');
        if (colon > 0 && text[..colon].ToLowerInvariant() is "http" or "https")
            return WebOrigin.Of(text).IsOpaque ? null : new AddressTarget(AddressKind.Web, text);
        int end = text.AsSpan().IndexOfAny("/?#\\");
        string server = end < 0 ? text : text[..end];
        if (!IsServer(server, out bool isThisComputer) || WebOrigin.Of("https://" + text).IsOpaque)
            return null;
        return isThisComputer
            ? new AddressTarget(AddressKind.Web, "http://" + text)
            : new AddressTarget(AddressKind.Web, "https://" + text, "http://" + text);
    }

    // A host with or without a port, of which nobody says that they are words: "1:30", "3.14" and "so..." are none.
    private static bool IsServer(string text, out bool isThisComputer)
    {
        isThisComputer = false;
        string host = text;
        bool hasPort = false;
        if (text.LastIndexOf(':') is > 0 and var colon && !text.EndsWith(']'))
        {
            host = text[..colon];
            hasPort = int.TryParse(text.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int port);
            if (!hasPort || port is < 1 or > 65535 || Schemes.Contains(host))
                return false;
        }
        if (host is ['[', .. var inner, ']'])
        {
            if (!IPAddress.TryParse(inner, out IPAddress? six) || six.AddressFamily != AddressFamily.InterNetworkV6)
                return false;
            isThisComputer = IPAddress.IsLoopback(six);
            return true;
        }
        if (host.EndsWith('.'))
            host = host[..^1];
        string[] labels = host.Split('.');
        if (!Array.TrueForAll(labels, IsLabel))
            return false;
        if (labels[^1].All(char.IsAsciiDigit))
        {
            if (labels.Length != 4 || !IPAddress.TryParse(host, out IPAddress? four))
                return false;
            isThisComputer = IPAddress.IsLoopback(four);
            return true;
        }
        isThisComputer = labels[^1].Equals("localhost", StringComparison.OrdinalIgnoreCase);
        return isThisComputer || hasPort || labels.Length > 1;
    }

    private static bool IsLabel(string label) =>
        label.Length is > 0 and <= 63
        && label.EnumerateRunes().All(rune => Rune.IsLetterOrDigit(rune) || rune.Value is '-' or '_' || IsMark(rune));

    private static bool IsMark(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    // As one line without marks that cannot be seen, which copied texts have; and without the breaks of a wrapped address.
    private static (string Line, string Joined) Clean(string text)
    {
        var line = new StringBuilder();
        var joined = new StringBuilder();
        ReadOnlySpan<char> start = text.AsSpan().Trim();
        // An address that is cut here is still longer than any that is taken.
        foreach (Rune rune in start[..Math.Min(start.Length, 2 * KeptText.MaxAddress)].EnumerateRunes())
        {
            if (rune.Value is '\r' or '\n' or '\t')
            {
                if (line.Length > 0 && line[^1] != ' ')
                    line.Append(' ');
            }
            else if (
                rune.Value is 0x200C or 0x200D
                || Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format)
            )
            {
                line.Append(rune);
                joined.Append(rune);
            }
        }
        return (line.ToString().Trim(), joined.ToString().Trim());
    }
}
