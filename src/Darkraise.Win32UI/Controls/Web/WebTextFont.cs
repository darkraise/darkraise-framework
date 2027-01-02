using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls.Web;

// The font a page's run of text is drawn in: what IShapedTextContext.Shape takes. Stretch is DirectWrite's, 1 (the
// narrowest) to 9, or 0 for the normal one.
internal readonly record struct WebTextFont(string Family, float Size, int Weight, bool Italic, int Stretch = 0)
{
    // As the drawing contexts read it (FontStyleBits).
    internal int FontStyle => (Math.Clamp(Weight, 100, 999) << 16) | FontStyleBits.PageText | (Stretch << 8) | (Italic ? 2 : 0);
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

    // The family a CSS family name asks for on Windows: a generic family's default font, any other name unchanged. Null for
    // the names that have a font on a Mac alone, or nowhere: Chrome goes on to the next family.
    internal static string? WindowsFamily(string family) =>
        family switch
        {
            "serif" => "Times New Roman",
            "sans-serif" => "Arial",
            "monospace" => "Consolas",
            "cursive" => "Comic Sans MS",
            "fantasy" => "Impact",
            "system-ui" => "Segoe UI",
            "math" => "Cambria Math",
            "ui-serif" or "ui-sans-serif" or "ui-monospace" or "ui-rounded" or "emoji" => null,
            "-apple-system" or "BlinkMacSystemFont" => null,
            _ => family,
        };

    // A measurer that draws: itself when it already says its fonts, else one that keeps each query it resolved and
    // draws a handle in the first family of the query that Windows can have. Pass the result to the page too, so every
    // handle goes through it.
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
            string family = query.Families.Select(WindowsFamily).FirstOrDefault(name => name is not null) ?? DefaultFamily;
            var font = new WebTextFont(family, query.Size, (int)query.Weight, query.Slant != FontSlant.Normal);
            (FontHandle, WebTextFont) key = (inner.ResolveFont(query), font);
            lock (_lock)
                return Keep(key);
        }

        private FontHandle Keep((FontHandle, WebTextFont) key)
        {
            if (!_handles.TryGetValue(key, out FontHandle handle))
            {
                _handles[key] = handle = new FontHandle(_fonts.Count);
                _fonts.Add(key);
            }
            return handle;
        }

        public FontLineMetrics GetMetrics(FontHandle font) => inner.GetMetrics(Entry(font).Inner);

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
            inner.MeasureRun(Entry(font).Inner, text, caretOffsets, out metrics);

        public void MeasureRun(
            FontHandle font,
            ReadOnlySpan<char> text,
            TextRunContext? context,
            Span<float> caretOffsets,
            out FontLineMetrics metrics
        ) => inner.MeasureRun(Entry(font).Inner, text, context, caretOffsets, out metrics);

        public bool TryWriteOutline(FontHandle font, string text, IReadOnlyList<float> advances, IGlyphOutlineSink sink) =>
            inner.TryWriteOutline(Entry(font).Inner, text, advances, sink);

        public bool TryWriteOutline(
            FontHandle font,
            string text,
            TextRunContext? context,
            IReadOnlyList<float> advances,
            IGlyphOutlineSink sink
        ) => inner.TryWriteOutline(Entry(font).Inner, text, context, advances, sink);

        public bool HasCharacter(string family, int codePoint) => inner.HasCharacter(family, codePoint);

        // The name is a family's for the drawing, as it is for a handle of a query.
        public FontHandle? ResolveInstalled(string name, float size)
        {
            if (inner.ResolveInstalled(name, size) is not { } resolved)
                return null;
            (FontHandle, WebTextFont) key = (resolved, new WebTextFont(name, size, 400, false));
            lock (_lock)
                return Keep(key);
        }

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
