using Darkraise.Imaging.Testing;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Tests;

// The families Chromium takes on Windows for a page's names, from its alternate_font_family.h, font_family.cc and
// win/font_cache_skia_win.cc.
public sealed class WebFontNamesTests
{
    // The families of a Windows font collection these cases ask for: single faces such as "Arial Black" are not families.
    private static readonly HashSet<string> Installed = new(StringComparer.OrdinalIgnoreCase)
    {
        "Arial",
        "Courier New",
        "Franklin Gothic",
        "Microsoft Sans Serif",
        "Segoe UI",
        "Times New Roman",
        "Yu Gothic Medium",
    };

    [Theory]
    [InlineData("Arial", "Arial", null, 0)]
    [InlineData("Courier", "Courier New", null, 0)]
    [InlineData("helvetica", "Arial", null, 0)]
    [InlineData("Times", "Times New Roman", null, 0)]
    [InlineData("MS Sans Serif", "Microsoft Sans Serif", null, 0)]
    [InlineData("MS Serif", "Times New Roman", null, 0)]
    [InlineData("Arial Black", "Arial", 900, 0)]
    [InlineData("Segoe UI Semibold", "Segoe UI", 600, 0)]
    [InlineData("Segoe UI Light", "Segoe UI", 300, 0)]
    [InlineData("segoe ui ultralight", "segoe ui", 200, 0)]
    [InlineData("Franklin Gothic Medium", "Franklin Gothic", 500, 0)]
    [InlineData("Yu Gothic Medium", "Yu Gothic Medium", null, 0)]
    [InlineData("Arial Narrow", "Arial", null, 3)]
    [InlineData("Segoe UI SemiCondensed", "Segoe UI", null, 4)]
    [InlineData("Segoe UI ExtraExpanded", "Segoe UI", null, 8)]
    public void A_name_leads_to_the_installed_family_that_holds_its_face(string name, string family, int? weight, int stretch) =>
        Assert.Equal(new WebFontFace(family, weight, stretch), WebFontNames.Find(name, Installed.Contains));

    [Theory]
    [InlineData("Georgia")]
    [InlineData("Georgia Black")]
    [InlineData("Segoe UI Semibold Condensed")]
    [InlineData("ArialBlack")]
    [InlineData("Black")]
    public void A_name_no_installed_family_answers_to_is_passed_over(string name) =>
        Assert.Null(WebFontNames.Find(name, Installed.Contains));

    // A font manager can have installed Adobe's own Times or Courier.
    [Theory]
    [InlineData("Times", "Times New Roman")]
    [InlineData("Courier", "Courier New")]
    [InlineData("MS Serif", "Times New Roman")]
    [InlineData("MS Sans Serif", "Microsoft Sans Serif")]
    public void A_bitmap_fonts_name_leads_to_its_successor_even_where_a_font_has_the_name(string name, string family) =>
        Assert.Equal(new WebFontFace(family), WebFontNames.Find(name, font => font == name || font == family));

    [Theory]
    [InlineData("Arial", "Helvetica")]
    [InlineData("Helvetica", "Arial")]
    [InlineData("Times New Roman", "Times")]
    public void Any_other_name_leads_to_its_own_font_before_its_alias(string name, string alias) =>
        Assert.Equal(new WebFontFace(name), WebFontNames.Find(name, font => font == name || font == alias));

    [Fact]
    public void A_font_the_application_registered_keeps_its_name() =>
        Assert.Equal(new WebFontFace("Times"), WebFontNames.Find("Times", _ => true, font => font == "Times"));

    // Chrome emboldens a face that is not bold itself where the page asks for bold text.
    [Theory]
    [InlineData(300, 700, 700)]
    [InlineData(300, 600, 600)]
    [InlineData(300, 500, 300)]
    [InlineData(300, 400, 300)]
    [InlineData(900, 700, 900)]
    [InlineData(900, 400, 900)]
    [InlineData(null, 700, 700)]
    [InlineData(null, 400, 400)]
    public void A_light_faces_name_does_not_make_bold_text_light(int? own, int asked, int weight) =>
        Assert.Equal(weight, new WebFontFace("Segoe UI", own).WeightFor(asked));

    // Two names can be each other's alias.
    [Fact]
    public void An_alias_is_used_only_where_it_is_installed() =>
        Assert.Null(WebFontNames.Find("Arial", name => name == "Georgia"));

    [Theory]
    [InlineData("ui-serif", "Georgia", "Georgia")]
    [InlineData("ui-monospace", "Cascadia Mono", "Cascadia Mono")]
    [InlineData("ui-sans-serif", "sans-serif", "Arial")]
    [InlineData("ui-rounded", "Verdana", "Verdana")]
    [InlineData("-apple-system", "BlinkMacSystemFont", "Times New Roman")]
    [InlineData("emoji", "monospace", "Consolas")]
    [InlineData("system-ui", "Verdana", "Segoe UI")]
    [InlineData("WebBox", "Verdana", "WebBox")]
    public void Names_that_have_no_font_on_Windows_are_passed_over(string first, string second, string family)
    {
        FontFace box = FontFile.Load(File.ReadAllBytes(VerificationAssets.Path("webview/WebBox.ttf"))).Faces[0];
        IWebTextMeasurer measurer = WebTextMeasurers.Wrap(new FontFileTextMeasurer(box));

        WebTextFont font = measurer.FontOf(measurer.ResolveFont(new FontQuery([first, second], 16)));

        Assert.Equal(family, font.Family);
    }

    // The methods with a context have default bodies, so that nothing else says when one is not passed on.
    [Fact]
    public void A_context_reaches_the_measurer_within()
    {
        var inner = new ContextMeasurer();
        ITextMeasurer measurer = WebTextMeasurers.Wrap(inner);
        FontHandle font = measurer.ResolveFont(new FontQuery(["Verdana"], 16));
        var context = new TextRunContext { IsRightToLeft = true };

        measurer.MeasureRun(font, "a", context, new float[2], out _);
        Assert.True(measurer.TryWriteOutline(font, "a", context, [1], null!));

        Assert.Equal([context, context], inner.Contexts);
        Assert.True(measurer.ShapesVertically);
    }

    private sealed class ContextMeasurer : ITextMeasurer
    {
        internal List<TextRunContext?> Contexts { get; } = [];

        public bool ShapesVertically => true;

        public FontHandle ResolveFont(FontQuery query) => default;

        public FontLineMetrics GetMetrics(FontHandle font) => default;

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
            metrics = default;

        public void MeasureRun(
            FontHandle font,
            ReadOnlySpan<char> text,
            TextRunContext? context,
            Span<float> caretOffsets,
            out FontLineMetrics metrics
        )
        {
            Contexts.Add(context);
            metrics = default;
        }

        public bool TryWriteOutline(
            FontHandle font,
            string text,
            TextRunContext? context,
            IReadOnlyList<float> advances,
            IGlyphOutlineSink sink
        )
        {
            Contexts.Add(context);
            return true;
        }
    }

    // The weight stays in the bits every drawing context reads it from.
    [Theory]
    [InlineData(0, 0x02BC1002, 5)]
    [InlineData(3, 0x02BC1302, 3)]
    [InlineData(9, 0x02BC1902, 9)]
    public void The_style_bits_carry_the_stretch(int stretch, int style, int native)
    {
        Assert.Equal(style, new WebTextFont("Arial", 16, 700, Italic: true, stretch).FontStyle);
        Assert.Equal(native, DirectWriteShaper.StretchOf(style));
    }
}
