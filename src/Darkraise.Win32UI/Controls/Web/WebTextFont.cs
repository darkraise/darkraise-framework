using Darkraise.Layout.Text;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls.Web;

// The font a page's run of text is drawn in: what IShapedTextContext.Shape takes.
internal readonly record struct WebTextFont(string Family, float Size, int Weight, bool Italic)
{
    // Bits 16 and up carry the DirectWrite weight (100-999), bit 1 italic, as the drawing contexts read them.
    internal int FontStyle => (Math.Clamp(Weight, 100, 999) << 16) | (Italic ? 2 : 0);
}

// A text measurer that also says which font draws each handle it gave out, so the painter draws text in the font
// layout measured it in.
internal interface IWebTextMeasurer : ITextMeasurer
{
    WebTextFont FontOf(FontHandle font);
}

[ThemeExempt(
    "A web page draws its own CSS colours, fonts and sizes and Chromium's form-control look, as a browser does, whatever the app theme."
)]
internal static class WebTextMeasurers
{
    // Chrome's default fonts on Windows for the CSS generic families; the standard font is Times New Roman.
    internal const string DefaultFamily = "Times New Roman";

    // The family a CSS family name asks for on Windows: a generic family's default font, any other name unchanged.
    internal static string WindowsFamily(string family) =>
        family switch
        {
            "serif" or "ui-serif" => "Times New Roman",
            "sans-serif" => "Arial",
            "monospace" or "ui-monospace" => "Consolas",
            "cursive" => "Comic Sans MS",
            "fantasy" => "Impact",
            "system-ui" or "ui-sans-serif" or "-apple-system" or "BlinkMacSystemFont" => "Segoe UI",
            "ui-rounded" => "Segoe UI",
            "math" => "Cambria Math",
            "emoji" => "Segoe UI Emoji",
            _ => family,
        };

    // A measurer that draws: itself when it already says its fonts, else one that keeps each query it resolved and
    // draws a handle in the query's first family. Pass the result to the page too, so every handle goes through it.
    internal static IWebTextMeasurer Wrap(ITextMeasurer measurer)
    {
        ArgumentNullException.ThrowIfNull(measurer);
        return measurer as IWebTextMeasurer ?? new QueryFonts(measurer);
    }

    [ThemeExempt(
        "A web page draws its own CSS colours, fonts and sizes and Chromium's form-control look, as a browser does, whatever the app theme."
    )]
    private sealed class QueryFonts(ITextMeasurer inner) : IWebTextMeasurer
    {
        // Its own handles: a measurer may give one handle to fonts that measure alike, such as two weights of a face.
        private readonly List<(FontHandle Inner, WebTextFont Font)> _fonts = [];
        private readonly Dictionary<(FontHandle Inner, WebTextFont Font), FontHandle> _handles = [];
        private readonly Lock _lock = new();

        public FontHandle ResolveFont(FontQuery query)
        {
            string family = query.Families.Count > 0 ? WindowsFamily(query.Families[0]) : DefaultFamily;
            var font = new WebTextFont(family, query.Size, (int)query.Weight, query.Slant != FontSlant.Normal);
            (FontHandle, WebTextFont) key = (inner.ResolveFont(query), font);
            lock (_lock)
            {
                if (!_handles.TryGetValue(key, out FontHandle handle))
                {
                    _handles[key] = handle = new FontHandle(_fonts.Count);
                    _fonts.Add(key);
                }
                return handle;
            }
        }

        public FontLineMetrics GetMetrics(FontHandle font) => inner.GetMetrics(Entry(font).Inner);

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
            inner.MeasureRun(Entry(font).Inner, text, caretOffsets, out metrics);

        public WebTextFont FontOf(FontHandle font) => Entry(font).Font;

        private (FontHandle Inner, WebTextFont Font) Entry(FontHandle font)
        {
            lock (_lock)
                return font.Value >= 0 && font.Value < _fonts.Count
                    ? _fonts[font.Value]
                    : throw new ArgumentException("The handle is not one this measurer returned.", nameof(font));
        }
    }
}
