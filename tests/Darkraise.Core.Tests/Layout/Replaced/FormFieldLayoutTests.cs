using System.Buffers.Binary;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Replaced;

[Trait("Category", "Webview")]
public sealed class FormFieldLayoutTests
{
    // A drop-down select is as tall as its font's normal line plus 2 px, whatever its line-height (Chrome 150 probe).
    [Theory]
    [InlineData("font-size:14px;line-height:1.45", 16)]
    [InlineData("font-size:14px", 16)]
    [InlineData("font-size:16px", 18)]
    [InlineData("font-size:16px;line-height:40px", 18)]
    [InlineData("font-size:20px;line-height:1", 22)]
    [InlineData("font-size:14px;line-height:1.45;padding:5px 8px;border:1px solid", 28)]
    public void A_select_ignores_line_height(string style, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body><select id=s style='padding:0;border:0;margin:0;display:block;{style}'><option>x</option></select>"
        );
        Assert.Equal(height, layout.BorderBox(document.GetElementById("s")!)!.Value.Height, 0.01f);
    }

    private const string Start = "<!DOCTYPE html><body style='margin:0'><div id=row>";
    private const string End = "<span id=x>x</span></div>";

    private static LayoutRect Box(string html, string id, float width = 1280)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(Start + html + End, width);
        return layout.BorderBox(document.GetElementById(id)!)!.Value;
    }

    // Chrome 150's border boxes, in the box font: every character is 1em wide.
    [Theory]
    [InlineData("<input id=f type=checkbox style='padding:9px;border:5px solid red'>", 13, 13)]
    [InlineData("<input id=f type=radio style='padding:9px;border:5px solid red'>", 13, 13)]
    [InlineData("<input id=f type=checkbox style='padding:9px;width:20px'>", 20, 13)]
    [InlineData("<input id=f type=checkbox style='appearance:none'>", 0, 0)]
    [InlineData("<input id=f type=checkbox style='appearance:none;display:block'>", 0, 0)]
    [InlineData("<input id=f type=checkbox style='appearance:none;padding:4px;border:1px solid'>", 10, 10)]
    [InlineData("<input id=f type=color>", 50, 27)]
    [InlineData("<input id=f type=color style='padding:5px'>", 50, 27)]
    [InlineData("<input id=f type=color style='padding:5px;box-sizing:content-box'>", 62, 39)]
    [InlineData("<input id=f type=color style='width:auto;height:auto'>", 12, 14)]
    [InlineData("<progress id=f style='padding:10px;border:1px solid'></progress>", 160, 22)]
    [InlineData("<progress id=f style='width:auto;height:auto'></progress>", 0, 0)]
    [InlineData("<meter id=f></meter>", 80, 16)]
    [InlineData("<input id=f type=file>", 454, 20)]
    [InlineData("<input id=f type=submit value=''>", 16, 20)]
    [InlineData("<button id=f style='width:24px;height:24px'></button>", 24, 24)]
    [InlineData("<button id=f style='display:block'>Go</button>", 42.66f, 20)]
    [InlineData("<select id=f style='appearance:none'><option>Abc</select>", 42, 16)]
    [InlineData("<select id=f><option>A<optgroup label=Fruits><option>Bcd</select>", 116, 18)]
    [InlineData("<select id=f multiple><option>Abc</select>", 46, 70)]
    [InlineData("<select id=f size=2 style='font-size:20px;line-height:3'><option>Abc</select>", 66, 52)]
    [InlineData("<select id=f size=2><optgroup label=Fruits><option>Bcd</select>", 86, 36)]
    [InlineData("<select id=f size=2></select>", 2, 32)]
    public void Fields_have_Chromes_boxes(string html, float width, float height)
    {
        LayoutRect box = Box(html, "f");
        Assert.Equal(width, box.Width, 0.05f);
        Assert.Equal(height, box.Height, 0.05f);
    }

    // Chromium 159's boxes in device pixels, at a display's scale: which of a field's fixed sizes are whole device pixels there.
    [Theory]
    [InlineData("<textarea id=f cols=5 rows=2></textarea>", 1.1, 94, 30)]
    [InlineData("<textarea id=f cols=5 rows=2></textarea>", 1.25, 109, 36)]
    [InlineData("<textarea id=f cols=5 rows=2></textarea>", 1.5, 128, 42)]
    [InlineData("<textarea id=f cols=5 rows=2></textarea>", 1.75, 151, 50)]
    [InlineData("<select id=f><option>Abc</select>", 1.1, 68, 17)]
    [InlineData("<select id=f><option>Abc</select>", 1.25, 78, 20)]
    [InlineData("<select id=f><option>Abc</select>", 1.5, 93, 23)]
    [InlineData("<select id=f><option>Abc</select>", 1.75, 109, 27)]
    [InlineData("<select id=f size=2></select>", 1.25, 0, 38)]
    [InlineData("<select id=f size=2></select>", 1.5, 0, 44)]
    [InlineData("<select id=f size=2></select>", 1.75, 0, 52)]
    [InlineData("<select id=f size=2><option>Abc</select>", 1.1, 50.562f, 39.125f)]
    [InlineData("<select id=f size=2><option>Abc</select>", 1.25, 57.5f, 44.5f)]
    [InlineData("<select id=f size=2><option>Abc</select>", 1.5, 69, 53.375f)]
    [InlineData("<input id=f size=5>", 1.25, 90, 18)]
    [InlineData("<input id=f size=5>", 1.5, 105, 21)]
    [InlineData("<input id=f size=5>", 1.75, 125, 25)]
    [InlineData("<input id=f type=number min=1 max=10>", 1.25, 54.75f, 18)]
    [InlineData("<input id=f type=number min=1 max=10>", 1.5, 64.5f, 21)]
    [InlineData("<input id=f type=file>", 1.25, 595, 24.5f)]
    [InlineData("<input id=f type=file>", 1.5, 714, 30)]
    [InlineData("<input id=f type=file>", 1.75, 833, 34.5f)]
    [InlineData("<input id=f type=date>", 1.25, 240.5f, 22.5f)]
    [InlineData("<input id=f type=date>", 1.75, 336.5f, 31.5f)]
    [InlineData("<input id=f type=time>", 1.25, 183.875f, 25.875f)]
    [InlineData("<input id=f type=time>", 1.75, 257.219f, 36.219f)]
    [InlineData("<input id=f type=color style='width:auto;height:auto'>", 1.1, 6.375f, 10.781f)]
    [InlineData("<input id=f type=color style='width:auto;height:auto'>", 1.25, 7, 12)]
    [InlineData("<input id=f type=color style='width:auto;height:auto'>", 1.5, 8, 14)]
    [InlineData("<input id=f type=color style='width:auto;height:auto'>", 1.75, 9, 16)]
    public void Fields_have_Chromes_boxes_at_a_device_scale(string html, double scale, float width, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<!DOCTYPE html><style>#f { margin: 0; padding: 0; border: 0; font-size: 14px }</style><body>" + html,
            devicePixelRatio: scale
        );
        LayoutRect box = layout.BorderBox(document.GetElementById("f")!)!.Value;
        Assert.Equal(width, box.Width * (float)scale, 0.05f);
        Assert.Equal(height, box.Height * (float)scale, 0.05f);
    }

    // The box font with another average width, a glyph box 2.2em wide and, where asked, no letter x; its characters are 1em wide
    // still.
    private static FontFileTextMeasurer BoxFontWithAverage(int average, bool hasX = true)
    {
        byte[] font = BoxFont();
        Write(font, TableAt(font, "OS/2"u8) + 2, average);
        Write(font, TableAt(font, "head"u8) + 36, -300);
        Write(font, TableAt(font, "head"u8) + 40, 1900);
        if (!hasX)
        {
            // The table of the font's two first encodings, whose first segment starts at the space, and there the glyph of x.
            int characters = TableAt(font, "cmap"u8);
            Write(font, characters + 2, 2);
            int table = characters + BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(characters + 8));
            int segments = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(table + 6)) / 2;
            int firstOffset = table + 16 + 3 * 2 * segments;
            Write(font, firstOffset + BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(firstOffset)) + 2 * ('x' - ' '), 0);
        }
        return new FontFileTextMeasurer(FontFile.Read(font).Faces[0]);
    }

    // The box font with a line gap of 0.3em.
    private static FontFileTextMeasurer BoxFontWithLineGap()
    {
        byte[] font = BoxFont();
        Write(font, TableAt(font, "OS/2"u8) + 72, 300);
        return new FontFileTextMeasurer(FontFile.Read(font).Faces[0]);
    }

    private static byte[] BoxFont() => File.ReadAllBytes(RepositoryFiles.Path("tests/assets/verification/webview/WebBox.ttf"));

    private static int TableAt(byte[] font, ReadOnlySpan<byte> tag) =>
        BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(font.AsSpan().IndexOf(tag) + 8));

    private static void Write(byte[] font, int offset, int value) =>
        BinaryPrimitives.WriteInt16BigEndian(font.AsSpan(offset), (short)value);

    // Chromium 159's widths in device pixels with that font loaded by @font-face: size times the average character, and in a
    // one-line field what the glyph box has more. A font with no average takes its x, and one with more than 1.7 zeros a zero.
    [Theory]
    [InlineData(440, "<input id=f size=1>", 1, 31)]
    [InlineData(440, "<input id=f size=8>", 1, 75)]
    [InlineData(440, "<input id=f size=8>", 1.25, 95)]
    [InlineData(440, "<input id=f size=8>", 1.5, 111)]
    [InlineData(440, "<input id=f>", 1, 149)]
    [InlineData(440, "<input id=f>", 1.5, 222)]
    [InlineData(440, "<input id=f type=number>", 1.25, 191)]
    [InlineData(440, "<input id=f type=number min=1 max=10>", 1, 53)]
    [InlineData(440, "<input id=f type=number min=1 max=10>", 1.25, 65.75f)]
    [InlineData(440, "<textarea id=f cols=8></textarea>", 1, 50)]
    [InlineData(440, "<textarea id=f cols=8></textarea>", 1.25, 64)]
    [InlineData(440, "<input id=f type=file>", 1, 476)]
    [InlineData(0, "<input id=f size=8>", 1, 129)]
    [InlineData(1690, "<input id=f size=8>", 1, 199)]
    [InlineData(1690, "<textarea id=f cols=8></textarea>", 1, 192)]
    [InlineData(1710, "<input id=f size=8>", 1, 112)]
    [InlineData(1710, "<input id=f size=8>", 1.25, 140)]
    [InlineData(-440, "<input id=f size=1>", 1, 31)]
    [InlineData(-440, "<input id=f size=8>", 1, 0)]
    [InlineData(-440, "<input id=f type=number min=1 max=10>", 1, 40)]
    [InlineData(-440, "<textarea id=f cols=8></textarea>", 1, 0)]
    public void A_text_field_is_as_wide_as_its_fonts_average_characters(int average, string html, double scale, float width)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<!DOCTYPE html><style>#f { margin: 0; padding: 0; border: 0; font-size: 14px; overflow: hidden }</style><body>"
                + html,
            devicePixelRatio: scale,
            measurer: BoxFontWithAverage(average)
        );
        Assert.Equal(width, layout.BorderBox(document.GetElementById("f")!)!.Value.Width * (float)scale, 0.05f);
    }

    // Chromium 159's widths in a font without an average or an x, whose characters count as the height of an x.
    [Theory]
    [InlineData("<input id=f size=1>", 31)]
    [InlineData("<input id=f size=8>", 110)]
    [InlineData("<input id=f>", 244)]
    [InlineData("<input id=f type=number min=1 max=10>", 58)]
    [InlineData("<textarea id=f cols=8></textarea>", 105)]
    [InlineData("<textarea id=f cols=8 style='overflow:hidden'></textarea>", 90)]
    public void A_text_field_in_a_font_without_an_x_is_sized_by_its_height(string html, float width)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            PlainField + html,
            measurer: BoxFontWithAverage(0, hasX: false)
        );
        Assert.Equal(width, layout.BorderBox(document.GetElementById("f")!)!.Value.Width, 0.05f);
    }

    // Chromium 159's sizes for large numbers: one past an int's range counts as none, and a length ends at the largest of its
    // layout units.
    [Theory]
    [InlineData("<input id=f size=0000000005>", 70, 14)]
    [InlineData("<input id=f size=999999999>", 33554432, 14)]
    [InlineData("<input id=f size=2147483648>", 280, 14)]
    [InlineData("<textarea id=f cols=4294967296 style='overflow:hidden'></textarea>", 280, 28)]
    [InlineData("<textarea id=f rows=999999999></textarea>", 295, 33554432)]
    public void A_field_of_very_many_characters_has_Chromes_size(string html, float width, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(PlainField + html);
        LayoutRect box = layout.BorderBox(document.GetElementById("f")!)!.Value;
        Assert.Equal(width, box.Width, 0.05f);
        Assert.Equal(height, box.Height, 0.05f);
    }

    private const string PlainField =
        "<!DOCTYPE html><style>#f { margin: 0; padding: 0; border: 0; font-size: 14px }</style><body style='margin:0'>";

    // The size of a file input and its baseline, which the bottom of an empty box beside it is on.
    private static (float Width, float Height, float Baseline) FileInput(
        string input,
        string button,
        double scale = 1,
        ITextMeasurer? measurer = null
    )
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"{PlainField}<style>#f {{ {input} }} #f::file-selector-button {{ {button} }}</style><input id=f type=file>"
                + "<b id=b style='display:inline-block;width:5px;height:1px'></b>",
            devicePixelRatio: scale,
            measurer: measurer
        );
        LayoutRect field = layout.BorderBox(document.GetElementById("f")!)!.Value;
        LayoutRect mark = layout.BorderBox(document.GetElementById("b")!)!.Value;
        float ratio = (float)scale;
        return (field.Width * ratio, field.Height * ratio, (mark.Y + mark.Height - field.Y) * ratio);
    }

    // Chromium 159's file input for rules of the input and of its button. The two share a baseline and the box holds both; its
    // width counts the button's own, without margins or a width the page gives, and never less than 34 characters.
    [Theory]
    [InlineData("", "", 476, 20, 14)]
    [InlineData("line-height:50px", "", 476, 50, 29)]
    [InlineData("letter-spacing:-5px", "", 306, 20, 14)]
    [InlineData("text-indent:120px", "", 476, 20, 14)]
    [InlineData("word-spacing:200px", "", 770, 20, 14)]
    [InlineData("word-spacing:200px", "margin:0 50px", 770, 20, 14)]
    [InlineData("word-spacing:200px", "width:400px", 770, 20, 14)]
    [InlineData("word-spacing:200px", "display:none", 596, 14, 11)]
    [InlineData("", "padding:5px 20px", 476, 28, 18)]
    [InlineData("", "margin-left:30px;padding:0 200px", 758, 18, 13)]
    [InlineData("", "margin:3px 20px 7px 10px", 476, 30, 17)]
    [InlineData("", "margin:-10px 0", 476, 14, 11)]
    [InlineData("", "border:0", 476, 16, 12)]
    [InlineData("", "font-size:40px", 656, 46, 35)]
    [InlineData("", "height:10px", 476, 17, 14)]
    [InlineData("", "width:200px;height:50px", 476, 50, 29)]
    [InlineData("", "box-sizing:content-box;width:200px;height:50px", 476, 56, 32)]
    [InlineData("", "min-width:250px;max-height:12px", 476, 17, 14)]
    [InlineData("", "line-height:50px", 476, 20, 14)]
    [InlineData("", "border:0;line-height:50px", 476, 52, 30)]
    [InlineData("font-size:20px;line-height:30px", "font:inherit", 680, 30, 21)]
    [InlineData("font-size:20px;line-height:30px", "font:inherit;border:0", 680, 32, 22)]
    public void A_file_input_holds_its_button_and_words(string input, string button, float width, float height, float baseline)
    {
        (float w, float h, float b) = FileInput(input, button);
        Assert.Equal(width, w, 0.05f);
        Assert.Equal(height, h, 0.05f);
        Assert.Equal(baseline, b, 0.05f);
    }

    // Chromium 159's in device pixels, in a font whose normal line has a gap: half of it is above the text of the button.
    [Theory]
    [InlineData("", 1, 476, 24, 16)]
    [InlineData("", 1.25, 595, 29.5f, 19.25f)]
    [InlineData("", 1.5, 714, 36, 24.5f)]
    [InlineData("font-size:40px", 1, 656, 58, 41)]
    public void A_file_inputs_baseline_counts_the_line_gap(string button, double scale, float width, float height, float baseline)
    {
        (float w, float h, float b) = FileInput("", button, scale, BoxFontWithLineGap());
        Assert.Equal(width, w, 0.05f);
        Assert.Equal(height, h, 0.05f);
        Assert.Equal(baseline, b, 0.05f);
    }

    // Chromium 159 knows some names whose average it does not take, by the first of the list alone and with regard to case,
    // found or not. The zeros it takes there have the letter spacing.
    [Theory]
    [InlineData("Other", "", 80, 45)]
    [InlineData("Helvetica", "", 100, 100)]
    [InlineData("Gill Sans, Other", "", 100, 100)]
    [InlineData("Other, Helvetica", "", 80, 45)]
    [InlineData("helvetica", "", 80, 45)]
    [InlineData("Other", "letter-spacing:10px", 80, 45)]
    [InlineData("Helvetica", "letter-spacing:10px", 150, 150)]
    [InlineData("Helvetica", "letter-spacing:-5px", 75, 75)]
    [InlineData("Helvetica", "word-spacing:10px", 100, 100)]
    public void Some_old_font_names_size_a_field_by_the_zero(string family, string style, float field, float area)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<style>#f, #a { margin: 0; padding: 0; border: 0; font-size: 20px; overflow: hidden; "
                + $"font-family: {family} !important; {style} }}</style><input id=f size=5><textarea id=a cols=5></textarea>",
            measurer: BoxFontWithAverage(440)
        );
        Assert.Equal(field, layout.BorderBox(document.GetElementById("f")!)!.Value.Width, 0.05f);
        Assert.Equal(area, layout.BorderBox(document.GetElementById("a")!)!.Value.Width, 0.05f);
    }

    // The widest of the bounds and the step, and 15 px for the spin button; 20 characters where either bound is missing.
    [Theory]
    [InlineData("min=1 max=10", 50)]
    [InlineData("min=0 max=1000 step=0.1", 103)]
    [InlineData("min=-10 max=10 step=-0.001", 117)]
    [InlineData("min=0 max=1.50", 77)]
    [InlineData("min=0 max=0010", 50)]
    [InlineData("min=0 max=1e3", 37)]
    [InlineData("min=0 max=1.5e-5", 130)]
    [InlineData("min=0 max=.5", 63)]
    [InlineData("min=0 max=1e-9999999999", 37)]
    [InlineData("min=0 max=12345678901234567890", 263)]
    [InlineData("min=0 max=0.1234567890123456789012", 290)]
    [InlineData("min=0 max=5.", 275)]
    [InlineData("min=0 max=1e999", 275)]
    [InlineData("min=0 max=10 step=any", 275)]
    [InlineData("min=0 size=5", 275)]
    public void A_number_field_is_as_wide_as_its_bounds(string attributes, float width) =>
        Assert.Equal(width, Box($"<input id=f type=number {attributes}>", "f").Width, 0.05f);

    [Theory]
    [InlineData("type=date", 188.33f, 21.33f)]
    [InlineData("type=date max=2025-12-31", 162.33f, 21.33f)]
    [InlineData("type=month", 240.33f, 21.33f)]
    [InlineData("type=week", 226.33f, 21.33f)]
    [InlineData("type=datetime-local", 328.33f, 21.33f)]
    [InlineData("type=time", 146, 24)]
    [InlineData("type=time step=1", 188, 24)]
    [InlineData("type=time step=0.1", 243, 24)]
    [InlineData("type=time min=10:00:05", 188, 24)]
    [InlineData("type=time value=10:00:30.5", 243, 24)]
    public void A_date_field_holds_its_parts_and_indicator(string attributes, float width, float height)
    {
        LayoutRect box = Box($"<input id=f {attributes}>", "f");
        Assert.Equal(width, box.Width, 0.05f);
        Assert.Equal(height, box.Height, 0.05f);
    }

    [Theory]
    [InlineData("<button style='height:50px;padding-top:20px'><b id=c>Go</b></button>", 27.5f)]
    [InlineData("<button style='height:10px'><b id=c>Go</b></button>", 3)]
    [InlineData("<button style='padding:0;border:0;height:40px'><p id=c>Go</p></button>", 13.33f)]
    [InlineData("<button style='height:60px'><div id=c style='height:100%'>Go</div></button>", 3)]
    [InlineData("<div style='display:flex;height:60px'><button><b id=c>Go</b></button></div>", 23)]
    [InlineData("<div style='display:grid;height:60px'><button><b id=c>Go</b></button></div>", 23)]
    [InlineData("<button style='height:40px;display:inline-flex;align-items:end'><b id=c>Go</b></button>", 23)]
    [InlineData("<button style='height:40px'><b id=c style='position:absolute'>Go</b></button>", 20)]
    public void A_button_centres_its_content(string html, float top) => Assert.Equal(top, Box(html, "c").Y, 0.05f);

    // The top of the text beside a field, whose line is as high as the field where it is the taller.
    [Theory]
    [InlineData("<button style='width:24px;height:24px'></button>", 24, 8)]
    [InlineData("<button style='overflow:hidden'></button>", 16, 0)]
    [InlineData("<button style='display:inline-flex'></button>", 16, 0)]
    [InlineData("<input type=color>", 27, 8)]
    [InlineData("<input type=checkbox style='appearance:none;width:20px;height:20px;margin:0'>", 23, 7)]
    [InlineData("<select size=2><option>Abc</select>", 36, 20)]
    public void Text_beside_a_field_sits_where_Chrome_has_it(string html, float line, float top)
    {
        Assert.Equal(line, Box(html, "row").Height, 0.05f);
        Assert.Equal(top, Box(html, "x").Y, 0.05f);
    }

    [Fact]
    public void A_checkbox_the_page_draws_shows_its_generated_content()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<style>input { appearance: none; display: inline-grid } input::before { content: ''; width: 9px; height: 7px }</style>"
                + "<input id=f type=checkbox>"
        );
        LayoutRect box = layout.BorderBox(document.GetElementById("f")!)!.Value;
        Assert.Equal((9f, 7f), (box.Width, box.Height));
    }

    // Chrome's top of a field aligned by its baseline with 40 px text on 50 px lines: a text area's is its first line's, a
    // list box's its first row's, and a range has none.
    [Theory]
    [InlineData("<input id=f>", 23)]
    [InlineData("<textarea id=f></textarea>", 23)]
    [InlineData("<select id=f><option>a</select>", 24)]
    [InlineData("<select id=f size=3><option>a</select>", 25)]
    [InlineData("<div id=f><input></div>", 23)]
    [InlineData("<input id=f type=range>", 21)]
    public void A_field_in_a_flex_or_grid_line_aligns_by_its_text(string field, float top)
    {
        foreach (string display in new[] { "flex", "grid;grid-auto-flow:column;justify-content:start" })
        {
            string html =
                $"<div style='display:{display};align-items:baseline'><b id=t style='font-size:40px;line-height:50px'>y</b>{field}</div>";
            Assert.Equal(top, Box(html, "f").Y, 0.05f);
            Assert.Equal(0, Box(html, "t").Y);
        }
    }

    // A sizing keyword is a field's own width, as a limit too.
    [Theory]
    [InlineData("<input id=f style='width:100px;min-width:max-content'>", 275)]
    [InlineData("<input id=f style='width:100%;max-width:fit-content'>", 275)]
    [InlineData("<div style='display:flex'><input id=f style='width:max-content'></div>", 275)]
    [InlineData("<select id=f style='width:20px;min-width:min-content'><option>abc</select>", 62)]
    public void A_width_keyword_is_a_fields_own_width(string html, float width) =>
        Assert.Equal(width, Box($"<div style='width:300px'>{html}</div>", "f").Width, 0.05f);

    // What scrolls has no content minimum in a grid; a one-line field keeps its width.
    [Theory]
    [InlineData("width:120px;grid-template-columns:1fr", "<textarea id=f></textarea>", 120, 34)]
    [InlineData("width:120px;grid-template-columns:auto", "<textarea id=f></textarea>", 120, 34)]
    [InlineData("width:120px", "<select id=f size=3><option>a long option here</select>", 120, 53)]
    [InlineData("width:120px", "<input id=f>", 275, 20)]
    [InlineData("width:400px;height:30px;grid-template-rows:1fr", "<textarea id=f rows=5></textarea>", 400, 30)]
    public void A_scrolling_field_shrinks_in_a_grid(string grid, string field, float width, float height)
    {
        LayoutRect box = Box($"<div style='display:grid;{grid}'>{field}</div>", "f");
        Assert.Equal(width, box.Width, 0.05f);
        Assert.Equal(height, box.Height, 0.05f);
    }

    [Theory]
    [InlineData("auto", 288)]
    [InlineData("hidden", 273)]
    [InlineData("clip", 273)]
    public void A_text_area_keeps_room_for_a_scrollbar_it_can_show(string overflow, float width) =>
        Assert.Equal(width, Box($"<textarea id=f style='overflow:{overflow}'></textarea>", "f").Width, 0.05f);

    // The lines the page draws of a text area hold whole characters, one alone where none fits.
    [Theory]
    [InlineData("\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600", 56, new[] { 0, 6 })]
    [InlineData("\U00020BB7a\U00020BB7\U00020BB7", 40, new[] { 0, 3 })]
    [InlineData("abe\u0301cd", 56, new[] { 0, 2, 5 })]
    [InlineData("\U0001F600e\u0301a", 10, new[] { 0, 2, 4 })]
    [InlineData("ab \U0001F600\U0001F600", 56, new[] { 0, 3 })]
    public void The_lines_of_a_text_area_hold_whole_characters(string text, float width, int[] starts)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<textarea id=f style='font-size:16px;box-sizing:content-box;padding:0;overflow:hidden;width:{width}px'></textarea>"
        );
        FieldLines lines = layout.LinesOf(layout.ScrollerOf(document.GetElementById("f")!)!, text);
        Assert.Equal(starts, Enumerable.Range(0, lines.Count).Select(i => lines[i]!.Value.Start));
    }

    // Where Chrome 150 starts the lines of characters of 20 px in 100 px, but for the last row: there it ends a line between
    // the two letters a capital sharp s is.
    [Theory]
    [InlineData("letter-spacing:10px", "abc de f", new[] { 0, 4, 7 })]
    [InlineData("word-spacing:10px", "ab cd e", new[] { 0, 3 })]
    [InlineData("text-indent:30px", "abcd abcd", new[] { 0, 3, 5 })]
    [InlineData("text-indent:-20px", "abcdef abcdef", new[] { 0, 7, 12 })]
    [InlineData("text-indent:150px", "ab cd", new[] { 0, 1 })]
    [InlineData("text-indent:30px hanging", "abcde abcd", new[] { 0, 6, 9 })]
    [InlineData("text-transform:uppercase", "aa \u00DF\u00DFb", new[] { 0, 3 })]
    [InlineData("text-transform:uppercase", "aaaa\u00DF", new[] { 0, 4 })]
    public void A_text_area_breaks_its_text_as_it_is_shown(string style, string text, int[] starts)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<textarea id=f style='font-size:20px;padding:0;border:0;overflow:hidden;width:100px;{style}'></textarea>"
        );
        FieldLines lines = layout.LinesOf(layout.ScrollerOf(document.GetElementById("f")!)!, text);
        Assert.Equal(starts, Enumerable.Range(0, lines.Count).Select(i => lines[i]!.Value.Start));
    }

    // Chrome 150's widths with characters of 20 px. A select counts the spacing and the case of its options and, as a list,
    // their indent; a date field its spacing; a file input, as wide as a number of zeros, their letter spacing alone; a
    // field of any text none of them.
    [Theory]
    [InlineData("<select id=f><option>a \u00DFc</select>", 142, 112, 122, 102)]
    [InlineData("<select id=f><optgroup label=g><option>abc</select>", 232, 192, 162, 162)]
    [InlineData("<select id=f size=3><option>a \u00DFc</select>", 126, 96, 106, 116)]
    [InlineData("<select id=f size=3><optgroup label=g><option>abc</select>", 114, 84, 84, 114)]
    [InlineData("<input id=f type=date>", 395, 275, 275, 275)]
    [InlineData("<input id=f type=time>", 276, 206, 206, 206)]
    [InlineData("<input id=f type=datetime-local>", 691, 491, 481, 481)]
    [InlineData("<input id=f type=month>", 513, 353, 353, 353)]
    [InlineData("<input id=f type=week>", 483, 353, 333, 333)]
    [InlineData("<input id=f type=file>", 1020, 680, 680, 680)]
    [InlineData("<input id=f size=5>", 108, 108, 108, 108)]
    [InlineData("<textarea id=f cols=5></textarea>", 121, 121, 121, 121)]
    public void A_fields_own_width_follows_what_it_shows(string html, float letters, float words, float capitals, float indent)
    {
        Assert.Equal(letters, WidthWith("letter-spacing:10px"), 0.05f);
        Assert.Equal(words, WidthWith("word-spacing:10px"), 0.05f);
        Assert.Equal(capitals, WidthWith("text-transform:uppercase"), 0.05f);
        Assert.Equal(indent, WidthWith("text-indent:30px"), 0.05f);

        float WidthWith(string style) =>
            Box($"<style>#f {{ margin: 0; font-size: 20px; {style} }}</style>{html}", "f", width: 2000).Width;
    }
}
