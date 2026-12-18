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
        private readonly Dictionary<FontHandle, WebTextFont> _fonts = [];
        private readonly Lock _lock = new();

        public FontHandle ResolveFont(FontQuery query)
        {
            FontHandle handle = inner.ResolveFont(query);
            string family = query.Families.Count > 0 ? WindowsFamily(query.Families[0]) : DefaultFamily;
            lock (_lock)
                _fonts[handle] = new WebTextFont(family, query.Size, (int)query.Weight, query.Slant != FontSlant.Normal);
            return handle;
        }

        public FontLineMetrics GetMetrics(FontHandle font) => inner.GetMetrics(font);

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
            inner.MeasureRun(font, text, caretOffsets, out metrics);

        public WebTextFont FontOf(FontHandle font)
        {
            lock (_lock)
                return _fonts.TryGetValue(font, out WebTextFont found) ? found : new WebTextFont(DefaultFamily, 16, 400, false);
        }
    }
}
