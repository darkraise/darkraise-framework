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

    internal static Encoding Of(HtmlElement form, Encoding document)
    {
        string accepted = form.GetAttributeValue("accept-charset") ?? "";
        foreach (string label in accepted.Split([' ', '\t', '\n', '\f', '\r', ','], StringSplitOptions.RemoveEmptyEntries))
            if (PageText.EncodingOf(label) is { } known && ByPage(PageOf(known)) is { } named)
                return named;
        return ByPage(PageOf(document)) ?? Encoding.UTF8;
    }

    // A host may give a document an encoding of .NET's that the web does not have. Nothing is sent in UTF-16 or UTF-32, nor
    // in what the standard refuses to read, which has no code page.
    private static int PageOf(Encoding encoding) =>
        encoding.CodePage switch
        {
            0 or 1200 or 1201 or 12000 or 12001 => Utf8,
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
