using System.Globalization;
using System.Text;
using System.Text.Unicode;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Web;

/// <summary>The text of a page's files, in the encodings that web servers and pages name.</summary>
internal static class PageText
{
    // Each encoding's name as the Encoding standard writes it, by its code page.
    private static readonly Dictionary<int, string> Names = new()
    {
        [866] = "IBM866",
        [874] = "windows-874",
        [932] = "Shift_JIS",
        [936] = "GBK",
        [949] = "EUC-KR",
        [950] = "Big5",
        [1200] = "UTF-16LE",
        [1201] = "UTF-16BE",
        [10000] = "macintosh",
        [10007] = "x-mac-cyrillic",
        [10017] = "x-mac-cyrillic",
        [20866] = "KOI8-R",
        [21866] = "KOI8-U",
        [38598] = "ISO-8859-8-I",
        [50220] = "ISO-2022-JP",
        [51932] = "EUC-JP",
        [54936] = "gb18030",
        [65001] = "UTF-8",
    };

    /// <summary>Finds an encoding by the name a server or a page gives it; null for one that is unknown.</summary>
    public static Encoding? EncodingOf(string? label) => Known(label, EncodingLabels.Find(label));

    /// <summary>Finds an encoding by the name that markup, read as ASCII, gives for itself.</summary>
    public static Encoding? EncodingInMarkup(string label) => Known(label, EncodingLabels.FindInMarkup(label));

    private static Encoding? Known(string? label, Encoding? found) =>
        found?.CodePage == GbkEncoding.Reader.CodePage
        && !label.AsSpan().Trim("\t\n\f\r ").Equals("gb18030", StringComparison.OrdinalIgnoreCase)
            ? GbkEncoding.Instance
            : found;

    /// <summary>Gets the name an encoding has in the Encoding standard, as <c>document.characterSet</c> tells it.</summary>
    public static string NameOf(Encoding encoding) =>
        Names.TryGetValue(encoding.CodePage, out string? name) ? name
        : encoding.CodePage is >= 1250 and <= 1258 ? string.Create(CultureInfo.InvariantCulture, $"windows-{encoding.CodePage}")
        : encoding.CodePage is > 28591 and <= 28606
            ? string.Create(CultureInfo.InvariantCulture, $"ISO-8859-{encoding.CodePage - 28590}")
        : encoding.WebName;

    /// <summary>
    /// Gets the encoding of a text that nothing names one for: UTF-8 when it is that, else the one of old pages.
    /// </summary>
    public static Encoding Guess(ReadOnlySpan<byte> bytes) =>
        Utf8.IsValid(bytes) ? Encoding.UTF8 : EncodingLabels.Find("windows-1252")!;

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

    // The standard reads GBK as gb18030 and writes it as what it was before that.
    private sealed class GbkEncoding() : Encoding(936)
    {
        internal static readonly Encoding Reader = EncodingLabels.Find("gb18030")!;
        internal static readonly GbkEncoding Instance = new();

        private static readonly Encoding Writer = CodePagesEncodingProvider.Instance.GetEncoding(936)!;

        public override string WebName => "gbk";

        public override int GetByteCount(char[] chars, int index, int count) => Writer.GetByteCount(chars, index, count);

        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) =>
            Writer.GetBytes(chars, charIndex, charCount, bytes, byteIndex);

        public override int GetCharCount(byte[] bytes, int index, int count) => Reader.GetCharCount(bytes, index, count);

        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) =>
            Reader.GetChars(bytes, byteIndex, byteCount, chars, charIndex);

        public override int GetMaxByteCount(int charCount) => Writer.GetMaxByteCount(charCount);

        public override int GetMaxCharCount(int byteCount) => Reader.GetMaxCharCount(byteCount);
    }
}
