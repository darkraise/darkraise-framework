using System.Globalization;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;
using SpecialCasing = Darkraise.Scripting.Runtime.SpecialCasing;

namespace Darkraise.Tests.Layout.Inline;

[Trait("Category", "Webview")]
public sealed class InlineLayoutTests
{
    private static LayoutBox BoxOf(DocumentLayout layout, HtmlElement element) =>
        Boxes(layout.Root!).First(b => ReferenceEquals(b.Element, element));

    private static IEnumerable<LayoutBox> Boxes(LayoutBox box) => box.Children.SelectMany(Boxes).Prepend(box);

    // The min-content width of text that cannot break holds its spaces; breakable text's ends before a space.
    [Theory]
    [InlineData("nowrap", 128)]
    [InlineData("normal", 32)]
    public void Min_content_widths_keep_the_spaces_of_unbreakable_text(string whiteSpace, float width)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='display:grid;grid-template-columns:min-content'><div id=d style='white-space:{whiteSpace}'>ab cd ef</div></div>"
        );
        Assert.Equal(width, layout.BorderBox(document.GetElementById("d")!)!.Value.Width);
    }

    [Theory]
    [InlineData("pre", 3)]
    [InlineData("pre-wrap", 3)]
    [InlineData("pre-line", 3)]
    [InlineData("normal", 1)]
    public void A_windows_line_ending_is_one_line_break(string whiteSpace, int lines)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div id=a style='font-size:10px;line-height:10px;white-space:{whiteSpace}'>a\r\nb\r\nc</div></body>"
        );
        Assert.Equal(lines * 10f, layout.BorderBox(document.GetElementById("a")!)!.Value.Height);
    }

    [Fact]
    public void Text_overflow_marks_the_first_character_past_the_ellipsis()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div id=d style='width:160px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis'>abcdefghijklmnop</div>"
        );
        LineBox line = Assert.Single(BoxOf(layout, document.GetElementById("d")!).Lines!);
        Assert.Equal(8, line.EllipsisAt);
        Assert.Equal(128, line.EllipsisX);
        Assert.Equal(256, line.ContentWidth);
    }

    [Fact]
    public void Line_clamp_ends_the_height_at_its_last_line_and_marks_its_end()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div id=d style='display:-webkit-box;-webkit-box-orient:vertical;-webkit-line-clamp:2;overflow:hidden;width:160px'>aaaa bbbb cccc dddd eeee ffff</div>"
        );
        LayoutBox box = BoxOf(layout, document.GetElementById("d")!);
        Assert.Equal(3, box.Lines!.Count);
        Assert.Equal(32, box.Height);
        Assert.Equal(-1, box.Lines[0].EllipsisAt);
        Assert.Equal(18, box.Lines[1].EllipsisAt);
        Assert.Equal(128, box.Lines[1].EllipsisX);
    }

    // What Chromium 159 shows of a line, as text@x, with characters and an ellipsis of 16 px: its room starts where the line
    // does, an inline block goes whole, and the first thing on the line stays.
    [Theory]
    [InlineData(Overflow + "display:inline-block;padding:0 20px", "aaaa", "aaaa@20")]
    [InlineData(Overflow + "width:100px;padding-left:40px;text-align:right", "aaaa", "aaaa@76")]
    [InlineData(Overflow + "width:100px;padding-left:40px;text-align:center", "aaaa", "aaaa@58")]
    [InlineData(Overflow + "width:100px;padding:0 30px", "aaaaaaaa", "aaaaa@30 \u2026@110")]
    [InlineData(Overflow + "width:100px;padding:0 30px;text-align:right", "aaaaaaaa", "aaaaa@30 \u2026@110")]
    [InlineData(Overflow + "width:160.25px", "aaaaaaaaaaaaaaaa", "aaaaaaaaa@0 \u2026@144")]
    [InlineData(Overflow + "width:170px;white-space:pre;tab-size:3", "a\taaaaaaaa", "a aaaaaa@0 \u2026@144")]
    [InlineData(Overflow + "width:20px", "aaa", "a@0 \u2026@16")]
    [InlineData(Overflow + "width:64px", "aaaa <br>a", "aaaa@0")]
    [InlineData(Overflow + "width:100px", "aaa<i style='width:40px'>b</i>aa", "aaa@0 \u2026@48")]
    [InlineData(Overflow + "width:100px", "<i style='width:95px'>b</i>aa", "b@0 \u2026@95")]
    [InlineData(Overflow + "width:100px", "<i style='width:20px;margin:0 8px'>b</i>aaaaa", "b@8 aa@36 \u2026@68")]
    [InlineData(Overflow + "width:100px", "a<i style='width:30px;margin-left:24px'>b</i>aaaaa", "a@0 \u2026@16")]
    [InlineData(Overflow + "width:100px", "aaa<b style='padding-left:60px'>aa</b>", "aaa@0 \u2026@48")]
    [InlineData(Overflow + "width:100px", "aaaa<b style='padding-right:50px'></b>", "aaaa@0 \u2026@64")]
    [InlineData(Clamp + "width:100px;padding-right:20px;text-align:right", "aa aaaaaa", "aa@68 \u2026@100")]
    [InlineData(Clamp + "width:100px;text-align:center", "aa aaaaaa", "aa@34 \u2026@66")]
    [InlineData(Clamp + "width:110px", "a <i style='width:20px'>b</i> a aaaaaa", "a @0 b@32  a@52 \u2026@84")]
    [InlineData(Clamp + "width:90px", "aaaa&shy;aaaa", "aaaa@0 \u2026@64")]
    [InlineData(Clamp + "width:100px", "aaaa&shy;aaaa", "aaaa\u200B@0 \u2010@64 \u2026@80")]
    [InlineData(Clamp + "width:200px", "aaa <br>aaa", "aaa@0 \u2026@48")]
    [InlineData(Clamp + "width:200px", "<br>aaa", "\u2026@0")]
    [InlineData(Clamp + "width:10px", "<br>aaa", "\u2026@0")]
    [InlineData(Clamp + "width:200px;text-align:center", "<br>aaa", "\u2026@100")]
    [InlineData(Clamp + "width:200px", "<i style='width:20px'></i><br>aaa", "\u2026@20")]
    [InlineData(Clamp + "width:200px", "<b style='padding-right:20px'>aaa</b><br>aaa", "aaa@0 \u2026@68")]
    [InlineData(Clamp + "width:200px", "<b style='padding-right:150px'>aaa</b><br>aaa", "aaa@0 \u2026@48")]
    public void An_ellipsis_follows_what_leaves_it_room(string style, string content, string shown)
    {
        (_, DocumentLayout layout) = WebUnitLayout.Load(
            $"<!doctype html><style>i {{ display: inline-block }}</style><body style='margin:0'><div style='{style}'>{content}</div>"
        );
        IEnumerable<TextRunItem> runs = layout.Paint().Items.OfType<TextRunItem>().Where(run => run.LineTop < 16);
        Assert.Equal(
            shown,
            string.Join(' ', runs.Select(run => string.Create(CultureInfo.InvariantCulture, $"{run.Text}@{run.X}")))
        );
    }

    private const string Overflow = "overflow:hidden;white-space:nowrap;text-overflow:ellipsis;";
    private const string Clamp = "overflow:hidden;display:-webkit-box;-webkit-box-orient:vertical;-webkit-line-clamp:1;";

    [Fact]
    public void Decorations_propagate_to_text_but_not_into_inline_blocks()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<div id=d style='text-decoration:underline'>a <span id=s style='text-decoration:line-through'>b</span> <span id=i style='display:inline-block'>c</span></div>"
        );
        LayoutBox div = BoxOf(layout, document.GetElementById("d")!);
        LayoutBox span = BoxOf(layout, document.GetElementById("s")!);
        LayoutBox block = BoxOf(layout, document.GetElementById("i")!);
        Assert.Equal([div.Style], div.Children[0].Decorations);
        Assert.Equal([div.Style, span.Style], span.Children[0].Decorations);
        Assert.Empty(block.Children[0].Decorations);
    }

    [Fact]
    public void Justified_lines_spread_their_spaces_but_the_last_line_does_not()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><p id=p style='width:160px;text-align:justify;margin:0'>aa bb cc dd ee ff</p>"
        );
        LayoutBox box = BoxOf(layout, document.GetElementById("p")!);
        Assert.Equal(2, box.Lines!.Count);
        Assert.Equal(160, box.Lines[0].ContentWidth);
        Assert.Equal(16, box.Lines[0].Expansion);
        Assert.Equal(0, box.Lines[1].Expansion);
    }

    // Each was quadratic, minutes at these sizes: a run of preserved spaces, and the inline boxes of one line.
    [Fact]
    public void A_long_run_of_preserved_spaces_lays_out()
    {
        const int Spaces = 1_000_000;
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div id=d style='white-space:pre-wrap'>a{new string(' ', Spaces)}b</div>"
        );
        LayoutBox box = BoxOf(layout, document.GetElementById("d")!);
        Assert.Equal(2, box.Lines!.Count);
        Assert.Equal(Spaces + 2, box.Inline!.Text.Length);
    }

    [Theory]
    [InlineData("baseline")]
    [InlineData("top")]
    [InlineData("bottom")]
    public void A_line_of_many_inline_boxes_lays_out(string align)
    {
        const int Spans = 100_000;
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<style>i {{ vertical-align: {align} }}</style><body style='margin:0'><div id=d style='white-space:nowrap'>{string.Concat(Enumerable.Repeat("<i>a</i>", Spans))}<b id=last>b</b></div>"
        );
        Assert.Single(BoxOf(layout, document.GetElementById("d")!).Lines!);
        Assert.Equal(Spans * 16f, layout.BorderBox(document.GetElementById("last")!)!.Value.X);
    }

    [Fact]
    public void Generated_boxes_are_flex_grid_and_table_containers()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<style>.b::before{content:'ab';display:grid;place-items:center;width:100px;height:50px}"
                + ".c::after{content:'';display:table;clear:both}</style>"
                + "<body style='margin:0'><div id=b class=b></div><div id=c class=c>x</div>"
        );
        LayoutBox badge = BoxOf(layout, document.GetElementById("b")!).Children[0];
        LayoutBox label = Assert.Single(badge.Children);
        Assert.Equal((34f, 17f, 32f), (label.X, label.Y, label.Width));
        Assert.Equal(16, BoxOf(layout, document.GetElementById("c")!).Height);
    }

    // A ::before or ::after has a box only where a rule that sets content matches it, through var() too.
    [Fact]
    public void Generated_content_needs_a_rule_that_sets_content()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<style>*::before,*::after{box-sizing:border-box} .v{--t:'ab'} .v::before{content:var(--t)} .n::after{color:red}</style>"
                + "<body style='margin:0'><div id=v class=v></div><div id=n class=n></div>"
        );
        LayoutBox generated = Assert.Single(BoxOf(layout, document.GetElementById("v")!).Children);
        Assert.Equal("ab", Assert.Single(generated.Children).Text);
        Assert.Empty(BoxOf(layout, document.GetElementById("n")!).Children);
    }

    // Chrome: the items at x 0 and 26 with their 10 px gap, the cells at 0 and 16.
    [Theory]
    [InlineData("display:flex;gap:10px", "", 26)]
    [InlineData("display:inline-table;border-spacing:0", "display:table-cell", 16)]
    public void White_space_between_items_and_table_parts_makes_no_box_whatever_white_space_is(
        string container,
        string item,
        float second
    )
    {
        foreach (string whiteSpace in new[] { "normal", "pre", "pre-wrap", "pre-line" })
        {
            (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
                $"<body style='margin:0'><div id=f style='{container};white-space:{whiteSpace}'>\n  <b style='{item}'>a</b>\n  <b id=b style='{item}'>b</b>\n</div>"
            );
            Assert.Equal(second, layout.BorderBox(document.GetElementById("b")!)!.Value.X);
            Assert.Equal(16, layout.BorderBox(document.GetElementById("f")!)!.Value.Height);
        }
    }

    // Chrome's height of a block holding text, an inline with these blocks, and text.
    [Theory]
    [InlineData("<div style='margin:20px 0'></div>", 52)]
    [InlineData("<div style='margin:20px 0'></div><div style='margin:30px 0'>x</div>", 108)]
    [InlineData("<div style='margin:-5px 0 10px'>x</div><div style='margin:-4px 0'>x</div>", 61)]
    public void Blocks_in_an_inline_collapse_their_margins_and_an_empty_ones_collapse_through_it(string blocks, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div id=c>t<span style='padding:0 5px'>{blocks}</span>u</div>"
        );
        Assert.Equal(height, layout.BorderBox(document.GetElementById("c")!)!.Value.Height);
    }

    // Measures as a shaper does: 16 px for each character and for the ligature "tt", all of it on the last unit.
    internal sealed class ShapingMeasurer : ITextMeasurer
    {
        private readonly FontFileTextMeasurer _inner = WebUnitLayout.Measurer();

        public FontHandle ResolveFont(FontQuery query) => _inner.ResolveFont(query);

        public FontLineMetrics GetMetrics(FontHandle font) => _inner.GetMetrics(font);

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics)
        {
            metrics = _inner.GetMetrics(font);
            float x = 0;
            for (int i = 0; i < text.Length; )
            {
                int length = text[i..].StartsWith("tt", StringComparison.Ordinal)
                    ? 2
                    : StringInfo.GetNextTextElementLength(text[i..]);
                caretOffsets.Slice(i, length).Fill(x);
                x += 16;
                i += length;
            }
            caretOffsets[text.Length] = x;
        }
    }

    private static LayoutBox Shaped(string text, string style)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div id=d style='{style}'>{text}</div>",
            measurer: new ShapingMeasurer()
        );
        return BoxOf(layout, document.GetElementById("d")!);
    }

    private static string LinesOf(LayoutBox box) =>
        string.Join('|', box.Lines!.Select(line => string.Concat(line.Fragments.Select(f => box.Inline!.Text[f.Start..f.End]))));

    // The lines are Chrome's, but for the ligature, which Chrome shapes again as two letters where a line ends in it.
    [Theory]
    [InlineData("abe\u0301cd", "overflow-wrap:anywhere;width:40px", "ab|e\u0301c|d")]
    [InlineData("abe\u0301cd", "overflow-wrap:break-word;width:40px", "ab|e\u0301c|d")]
    [InlineData("abe\u0301cd", "word-break:break-word;width:40px", "ab|e\u0301c|d")]
    [InlineData("abe\u0301cd", "word-break:break-all;width:40px", "ab|e\u0301c|d")]
    [InlineData("abe\u0301cd", "overflow-wrap:anywhere;width:10px", "a|b|e\u0301|c|d")]
    [InlineData("ab<b>e</b>\u0301cd", "overflow-wrap:anywhere;width:40px", "ab|e\u0301|cd")]
    [InlineData("ab\U0001F600cd", "word-break:break-all;width:40px", "ab|\U0001F600c|d")]
    [InlineData("a\U0001F469\u200D\U0001F4BBb", "overflow-wrap:anywhere;width:10px", "a|\U0001F469\u200D\U0001F4BB|b")]
    [InlineData("\U0001D400\U0001D401\U0001D402", "overflow-wrap:anywhere;width:40px", "\U0001D400\U0001D401|\U0001D402")]
    [InlineData("\U0001D400\U0001D401", "word-break:break-all;width:10px", "\U0001D400|\U0001D401")]
    [InlineData("\u304B\u3099\u304B\u3099\u304B\u3099", "width:40px", "\u304B\u3099\u304B\u3099|\u304B\u3099")]
    [InlineData("abttc", "overflow-wrap:anywhere;width:40px", "ab|ttc")]
    [InlineData("abttc", "word-break:break-all;width:40px", "ab|ttc")]
    [InlineData("abcd", "overflow-wrap:anywhere;white-space:nowrap;width:40px", "abcd")]
    [InlineData(
        "\u65E5\u672C\u8A9E\u3001\u4E2D\u56FD\u3002\u6F22\u5B57",
        "word-break:keep-all;width:1px",
        "\u65E5\u672C\u8A9E\u3001|\u4E2D\u56FD\u3002|\u6F22\u5B57"
    )]
    [InlineData("\uAC00\uB098\U0001F600\uB2E4\uB77C", "word-break:keep-all;width:1px", "\uAC00\uB098|\U0001F600|\uB2E4\uB77C")]
    [InlineData("\u3042\U00020BB7\u3044", "word-break:keep-all;width:1px", "\u3042|\U00020BB7|\u3044")]
    [InlineData("\u304B\u309A\u304D", "word-break:keep-all;width:1px", "\u304B\u309A\u304D")]
    [InlineData("\u300C\u5F15\u7528\u300D\u3067\u3059", "word-break:keep-all;width:1px", "\u300C\u5F15\u7528\u300D|\u3067\u3059")]
    [InlineData("\u30AB\u30FB\u30BF", "word-break:keep-all;width:1px", "\u30AB\u30FB|\u30BF")]
    public void A_line_ends_between_two_characters(string text, string style, string lines) =>
        Assert.Equal(lines, LinesOf(Shaped(text, style)));

    // Chrome's widths, less the 1/64 px it adds to a fragment.
    [Theory]
    [InlineData("abe\u0301cd", "overflow-wrap:anywhere", 16)]
    [InlineData("abe\u0301cd", "word-break:break-all", 16)]
    [InlineData("abe\u0301cd", "word-break:break-word", 16)]
    [InlineData("abe\u0301cd", "overflow-wrap:break-word", 80)]
    [InlineData("abe\u0301cd", "overflow-wrap:anywhere;white-space:nowrap", 80)]
    [InlineData("\u304B\u3099\u304B\u3099", "", 16)]
    public void A_character_is_the_least_width_of_breakable_text(string text, string style, float width) =>
        Assert.Equal(width, Shaped(text, $"width:min-content;{style}").Width);

    // A measurer that gives a mark a width of its own does not part it from its letter.
    [Fact]
    public void The_least_width_holds_every_unit_of_a_character()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<div id=d style='width:min-content;overflow-wrap:anywhere'>ae\u0301b</div>"
        );
        Assert.Equal(32, layout.BorderBox(document.GetElementById("d")!)!.Value.Width);
    }

    // Chrome adds 10 px for each of the two characters of every one of these texts.
    [Theory]
    [InlineData("ab")]
    [InlineData("e\u0301e\u0301")]
    [InlineData("\U0001F600\U0001F600")]
    [InlineData("\U0001F469\u200D\U0001F4BBa")]
    [InlineData("\U0001F44D\U0001F3FDa")]
    [InlineData("\U0001F1E9\U0001F1EAa")]
    [InlineData("1\uFE0F\u20E3a")]
    [InlineData("a\u200Cb")]
    public void Letter_spacing_follows_each_character_once(string text) =>
        Assert.Equal(52, Shaped(text, "letter-spacing:10px").PlacedAdvances!.Sum());

    // The measurer gives each of these a width of its own; Chrome spaces a and b alone.
    [Theory]
    [InlineData("a\u200Eb")]
    [InlineData("a\u202Cb")]
    [InlineData("a\u2060b")]
    [InlineData("a\uFEFFb")]
    public void No_letter_spacing_follows_what_only_directs_text(string text) =>
        Assert.Equal(48 + 20, Shaped(text, "letter-spacing:10px").PlacedAdvances!.Sum());

    // As many of the characters as Chrome spaces: none of a script whose letters join, but the space among them.
    [Theory]
    [InlineData("\u0633\u0644\u0627\u0645", 0)]
    [InlineData("\u0633\u064E\u0644 \u0627\u0645", 1)]
    [InlineData("\u0633\u0644\u060C 12.", 1)]
    [InlineData("\u0663\u0664", 0)]
    [InlineData("\u0633\u0644ab", 2)]
    [InlineData("\u0710\u0712\u0713", 0)]
    [InlineData("\u07CA\u07CB\u07CC", 0)]
    [InlineData("\u0840\u0841\u0842", 0)]
    [InlineData("\U00010D00\U00010D01\U00010D02", 0)]
    [InlineData("\U0001E900\U0001E901\U0001E902", 3)]
    [InlineData("\u05D0\u05D1\u05D2", 3)]
    [InlineData("\u0780\u07A6\u0781\u07A6", 2)]
    public void Letter_spacing_keeps_letters_that_join_together(string text, int spaced) =>
        Assert.Equal(
            8 * spaced,
            Shaped(text, "letter-spacing:8px").PlacedAdvances!.Sum() - Shaped(text, "").PlacedAdvances!.Sum()
        );

    // Chrome takes the percentage from the size of the text's own font, here 16 px, not from that of the block it is set on.
    [Theory]
    [InlineData("letter-spacing:50%", 5 * 8)]
    [InlineData("word-spacing:50%", 8)]
    public void A_percentage_of_spacing_is_one_of_the_font_size(string style, float added)
    {
        float Width(string set)
        {
            (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
                $"<div style='font-size:32px;{set}'><span id=s style='font-size:16px'>ab cd</span></div>"
            );
            return BoxOf(layout, document.GetElementById("s")!).Fragments!.Sum(part => part.Width);
        }
        Assert.Equal(added, Width(style) - Width(""));
    }

    [Fact]
    public void Letter_spacing_leaves_the_carets_inside_a_character_at_its_start() =>
        Assert.Equal([26f, 0, 26, 0, 26], Shaped("ae\u0301\U0001F600", "letter-spacing:10px").PlacedAdvances!);

    [Fact]
    public void An_ellipsis_takes_the_place_of_a_whole_character()
    {
        LayoutBox box = Shaped("abcde\u0301fg", "width:88px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis");
        LineBox line = Assert.Single(box.Lines!);
        Assert.Equal((4, 64f), (line.EllipsisAt, line.EllipsisX));
    }

    // Chrome's letters, by their widths: a character with several capitals becomes them in capitals, and stays as it is at
    // the start of a capitalized word. Each capital points at the letter it came from.
    [Theory]
    [InlineData("uppercase", "stra\u00DFe", "STRASSE", new[] { 0, 1, 2, 3, 4, 4, 5 })]
    [InlineData("uppercase", "\u0131s\u0131", "ISI", new[] { 0, 1, 2 })]
    [InlineData("uppercase", "o\uFB03ce \u0149", "OFFICE \u02BCN", new[] { 0, 1, 1, 1, 2, 3, 4, 5, 5 })]
    [InlineData("uppercase", "a\U00010428", "A\U00010400", new[] { 0, 1, 2 })]
    [InlineData("uppercase", "\u10D2\u10D0", "\u10D2\u10D0", new[] { 0, 1 })]
    [InlineData("uppercase", "<i lang=el>\u03B1\u0301\u03B2</i>", "\u0391\u0392", new[] { 0, 2 })]
    [InlineData("lowercase", "\u0130X", "i\u0307x", new[] { 0, 0, 1 })]
    [InlineData("lowercase", "<i lang=tr>I\u0307z</i>", "iz", new[] { 0, 2 })]
    [InlineData("capitalize", "\u00DFa \uFB01n \u0131s", "\u00DFa \uFB01n Is", new[] { 0, 1, 2, 3, 4, 5, 6, 7 })]
    [InlineData("capitalize", "\u01C6a \u01C4a \u1F80", "\u01C5a \u01C5a \u1F88", new[] { 0, 1, 2, 3, 4, 5, 6 })]
    public void Text_transform_maps_letters_as_Chrome_does(string transform, string text, string shown, int[] places)
    {
        InlineContent content = Shaped(text, $"text-transform:{transform}").Inline!;
        Assert.Equal(shown, content.Text);
        Assert.Equal(places, content.Source);
    }

    // What Chrome's innerText gives for the same markup in a page.
    [Theory]
    [InlineData("capitalize", "in_progress 'quoted' ne\u0301e", "In_progress 'Quoted' Ne\u0301e")]
    [InlineData("capitalize", "1st e.g. this 1990's", "1st E.G. This 1990'S")]
    [InlineData("capitalize", "don<i>'t</i>", "Don't")]
    [InlineData("capitalize", "in_<i>prog</i>", "In_prog")]
    [InlineData("capitalize", "super<wbr>man", "Super\u200Bman")]
    [InlineData("capitalize", "a\u202Fb", "A\u202Fb")]
    [InlineData("lowercase", "\u039F\u0394\u039F\u03A3 \u03A3\u0391\u03A3", "\u03BF\u03B4\u03BF\u03C2 \u03C3\u03B1\u03C2")]
    [InlineData("lowercase", "A\u03A3\u0301 \u03A3", "a\u03C2\u0301 \u03C3")]
    [InlineData("uppercase", "<i lang=tr>izmir \u0131</i> i", "\u0130ZM\u0130R I I")]
    [InlineData("uppercase", "<i lang=TR-tr>i</i><i lang=az>i</i>", "\u0130\u0130")]
    [InlineData("uppercase", "<i lang=tr>i<b lang>i</b><b lang=en>i</b><u>i</u></i>", "\u0130II\u0130")]
    [InlineData("lowercase", "<i lang=tr>ISPARTA \u0130ZM\u0130R</i> I", "\u0131sparta izmir i")]
    [InlineData(
        "uppercase",
        "<i lang=el>\u03BA\u03B1\u03BB\u03B7\u03BC\u03AD\u03C1\u03B1</i> \u03AD",
        "\u039A\u0391\u039B\u0397\u039C\u0395\u03A1\u0391 \u0388"
    )]
    [InlineData("uppercase", "<i lang=el>\u03BC\u03AC\u03B9\u03BF\u03C2</i>", "\u039C\u0391\u03AA\u039F\u03A3")]
    [InlineData("uppercase", "<i lang=el>\u03AE \u03AE\u03C4\u03B1\u03BD</i>", "\u0389 \u0397\u03A4\u0391\u039D")]
    [InlineData("uppercase", "<i lang=lt>i\u0307\u0301</i>", "I\u0301")]
    [InlineData("lowercase", "<i lang=lt>\u00CC</i> \u00CC", "i\u0307\u0300 \u00EC")]
    public void Case_follows_the_language_and_the_word(string transform, string text, string shown) =>
        Assert.Equal(shown, Shaped(text, $"text-transform:{transform}").Inline!.Text);

    [Theory]
    [InlineData("", "")]
    [InlineData("display: block", "")]
    [InlineData("display: inline-block", "")]
    [InlineData("position: absolute", "")]
    [InlineData("", "<p>a</p>")]
    public void Generated_text_has_the_language_of_its_element(string css, string content)
    {
        (_, DisplayList list) = Painting.Paint.Load(
            "<style>div { text-transform: uppercase } div::before { content: 'indir'; "
                + $"{css} }}</style><div lang=tr>{content}</div>"
        );
        Assert.Equal("\u0130ND\u0130R", list.Items.OfType<TextRunItem>().Single(run => run.Text != "A").Text);
    }

    [Theory]
    [InlineData("uppercase")]
    [InlineData("lowercase")]
    [InlineData("capitalize")]
    public void Broken_text_keeps_a_place_for_each_letter_shown(string transform)
    {
        string[] texts = ["\uD83C", "\uDDEBa", "\u0301a", "I\u0307", "i\u0307", "\u03AC\u0308\u0301", "'\u03A3'", "a'\uD83C"];
        foreach (string text in texts)
        foreach (string lang in (string[])["en", "tr", "el", "lt"])
        {
            InlineContent content = Shaped($"<i lang={lang}>{text}</i>", $"text-transform:{transform}").Inline!;
            Assert.Equal(content.Text.Length, content.Source.Length);
            Assert.All(content.Source, place => Assert.InRange(place, 0, text.Length - 1));
        }
    }

    // The script engine's table was read from V8.
    [Fact]
    public void Every_letter_with_several_capitals_gets_them()
    {
        for (int i = 0; i < SpecialCasing.UpperCodePoints.Length; i++)
            Assert.Equal(
                SpecialCasing.UpperTexts[i],
                TextCase.ToUpper(((char)SpecialCasing.UpperCodePoints[i]).ToString(), CaseLanguage.None, out _)
            );
    }

    // Chrome's places: a tab is as many of the block's spaces, with its letter-spacing, as the text's tab-size says.
    [Theory]
    [InlineData("", "", 128, 160)]
    [InlineData("", "tab-size:4", 64, 96)]
    [InlineData("letter-spacing:1px", "tab-size:4", 68, 101)]
    public void Tab_stops_count_the_spaces_of_the_block(string block, string inline, float x, float width)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<pre id=d style='margin:0;width:max-content;font-size:16px;{block}'><code style='font-size:32px;{inline}'>\tx</code></pre>"
        );
        LayoutBox box = BoxOf(layout, document.GetElementById("d")!);
        Assert.Equal((x, width), (box.PlacedAdvances![0], box.Width));
    }

    // Where Chrome 150 starts the words of a box, as x/y, with characters of 8 px in lines of 20 px: text-indent moves the
    // first line of an element, with each-line one after a forced break or a block as well, and with hanging the others instead.
    [Theory]
    [InlineData("40px hanging", "aaaa bbbb cccc dddd eeee ffff gggg", "0/0 40/0 80/0 120/0 160/0 40/20 80/20")]
    [InlineData("40px hanging", "aaaa<br>bbbb cccc dddd eeee ffff", "0/0 40/20 80/20 120/20 160/20 40/40")]
    [InlineData("40px each-line", "aaaa bbbb cccc dddd eeee<br>ffff", "40/0 80/0 120/0 160/0 0/20 40/40")]
    [InlineData("40px hanging each-line", "aaaa<br>bbbb cccc dddd eeee ffff gggg", "0/0 0/20 40/20 80/20 120/20 160/20 40/40")]
    [InlineData("40px", "<p>aaaa</p>bbbb cccc", "0/0 0/20 40/20")]
    [InlineData("40px hanging", "<p>aaaa</p>bbbb cccc", "0/0 40/20 80/20")]
    [InlineData("40px each-line", "<p>aaaa</p>bbbb cccc<br>dddd", "0/0 0/20 40/20 40/40")]
    [InlineData("40px", "<i style='position:absolute;display:block'></i>bbbb cccc", "40/0 80/0")]
    [InlineData("40px", "<span><p>aaaa</p>bbbb cccc</span>", "0/0 0/20 40/20")]
    [InlineData("40px each-line", "<span>aaaa<p>bbbb</p>cccc</span>", "40/0 0/20 40/40")]
    [InlineData("40px hanging", "<span>aaaa<p>bbbb</p>cccc</span>", "0/0 0/20 40/40")]
    [InlineData("40px;display:grid", "<p>aaaa</p>bbbb cccc", "0/0 40/20 80/20")]
    [InlineData("40px", "<fieldset><legend>aaaa</legend>bbbb<p>cccc</p>dddd</fieldset>", "0/0 40/20 0/40 0/60")]
    [InlineData("40px", "<details open><summary>aaaa</summary>bbbb<p>cccc</p>dddd</details>", "0/0 40/20 0/40 0/60")]
    public void Text_indent_moves_the_lines_it_moves_in_Chrome(string indent, string content, string places) =>
        Assert.Equal(places, PlacesOfWords($"width:200px;text-indent:{indent}", content));

    // The same for white space that is kept: where a line wraps it hangs, and at the end of a paragraph it counts as far as
    // the line has room. Tab stops count from the edge of the box, and a tab passes one less than half a space away. A word
    // that is broken has a place on each of its lines.
    [Theory]
    [InlineData("width:50px", "bb aaa\tcc", "0/0 24/0 0/20")]
    [InlineData("width:50px", "aaa\t\tb", "0/0 0/20")]
    [InlineData("width:50px", "\tb\t\tc", "0/20 0/40")]
    [InlineData("width:50px", "  bbbbbb", "0/20")]
    [InlineData("width:50px", "a\n  <b>bbbbbb</b>", "0/0 0/40")]
    [InlineData("width:50px;text-indent:20px", " bbbbbb", "0/20")]
    [InlineData("width:50px;overflow-wrap:anywhere", "  bbbbbbbb", "0/20 0/40")]
    [InlineData("width:50px;word-break:break-all", "  bbbbbbbb", "16/0 0/20")]
    [InlineData("width:50px;white-space:break-spaces", "          b", "32/20")]
    [InlineData("width:60px;text-indent:20px", "a\tb", "20/0 0/20")]
    [InlineData("width:100px;text-align:center", "a\tb", "14/0 78/0")]
    [InlineData("width:100px;text-align:right;text-indent:10px", "a\tb", "38/0 92/0")]
    [InlineData("width:100px;text-align:right", "a\t", "36/0")]
    [InlineData("width:100px;text-align:right", "a  ", "76/0")]
    [InlineData("width:100px;text-align:right", "aaaa  \nbb", "52/0 84/20")]
    [InlineData("width:100px;text-align:right", "aaaa\tbbbbbb cc", "68/0 28/20 84/20")]
    [InlineData("width:100px;tab-size:19px", "aa\tb", "0/0 38/0")]
    [InlineData("width:100px;tab-size:21px", "aa\tb", "0/0 21/0")]
    [InlineData("width:100px;tab-size:19px;letter-spacing:1px", "aa\t\tb", "0/0 57/0")]
    [InlineData("width:100px;tab-size:38px", "aaaa<b style='font-size:16px'>\tb</b>", "0/0 38/0")]
    public void Kept_white_space_hangs_as_in_Chrome(string style, string content, string places) =>
        Assert.Equal(places, PlacesOfWords($"white-space:pre-wrap;{style}", content));

    // Chrome 150's widths of boxes as wide as their content. A block in an inline has a line that is never the first.
    [Theory]
    [InlineData("max-content;text-indent:40px", "aaaa bbbb<br>cccc dddd eeee", 112)]
    [InlineData("max-content;text-indent:40px hanging", "aaaa bbbb<br>cccc dddd eeee", 152)]
    [InlineData("max-content;text-indent:40px hanging each-line", "aaaa bbbb<br>cccc dddd eeee", 112)]
    [InlineData("max-content;text-indent:40px hanging", "<p>aaaa</p>bbbb cccc", 112)]
    [InlineData("max-content;text-indent:40px", "<span><p>aaaaaaaa</p>b</span>", 64)]
    [InlineData("max-content;text-indent:40px hanging", "<span><p>aaaaaaaa</p>b</span>", 104)]
    [InlineData("max-content;text-indent:40px each-line", "<span>b<p>aaaaaaaa</p>bbbb</span>", 104)]
    [InlineData("min-content;text-indent:40px", "aa bbbb<br>cccc dddd", 56)]
    [InlineData("min-content;text-indent:40px each-line", "aaaa bbbb<br>cccc dddd", 72)]
    [InlineData("min-content;text-indent:40px hanging", "aaaa bbbb", 72)]
    [InlineData("min-content;text-indent:40px hanging", "aaaaaaaaaaaa bbbb", 96)]
    [InlineData("min-content;text-indent:40px hanging", "<p>aaaa</p>bbbb cccc", 72)]
    [InlineData("max-content;white-space:pre", "a\tb", 72)]
    [InlineData("max-content;white-space:pre", "abcdefgh\tb", 136)]
    [InlineData("max-content;white-space:pre", "\ta\tbb\tccc", 216)]
    [InlineData("max-content;white-space:pre", "a<b style='padding-left:12px'>\tb</b>", 72)]
    [InlineData("max-content;white-space:pre;tab-size:4", "ab\tcd\te", 72)]
    [InlineData("max-content;white-space:pre;text-indent:40px", "a\tb", 72)]
    [InlineData("min-content;white-space:pre", "a\tb c", 88)]
    [InlineData("min-content;white-space:pre-wrap", "a\tbbbb cc", 32)]
    [InlineData("min-content;white-space:pre-wrap", "aaa\tb\tcccccc", 48)]
    [InlineData("min-content;white-space:pre-wrap", "a   ", 8)]
    [InlineData("max-content;white-space:pre-wrap", "a   ", 32)]
    [InlineData("max-content;white-space:pre-wrap", "a  \nb", 24)]
    [InlineData("max-content;white-space:pre-wrap", "a\tb\t", 128)]
    public void A_box_is_as_wide_as_its_content_in_Chrome(string width, string content, float expected)
    {
        (HtmlDocument document, DocumentLayout layout) = LoadLines($"width:{width}", content);
        // A second run of text can add 1/64 px.
        Assert.InRange(layout.BorderBox(document.GetElementById("d")!)!.Value.Width, expected, expected + 1f / 64);
    }

    // Where the text starts, how wide it is and its lines, as in Chrome 150.
    [Theory]
    [InlineData("width:100px", "変わる英語の\u3000学校", 0, 112, 2)]
    [InlineData("width:100px", "変わる英語の\u2003学校", 0, 80, 2)]
    [InlineData("width:100px", "変わる英語の\u3000\u3000学校", 0, 128, 2)]
    [InlineData("width:100px;white-space:pre-wrap", "変わる英語の\u3000学校", 0, 112, 2)]
    [InlineData("width:100px;white-space:break-spaces", "変わる英語の\u3000学校", 0, 80, 2)]
    [InlineData("width:100px;word-break:break-all", "変わる英語の\u3000学校", 0, 112, 2)]
    [InlineData("width:100px;text-align:right", "変わる英語の\u3000学校", 4, 112, 2)]
    [InlineData("width:100px;text-align:center", "変わる英語の\u3000学校", 2, 112, 2)]
    [InlineData("width:200px;text-align:right", "変わる英語の\u3000", 104, 112, 1)]
    [InlineData("width:114px", "変わる英語の\u3000\u3000学校", 0, 128, 2)]
    [InlineData("width:max-content", "変わる英語の\u3000学校", 0, 144, 1)]
    [InlineData("width:min-content", "変わる英語の\u3000学校", 0, 48, 4)]
    public void An_ideographic_space_hangs_at_the_end_of_a_line(string style, string text, float x, float width, int lines)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<!doctype html><body style='margin:0'><div id=d style='line-height:20px;{style}'><b id=b>{text}</b></div>",
            800,
            600
        );
        LayoutRect box = layout.BorderBox(document.GetElementById("b")!)!.Value;
        Assert.Equal((x, width), (box.X, box.Width));
        Assert.Equal(20 * lines, layout.BorderBox(document.GetElementById("d")!)!.Value.Height);
    }

    // Heights from Chrome 150: each text takes the next whole 1/64 px, a whole one too, and a line 1/64 px more than its room.
    [Theory]
    [InlineData("font-size:12.8px;word-break:break-all;width:256.24px", 20, 13)]
    [InlineData("font-size:12.8px;word-break:break-all;width:255.9px", 20, 26)]
    [InlineData("word-break:break-all;width:64px", 4, 32)]
    [InlineData("word-break:break-all;width:64.02px", 4, 32)]
    [InlineData("word-break:break-all;width:64.05px", 4, 16)]
    public void Texts_side_by_side_fill_a_line_as_in_Chrome(string style, int count, float height)
    {
        string texts = string.Concat(Enumerable.Repeat("<b>x</b>", count));
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<!doctype html><body style='margin:0'><div id=d style='{style}'>{texts}</div>",
            800,
            600
        );
        Assert.Equal(height, layout.BorderBox(document.GetElementById("d")!)!.Value.Height);
    }

    // The widths Chromium 159 gives boxes, and where their words start as x/y: white space that ends a line takes no room, nor
    // does it before the edge of an inline box that closes there or before a forced break.
    [Theory]
    [InlineData("max-content", "<b style='white-space:pre-wrap'> </b> aaaa bbb", 80, "16/0 56/0")]
    [InlineData("max-content", Padded + " aaaa bbbb </b>", 84, "6/0 46/0")]
    [InlineData("max-content", "<b style='margin-right:6px'>aaaa bbbb </b>", 78, "0/0 40/0")]
    [InlineData("max-content", Padded + " a </b>b", 36, "6/0 28/0")]
    [InlineData("max-content", Padded + " aaaa </b>" + Padded + " bbbb </b>", 96, "6/0 58/0")]
    [InlineData("max-content", "aaaa bbbb " + Padded + "</b>", 84, "0/0 40/0")]
    [InlineData("max-content;white-space:pre-wrap", Padded + "aaaa bbbb  </b>", 100, "6/0 46/0")]
    [InlineData("84px;white-space:pre-wrap", Padded + "aaaa bbbb  </b>", 84, "6/0 46/0")]
    [InlineData("80px", Padded + "aaaa bbbb </b>", 80, "6/0 0/20")]
    [InlineData("80px", Padded + "aaaa bbbb </b>cc", 80, "6/0 46/0 0/20")]
    [InlineData("76px", Padded + "aaaa bbbb </b>cc", 76, "6/0 0/20 46/20")]
    [InlineData("min-content", Padded + "aaaa </b>bb", 44, "6/0 0/20")]
    [InlineData("min-content", Padded + Padded + "aaaa </b></b>bb", 56, "12/0 0/20")]
    [InlineData("min-content", Padded + "aaaa-</b>bb", 52, "6/0 0/20")]
    [InlineData("min-content", Padded + "aaaa<br></b>b", 44, "6/0 0/20")]
    [InlineData("max-content", Padded + "aaaa<br></b>b", 44, "6/0 0/20")]
    [InlineData("min-content", "<b style='margin-right:-6px'>aaaa </b>bb", 26, "0/0 0/20")]
    [InlineData("min-content;overflow-wrap:anywhere", "<b style='padding-right:6px'>aa</b>", 14, "0/0 0/20")]
    [InlineData("min-content;white-space:pre-wrap", "aaaa  \nbb", 32, "0/0 0/20")]
    [InlineData("max-content", "aaaa <br>b", 32, "0/0 0/20")]
    [InlineData("max-content", Padded + "aaaa </b><br>b", 44, "6/0 0/20")]
    [InlineData("100px;text-align:right", "aaaa <br>b", 100, "68/0 92/20")]
    [InlineData("100px;text-align:center", "aaaa <br>b", 100, "34/0 46/20")]
    [InlineData("100px;text-align:right", Padded + "aaaa </b><br>b", 100, "62/0 92/20")]
    [InlineData("100px;text-align:right", "aaaa<b style='white-space:pre-wrap'>  </b> <br>b", 100, "52/0 92/20")]
    [InlineData("100px;text-align:right;white-space:pre-line", "aaaa <b>\nbb</b>", 100, "68/0 84/20")]
    public void White_space_at_a_lines_end_takes_no_room(string width, string content, float expected, string places)
    {
        A_box_is_as_wide_as_its_content_in_Chrome(width, content, expected);
        Assert.Equal(places, PlacesOfWords($"width:{width}", content));
    }

    // The same for where lines end: the white-space of a space says whether one ends behind it, and the last word of a box
    // that does not wrap leaves that to the box around it.
    [Theory]
    [InlineData("50px", "<b style='white-space:nowrap'>aaaa</b> bbbb", 50, "0/0 0/20")]
    [InlineData("50px", "<b style='white-space:nowrap'>aaaa </b>bbbb", 50, "0/0 40/0")]
    [InlineData("50px", "<b style='white-space:nowrap'>aaaa </b> bbbb", 50, "0/0 0/20")]
    [InlineData("50px", "<b style='white-space:nowrap'>aaaa-</b>bb", 50, "0/0 0/20")]
    [InlineData("50px", "<b style='white-space:pre'>aaaa </b>bbbb", 50, "0/0 40/0")]
    [InlineData("50px;white-space:nowrap", "aaaa<b style='white-space:normal'> </b>bbbb", 50, "0/0 0/20")]
    [InlineData("50px;white-space:pre-wrap", "aaaa <b style='white-space:nowrap'> bbbb</b>", 50, "0/0 0/20")]
    [InlineData("100px;white-space:nowrap", "aaaa <b style='white-space:normal'>bbbb cccc</b>", 100, "0/0 40/0 0/20")]
    [InlineData("min-content", "<b style='white-space:nowrap'>aaaa</b> bbbb", 32, "0/0 0/20")]
    [InlineData("max-content", "aa <br style='white-space:pre'>bb", 24, "0/0 0/20")]
    [InlineData("max-content;white-space:pre", "<b style='white-space:normal'>aa </b><br>b", 24, "0/0 0/20")]
    public void White_space_says_where_a_line_ends(string width, string content, float expected, string places) =>
        White_space_at_a_lines_end_takes_no_room(width, content, expected, places);

    // The edges of the boxes that end behind a break count for whether it fits, all of them; a box that opens there, one that
    // is empty too, goes to the next line; and a break that does not fit, or needs a hyphen that does not, is taken where
    // there is no other, unless overflow-wrap breaks the word. The least width has the edges at the widest word of a text
    // that starts a line and may end one, else at its last word. A hyphen counts as a word of its own.
    [Theory]
    [InlineData("80px", "aaaa <b style='padding-right:20px'>bbbb</b>", 80, "0/0 0/20")]
    [InlineData("80.02px", "aaaa <b style='padding-right:4px'><b style='padding-right:4px'>bbbb</b></b>", 80, "0/0 40/0")]
    [InlineData("78px", "aaaa <b style='padding-right:4px'><b style='padding-right:4px'>bbbb</b></b>", 78, "0/0 0/20")]
    [InlineData("90px", "aaaa <b style='padding-right:6px'>bbbb</b>" + Padded + "cc</b>", 90, "0/0 0/20 44/20")]
    [InlineData("70px", Padded + "aaaa bbbb</b>" + Padded + "cc</b>", 70, "6/0 0/20 44/20")]
    [InlineData("80px", "aaaa <u style='position:absolute'></u><b style='padding-right:20px'>bbbb</b>", 80, "0/0 0/20")]
    [InlineData("80px", "aaaa <b style='padding-right:20px'>bbbb<u style='position:absolute'></u></b>", 80, "0/0 40/0")]
    [InlineData("90px", "aaaa bbbb" + Padded + "</b>cc", 90, "0/0 0/20 44/20")]
    [InlineData("60px", "aaaa<b style='padding-left:40px'> bbbb</b>", 60, "0/0 40/20")]
    [InlineData("60px", "aaaa <b style='padding-left:40px'>bbbb</b>", 60, "0/0 40/20")]
    [InlineData("40px", "aaaa&shy;bbbb", 40, "0/0 32/0 0/20")]
    [InlineData("32px", "aaaa&shy;bbbb", 32, "0/0 32/0 0/20")]
    [InlineData("32px", "aaaa&shy;&shy;&shy;bbbb", 32, "0/0 32/0 0/20")]
    [InlineData("80px;overflow-wrap:anywhere", "<b style='padding-right:20px'>aaaaaaaaa</b>", 80, "0/0 0/20")]
    [InlineData("80px;overflow-wrap:break-word", "<b style='padding-right:20px'>aaaaaaaaa</b>", 80, "0/0 0/20")]
    [InlineData("80px;overflow-wrap:anywhere", "aaaa <b style='padding-right:6px'>bbbbb</b>", 80, "0/0 0/20")]
    [InlineData("40px", "aa <i style='display:inline-block;width:16px'></i> bb", 40, "0/0 0/20")]
    [InlineData("min-content", "<b style='padding-right:20px'>aaaaaa bb</b>", 68, "0/0 0/20")]
    [InlineData("min-content", "<b style='padding-right:20px'>aaaaaa bb</b> cccc", 48, "0/0 0/20 0/40")]
    [InlineData("min-content", Padded + "aaaaaa bb</b>", 54, "6/0 0/20")]
    public void Closing_edges_belong_to_the_line_of_a_break(string width, string content, float expected, string places) =>
        White_space_at_a_lines_end_takes_no_room(width, content, expected, places);

    // The same around a box that does not wrap and behind a break: the box around it says whether a word may break there, its
    // last space takes room, and a text that goes on, but not a wbr, takes its layout unit.
    [Theory]
    [InlineData(
        "92.5px;overflow-wrap:break-word",
        "see " + Unwrapped + "foo-bar baz</b>word next",
        92.5f,
        "0/0 0/20 64/20 0/40 40/40"
    )]
    [InlineData("76.5px;overflow-wrap:anywhere", Unwrapped + "foobarbaz</b>. Next", 76.5f, "0/0 0/20 16/20")]
    [InlineData("84.5px", "<b style='overflow-wrap:break-word'>" + Unwrapped + "foobar baz</b></b>words", 84.5f, "0/0 56/0 0/20")]
    [InlineData("min-content;overflow-wrap:anywhere", "ab " + Unwrapped + "foobar</b>word", 48, "0/0 0/20 0/40")]
    [InlineData("min-content", "<b style='overflow-wrap:break-word'>a abc</b>def x", 48, "0/0 0/20 24/20 0/40")]
    [InlineData("min-content;overflow-wrap:break-word", "a abc" + Unwrapped + "def</b>", 48, "0/0 0/20 24/20")]
    [InlineData("64.5px;white-space:pre", "<b style='white-space:pre-wrap'>foo barbaz</b> more", 64.5f, "0/0 0/20 8/40")]
    [InlineData("64.5px;white-space:pre", "<b style='white-space:normal'>foo barbaz</b>\tmore", 64.5f, "0/0 0/20 64/40")]
    [InlineData("min-content;white-space:pre", "<b style='white-space:pre-wrap'>foo barbaz</b> more", 48, "0/0 0/20 8/40")]
    [InlineData("72px", "see src/a<wbr>pp/x", 72, "0/0 32/0 0/20")]
    [InlineData("72px", "see src-a<wbr>pp-x", 72, "0/0 32/0 0/20")]
    [InlineData("min-content", "abc a<wbr>def abcde", 40, "0/0 32/0 0/20 0/40")]
    [InlineData("65.25px", "abc " + Unwrapped + "abcd </b> def ghi", 65.25f, "0/0 0/20 40/20 0/40")]
    [InlineData("76.5px", "abc " + Unwrapped + "abcd </b> def ghi", 76.5f, "0/0 32/0 0/20 32/20")]
    public void A_box_that_does_not_wrap_ends_a_line_as_in_Chrome(string width, string content, float expected, string places) =>
        White_space_at_a_lines_end_takes_no_room(width, content, expected, places);

    private const string Unwrapped = "<b style='white-space:nowrap'>";

    // As in Chrome, inline blocks alone on a line share the layout unit that a text would add.
    [Theory]
    [InlineData("79.99px", "0/0 40/0")]
    [InlineData("79.97px", "0/0 0/20")]
    public void Inline_blocks_have_a_layout_unit_to_spare(string width, string places)
    {
        (HtmlDocument document, DocumentLayout layout) = LoadLines(
            $"width:{width}",
            "<i id=a style='display:inline-block;width:40px;height:4px'></i><i id=b style='display:inline-block;width:40px;height:4px'></i>"
        );
        Assert.Equal(places, $"{Place("a")} {Place("b")}");

        string Place(string id)
        {
            LayoutRect box = layout.BorderBox(document.GetElementById(id)!)!.Value;
            return string.Create(CultureInfo.InvariantCulture, $"{box.X}/{20 * MathF.Floor(box.Y / 20)}");
        }
    }

    private const string Padded = "<b style='padding:0 6px'>";

    // How far below and above the text beside them Chromium 159 puts sub and super: a part of the font size and one device pixel.
    [Theory]
    [InlineData(1, 16, 4.1875f, 6.328125f)]
    [InlineData(1.25, 13, 3.4f, 5.125f)]
    [InlineData(1.25, 16, 4, 6.125f)]
    [InlineData(1.5, 13, 3.2604f, 5)]
    [InlineData(1.5, 16, 3.8646f, 6)]
    [InlineData(2, 16, 3.6953f, 5.8281f)]
    public void Sub_and_super_are_a_device_pixel_further_away(double ratio, int size, float below, float above)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<div style='font-size:{size}px;line-height:40px'><b id=a>a</b><b id=b style='vertical-align:sub'>a</b>"
                + "<b id=c style='vertical-align:super'>a</b></div>",
            devicePixelRatio: ratio
        );
        Assert.Equal(below, Top("b") - Top("a"), 0.001f);
        Assert.Equal(above, Top("a") - Top("c"), 0.001f);

        float Top(string id) => Assert.Single(BoxOf(layout, document.GetElementById(id)!).Fragments!).Y;
    }

    private static (HtmlDocument Document, DocumentLayout Layout) LoadLines(string style, string content) =>
        WebUnitLayout.Load(
            "<!doctype html><style>body, p, fieldset { margin: 0 } p, legend, summary { padding: 0; text-indent: 0; list-style: none } "
                + $"fieldset {{ border: 0; padding: 0 }}</style><div id=d style='font:8px/20px WebBox;{style}'>{content}</div>"
        );

    private static string PlacesOfWords(string style, string content)
    {
        var places = new List<string>();
        foreach (TextRunItem run in LoadLines(style, content).Layout.Paint().Items.OfType<TextRunItem>())
        {
            float x = run.X;
            for (int i = 0; i < run.Text.Length; x += run.Advances[i++])
                if (run.Text[i] != '\u200B' && !char.IsWhiteSpace(run.Text[i]) && (i == 0 || char.IsWhiteSpace(run.Text[i - 1])))
                    places.Add(string.Create(CultureInfo.InvariantCulture, $"{x}/{20 * MathF.Floor(run.LineTop / 20)}"));
        }
        return string.Join(' ', places);
    }

    // As in Chrome, the box stands with its border on the line its text starts on.
    [Fact]
    public void A_line_that_ends_in_a_word_leaves_a_box_that_opens_there_to_the_next_one()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div style='width:90px;overflow-wrap:anywhere'>aaaaa<i><b id=b style='border-left:4px solid;padding-left:4px'>bbbbb</b></i></div>"
        );
        LayoutRect box = Assert.Single(BoxOf(layout, document.GetElementById("b")!).Fragments!);
        Assert.Equal((0f, 16f, 88f), (box.X, box.Y, box.Width));
    }
}
