using System.Text;

namespace Darkraise.Web;

/// <summary>The text of a page's files. The encodings are the platform's, found by the names web servers and pages use.</summary>
internal static class PageText
{
    // Labels of the Encoding standard that name another encoding than the platform gives for them.
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["utf8"] = "utf-8",
        ["unicode-1-1-utf-8"] = "utf-8",
        ["utf-16"] = "utf-16le",
        ["ascii"] = "windows-1252",
        ["us-ascii"] = "windows-1252",
        ["iso-8859-1"] = "windows-1252",
        ["iso8859-1"] = "windows-1252",
        ["latin1"] = "windows-1252",
        ["iso-8859-9"] = "windows-1254",
        ["tis-620"] = "windows-874",
        ["iso-8859-11"] = "windows-874",
        ["gb2312"] = "gb18030",
        ["gbk"] = "gb18030",
        ["x-gbk"] = "gb18030",
        ["x-sjis"] = "shift_jis",
        ["sjis"] = "shift_jis",
        ["windows-31j"] = "shift_jis",
        ["euc-kr"] = "ks_c_5601-1987",
        ["big5-hkscs"] = "big5",
    };

    /// <summary>Finds an encoding by the name a server or a page gives it; null for one that is unknown.</summary>
    public static Encoding? EncodingOf(string? label)
    {
        if (label?.Trim() is not { Length: > 0 } name)
            return null;
        name = Labels.GetValueOrDefault(name, name);
        // No page may be read as this one: what its filters see is not what it shows.
        if (name.Equals("utf-7", StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Gets the name an encoding has in the Encoding standard, as <c>document.characterSet</c> tells it.</summary>
    public static string NameOf(Encoding encoding) =>
        encoding.WebName.ToLowerInvariant() switch
        {
            "utf-8" => "UTF-8",
            "utf-16" => "UTF-16LE",
            "utf-16be" => "UTF-16BE",
            "shift_jis" => "Shift_JIS",
            "big5" => "Big5",
            "gb18030" => "gb18030",
            "euc-jp" => "EUC-JP",
            "ks_c_5601-1987" or "euc-kr" => "EUC-KR",
            "koi8-r" => "KOI8-R",
            "koi8-u" => "KOI8-U",
            "macintosh" => "macintosh",
            var name => name.StartsWith("iso-", StringComparison.Ordinal) ? name.ToUpperInvariant() : name,
        };

    /// <summary>Gets the encoding a byte order mark names, or null, and the bytes it takes.</summary>
    public static (Encoding? Encoding, int Length) MarkOf(ReadOnlySpan<byte> bytes) =>
        bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => (Encoding.UTF8, 3),
            [0xFE, 0xFF, ..] => (Encoding.BigEndianUnicode, 2),
            [0xFF, 0xFE, ..] => (Encoding.Unicode, 2),
            _ => (null, 0),
        };

    /// <summary>Reads a text in an encoding, unless a byte order mark says another (@charset is not read).</summary>
    public static string Decode(ReadOnlySpan<byte> bytes, Encoding encoding)
    {
        (Encoding? marked, int length) = MarkOf(bytes);
        return (marked ?? encoding).GetString(bytes[length..]);
    }
}
