using System.Globalization;
using System.Text;
using Darkraise.Css;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Web;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>page-font</c> target: the input is the font file of a web page, which comes with it as a <c>data:</c> address and is
/// read, matched, shaped and measured under the limits of pages. The page sets a fixed string, samples of several scripts and
/// the input's last 64 bytes as text, in plain, made bold and slanted, varied and spaced looks. Then each run is asked for what
/// a painter asks: its glyphs, their outlines, a few of them in their colours and the run's shadow.
/// </summary>
/// <remarks>
/// A page shows its text in another font when one cannot be used, so no exception is expected. The reader's own faults, which
/// the page catches and reports, fail a run too, and so does a glyph, an outline or a picture that is no number or too large.
/// </remarks>
public static class PageFontTarget
{
    /// <summary>A larger file returns before the page is made.</summary>
    public const int MaxFileBytes = 1_048_576;

    private const int TailBytes = 64;

    // What a run draws as pixels.
    private const int MostPictures = 8;
    private const int MostPicturePixels = 2_200_000;

    private const string Samples =
        "ABCxyz fi ffl 0123 &amp;@ \u00C5\u0301 \u0628\u0628\u06D2 \u05E9\u05BC\u05C1 \u0915\u094D\u0937\u093F \u0E01\u0E33 \uD55C \U0001F600\uFE0F";

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "page-font",
            ["Darkraise.Web.Fonts", "Darkraise.Graphics.Text", .. FontRun.Prefixes, .. TextRun.Prefixes],
            [
                .. TextRun.Sources("PageFontTarget.cs"),
                "src/Darkraise/Graphics/Text",
                "src/Darkraise/Layout/Text/PageTextFont.cs",
                "src/Darkraise/Web/Fonts",
            ],
            FontRun.Budgets,
            "page-font.dict",
            false,
            Run,
            _ => false
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is 0 or > MaxFileBytes)
            return;
        context.MarkIdentifyDone();
        Draw(input.Span, context.CancellationToken);
    }

    /// <summary>Sets and draws the page of <paramref name="input"/>, and gives how many glyphs came from it.</summary>
    public static int Draw(ReadOnlySpan<byte> input, CancellationToken cancellationToken)
    {
        string markup = Markup(input);
        // The clock of the page goes on with its work, so that what a page may take ends here too.
        var host = new ManualWebHost { AdvancePerCheck = TimeSpan.FromMilliseconds(2) };
        using WebPage page = WebPage.Create(
            new WebPageOptions
            {
                TextMeasurer = PlainMeasurer.Instance,
                Media = new CssMedia { ViewportWidth = 800, ViewportHeight = 600 },
            },
            host
        );
        Task<WebLoadResult> load = page.LoadHtml(markup, AppContext.BaseDirectory);
        for (int i = 0; i < 4; i++)
        {
            host.RunUntilIdle();
            page.Update();
        }

        TextRun.Promise(load.IsCompletedSuccessfully && load.Result.IsLoaded, "The page did not load.");
        foreach (PageReportItem item in page.Report.Items)
            TextRun.Promise(
                !item.Message.Contains("The font is damaged.", StringComparison.Ordinal),
                "Reading the font ended with a fault of the reader."
            );

        int glyphs = 0;
        int pictures = 0;
        foreach (TextRunItem run in page.Frame?.Items.OfType<TextRunItem>() ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (float advance in run.Advances)
                TextRun.Promise(float.IsFinite(advance), "An advance is no number.");
            if (run.PageFont is { } font)
                glyphs += Paint(run, font, ref pictures);
        }

        return glyphs;
    }

    private static int Paint(TextRunItem run, PageTextFont font, ref int pictures)
    {
        IReadOnlyList<PageGlyph> glyphs = font.Place(run.Text, run.Advances);
        var points = new Points();
        foreach (PageGlyph glyph in glyphs)
        {
            TextRun.Promise(float.IsFinite(glyph.X) && float.IsFinite(glyph.Y), "A glyph is at no number.");
            font.WriteGlyph(glyph.Glyph, points);
            if (font.IsPicture(glyph.Glyph) && pictures++ < MostPictures)
                Check(font.DrawGlyph(glyph.Glyph, 1, run.Color));
        }

        if (pictures++ < MostPictures)
            Check(font.DrawShadow(glyphs, 1, new DisplayColor(0, 0, 0, 1), 2));
        return glyphs.Count;
    }

    private static void Check(PageTextPicture? drawn)
    {
        if (drawn is not { } picture)
            return;
        TextRun.Promise(picture.Pixels.Length == 4 * picture.Width * picture.Height, "A picture has other pixels than it says.");
        TextRun.Promise(picture.Pixels.Length <= 4 * MostPicturePixels, "A picture is larger than it may be.");
        DisplayRect at = picture.Bounds;
        TextRun.Promise(
            float.IsFinite(at.X + at.Y) && at.Width > 0 && at.Height > 0 && float.IsFinite(at.Right + at.Bottom),
            "A picture is nowhere."
        );
    }

    private static string Markup(ReadOnlySpan<byte> font)
    {
        var tail = new StringBuilder();
        ReadOnlySpan<byte> last = font[Math.Max(0, font.Length - TailBytes)..];
        for (int i = 0; i + 1 < last.Length; i += 2)
        {
            int unit = last[i] << 8 | last[i + 1];
            if (unit >= ' ' && !char.IsSurrogate((char)unit))
                tail.Append(CultureInfo.InvariantCulture, $"&#{unit};");
        }
        return $$"""
            <!doctype html><style>
            @font-face{font-family:X;src:url(data:font/ttf;base64,{{Convert.ToBase64String(font)}})}
            body{margin:0;font:16px X} p{margin:0}
            .b{font-weight:800;font-style:italic;font-size:40px}
            .v{font-variation-settings:'wght' 650,'wdth' 80,'opsz' 9;font-feature-settings:'smcp','liga' 0,'kern' 0}
            .s{letter-spacing:1.5px;word-spacing:-3px;font-size:9px;text-decoration:underline}
            </style><p>{{Samples}}<p class=b>{{Samples}}<p class=v>{{Samples}}<p class=s>{{Samples}}<p>{{tail}}
            """;
    }

    private sealed class Points : IGlyphOutlineSink
    {
        public void MoveTo(float x, float y) => Check(x + y);

        public void LineTo(float x, float y) => Check(x + y);

        public void QuadraticTo(float controlX, float controlY, float x, float y) => Check(controlX + controlY + x + y);

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
            Check(control1X + control1Y + control2X + control2Y + x + y);

        public void Close() { }

        private static void Check(float sum) => TextRun.Promise(float.IsFinite(sum), "An outline has a point at no number.");
    }

    // The host's font for what the page's lacks: half an em for each unit.
    private sealed class PlainMeasurer : ITextMeasurer
    {
        internal static readonly PlainMeasurer Instance = new();

        public FontHandle ResolveFont(FontQuery query) =>
            new(BitConverter.SingleToInt32Bits(float.IsFinite(query.Size) ? Math.Clamp(query.Size, 0, 10_000) : 16));

        public FontLineMetrics GetMetrics(FontHandle font)
        {
            float size = BitConverter.Int32BitsToSingle(font.Value);
            return new FontLineMetrics
            {
                Ascent = size * 0.8f,
                Descent = size * 0.2f,
                XHeight = size * 0.5f,
                ZeroAdvance = size * 0.5f,
            };
        }

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics)
        {
            metrics = GetMetrics(font);
            float advance = BitConverter.Int32BitsToSingle(font.Value) / 2;
            for (int i = 0; i <= text.Length; i++)
                caretOffsets[i] = i * advance;
        }
    }
}
