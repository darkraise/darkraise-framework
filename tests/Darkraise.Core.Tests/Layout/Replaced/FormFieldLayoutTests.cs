using Darkraise.Layout;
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
}
