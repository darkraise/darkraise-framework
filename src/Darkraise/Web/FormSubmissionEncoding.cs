using System.Globalization;
using System.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

/// <summary>
/// The encoding a form is sent in (HTML §4.10.22.5): the first that its <c>accept-charset</c> names, or the document's. A
/// character it has none for is sent as <c>&amp;#1234;</c>.
/// </summary>
internal static class FormSubmissionEncoding
{
    private const int Utf8 = 65001;

    // The labels of the Encoding standard that .NET does not know.
    private static readonly Dictionary<string, int> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["utf8"] = Utf8,
        ["unicode-1-1-utf-8"] = Utf8,
        ["x-gbk"] = 936,
        ["windows-949"] = 949,
        ["windows-31j"] = 932,
        ["x-euc-jp"] = 51932,
        ["cp1250"] = 1250,
        ["cp1251"] = 1251,
        ["cp1252"] = 1252,
        ["cp1253"] = 1253,
        ["cp1254"] = 1254,
        ["cp1255"] = 1255,
        ["cp1256"] = 1256,
        ["cp1257"] = 1257,
        ["cp1258"] = 1258,
        ["dos-874"] = 874,
        ["mac"] = 10000,
        ["x-mac-roman"] = 10000,
        ["x-mac-ukrainian"] = 10007,
    };

    // Each encoding's name as the Encoding standard writes it, by its code page.
    private static readonly Dictionary<int, string> Names = new()
    {
        [Utf8] = "UTF-8",
        [866] = "IBM866",
        [874] = "windows-874",
        [932] = "Shift_JIS",
        [936] = "GBK",
        [949] = "EUC-KR",
        [950] = "Big5",
        [10000] = "macintosh",
        [10007] = "x-mac-cyrillic",
        [20866] = "KOI8-R",
        [21866] = "KOI8-U",
        [38598] = "ISO-8859-8-I",
        [50220] = "ISO-2022-JP",
        [51932] = "EUC-JP",
        [54936] = "gb18030",
    };

    internal static Encoding Of(HtmlElement form, Encoding document)
    {
        string accepted = form.GetAttributeValue("accept-charset") ?? "";
        foreach (string label in accepted.Split([' ', '\t', '\n', '\f', '\r', ','], StringSplitOptions.RemoveEmptyEntries))
            if (Find(label) is { } named)
                return named;
        return ByPage(PageOf(document)) ?? Encoding.UTF8;
    }

    internal static string NameOf(Encoding encoding) =>
        Names.TryGetValue(encoding.CodePage, out string? name) ? name
        : encoding.CodePage is >= 1250 and <= 1258 ? string.Create(CultureInfo.InvariantCulture, $"windows-{encoding.CodePage}")
        : encoding.CodePage is > 28591 and <= 28605
            ? string.Create(CultureInfo.InvariantCulture, $"ISO-8859-{encoding.CodePage - 28590}")
        : encoding.WebName;

    private static Encoding? Find(string label)
    {
        if (Labels.TryGetValue(label, out int page))
            return ByPage(page);
        try
        {
            return (CodePagesEncodingProvider.Instance.GetEncoding(label) ?? Encoding.GetEncoding(label)) is { } known
                ? ByPage(PageOf(known))
                : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    // The Encoding standard reads one label as another where the second has all that the first has, and nothing is sent in
    // UTF-16 or UTF-32.
    private static int PageOf(Encoding encoding) =>
        encoding.CodePage switch
        {
            1200 or 1201 or 12000 or 12001 => Utf8,
            20127 or 28591 => 1252,
            28599 => 1254,
            28601 => 874,
            20936 or 51936 => 936,
            20949 or 51949 => 949,
            20932 => 51932,
            50221 or 50222 => 50220,
            int page => page,
        };

    private static Encoding? ByPage(int page) =>
        page == Utf8
            ? Encoding.UTF8
            : CodePagesEncodingProvider.Instance.GetEncoding(
                page,
                NumericReferences.Instance,
                DecoderFallback.ReplacementFallback
            );

    private sealed class NumericReferences : EncoderFallback
    {
        internal static readonly NumericReferences Instance = new();

        // &#1114111;
        public override int MaxCharCount => 10;

        public override EncoderFallbackBuffer CreateFallbackBuffer() => new Buffer();

        private sealed class Buffer : EncoderFallbackBuffer
        {
            private string _text = "";
            private int _next;

            public override int Remaining => _text.Length - _next;

            public override bool Fallback(char charUnknown, int index) =>
                Write(char.IsSurrogate(charUnknown) ? 0xFFFD : charUnknown);

            public override bool Fallback(char charUnknownHigh, char charUnknownLow, int index) =>
                Write(char.ConvertToUtf32(charUnknownHigh, charUnknownLow));

            public override char GetNextChar() => _next < _text.Length ? _text[_next++] : '\0';

            public override bool MovePrevious()
            {
                if (_next == 0)
                    return false;
                _next--;
                return true;
            }

            public override void Reset() => (_text, _next) = ("", 0);

            private bool Write(int character)
            {
                (_text, _next) = (string.Create(CultureInfo.InvariantCulture, $"&#{character};"), 0);
                return true;
            }
        }
    }
}
