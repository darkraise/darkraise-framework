using System.Globalization;
using System.Text;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>Makes the name a page gives a file one that is safe to suggest on every system.</summary>
internal static class DownloadName
{
    internal const int MaxLength = 120;

    // The most of the name's end that is kept as its extension when the name is cut.
    private const int MaxExtension = 16;

    // A dialog on Windows expands %NAME%; the others name a folder, a drive, a stream, a pattern or a redirection.
    private const string Reserved = "/\\:*?\"<>|%";

    // The extensions that make Windows' shell read a file as a shortcut, a theme or a folder of another kind: some reach the
    // network, for an icon alone, without being opened.
    private static readonly HashSet<string> ShellExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".appref-ms",
        ".deskthemepack",
        ".library-ms",
        ".lnk",
        ".local",
        ".scf",
        ".search-ms",
        ".searchconnector-ms",
        ".settingcontent-ms",
        ".theme",
        ".themepack",
        ".url",
        ".website",
    };

    // The files that tell Windows how to show or start the folder or drive they are in.
    private static readonly HashSet<string> FolderFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "autorun.inf",
        "desktop.ini",
        "thumbs.db",
    };

    /// <summary>Names the file a server's answer gives, as Chrome does: the server's word, else the link's, else the address.</summary>
    /// <param name="disposition">The <c>Content-Disposition</c> header, or null.</param>
    /// <param name="linkName">What a <c>download</c> attribute says, or null.</param>
    /// <param name="address">The address that answered.</param>
    /// <param name="mediaType">The media type, or null.</param>
    internal static string OfAnswer(string? disposition, string? linkName, string address, string? mediaType)
    {
        string name = NameIn(disposition) ?? "";
        if (name.Length == 0)
            name = linkName ?? "";
        if (name.Length == 0 && WebAddress.Parse(address, null) is { } from)
            name = Uri.UnescapeDataString(from.Path[(from.Path.LastIndexOf('/') + 1)..]);
        return Safe(name, mediaType ?? "");
    }

    // RFC 6266: filename*, which names its encoding, before filename. A folder in the name is not the server's to choose.
    private static string? NameIn(string? disposition)
    {
        string? plain = null;
        string? extended = null;
        int at = disposition?.IndexOf(';') ?? -1;
        while (at >= 0 && at < disposition!.Length)
        {
            int start = at + 1;
            bool isQuoted = false;
            for (at = start; at < disposition.Length && (isQuoted || disposition[at] != ';'); at++)
                if (disposition[at] == '\\' && isQuoted)
                    at++;
                else if (disposition[at] == '"')
                    isQuoted = !isQuoted;
            string part = disposition[start..Math.Min(at, disposition.Length)];
            int equals = part.IndexOf('=');
            if (equals < 0)
                continue;
            string value = part[(equals + 1)..].Trim();
            switch (part[..equals].Trim().ToLowerInvariant())
            {
                case "filename":
                    plain ??= Unquoted(value);
                    break;
                case "filename*" when value.Split('\'', 3) is [var charset, _, var text]:
                    if (charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase))
                        extended ??= Uri.UnescapeDataString(text);
                    break;
            }
        }
        string? name = extended ?? plain;
        return name?[(name.LastIndexOfAny(['/', '\\']) + 1)..];
    }

    // Servers that know no filename* percent-encode the plain name, or write it in UTF-8, whose bytes a header holds one by one.
    private static string Unquoted(string value)
    {
        if (value is ['"', .. var inner])
        {
            var text = new StringBuilder();
            for (int i = 0; i < inner.Length && inner[i] != '"'; i++)
                text.Append(inner[i] == '\\' && i + 1 < inner.Length ? inner[++i] : inner[i]);
            value = text.ToString();
        }
        if (value.Any(c => c > 0x7F) && value.All(c => c <= 0xFF))
        {
            string decoded = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(value));
            value = decoded.Contains('\uFFFD') ? value : decoded;
        }
        return Uri.UnescapeDataString(value);
    }

    internal static string Safe(string name, string mediaType)
    {
        string safe = Fitted(Cleaned(name));
        if (safe.Length == 0)
            return "download" + ExtensionOf(mediaType);
        int dot = safe.IndexOf('.');
        string stem = (dot < 0 ? safe : safe[..dot]).TrimEnd();
        if (IsDevice(stem) || FolderFiles.Contains(safe))
            safe = Fitted("_" + safe);
        string extension = Path.GetExtension(safe);
        return ShellExtensions.Contains(extension) || extension.StartsWith(".{", StringComparison.Ordinal)
            ? Fitted(safe[..Math.Min(safe.Length, MaxLength - ".download".Length)] + ".download")
            : safe;
    }

    // Any run of white space becomes one space, so that none hides the name's end.
    private static string Cleaned(string name)
    {
        // More than fits is cut later; what a name of megabytes has in its middle is not looked at.
        if (name.Length > 4096)
            name = string.Concat(name.AsSpan(0, 2048), name.AsSpan(name.Length - 2048));
        var text = new StringBuilder(name.Length);
        foreach (Rune rune in name.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                if (text.Length > 0 && text[^1] != ' ')
                    text.Append(' ');
                continue;
            }
            // Format characters turn or hide text; the two joiners shape Arabic, Indic scripts and emoji.
            if (
                Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                    && rune.Value is not (0x200C or 0x200D)
                || rune == Rune.ReplacementChar
            )
                continue;
            if (rune.IsAscii && Reserved.Contains((char)rune.Value))
                text.Append('_');
            else
                text.Append(rune);
        }
        return Trimmed(text.ToString());
    }

    // The joiners at an end join nothing, and would hide a dot or a space there.
    private static string Trimmed(string name) => name.Trim('.', ' ', '\u200C', '\u200D');

    private static string Fitted(string name)
    {
        if (name.Length <= MaxLength)
            return name;
        int dot = name.LastIndexOf('.');
        string extension = dot > 0 && name.Length - dot <= MaxExtension ? name[dot..] : "";
        int length = MaxLength - extension.Length;
        if (char.IsHighSurrogate(name[length - 1]))
            length--;
        return Trimmed(name[..length]) is { Length: > 0 } stem ? stem + extension : Trimmed(extension);
    }

    private static bool IsDevice(string stem) =>
        LocalResourceLoader.IsDeviceName(stem)
        || stem.Equals("CLOCK$", StringComparison.OrdinalIgnoreCase)
        || stem.Equals("COM0", StringComparison.OrdinalIgnoreCase)
        || stem.Equals("LPT0", StringComparison.OrdinalIgnoreCase);

    // For a file the page gave no name.
    private static string ExtensionOf(string mediaType) =>
        mediaType.Split(';')[0].Trim().ToLowerInvariant() switch
        {
            "text/plain" => ".txt",
            "text/csv" => ".csv",
            "text/html" => ".html",
            "text/css" => ".css",
            "text/markdown" => ".md",
            "application/json" => ".json",
            "application/xml" or "text/xml" => ".xml",
            "application/pdf" => ".pdf",
            "application/zip" => ".zip",
            "image/svg+xml" => ".svg",
            "image/png" => ".png",
            "image/jpeg" => ".jpg",
            "image/gif" => ".gif",
            "image/webp" => ".webp",
            _ => "",
        };
}
