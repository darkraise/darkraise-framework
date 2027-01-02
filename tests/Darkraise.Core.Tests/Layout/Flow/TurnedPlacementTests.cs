using Darkraise.Layout;
using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Layout.Flow;

/// <summary>Alignment, grid areas, subgrids and columns in boxes that run from right to left or downwards.</summary>
[Trait("Category", "Webview")]
public sealed class TurnedPlacementTests
{
    // The places are those of Chrome 150.
    [Theory]
    [InlineData(
        "<div style='writing-mode:vertical-rl;height:70px;font-size:19px;line-height:41px;text-box:trim-both text text'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 19 70, 0.5 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-rl;height:70px;font-size:19px;line-height:41px;text-box:trim-start cap alphabetic'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 29.7 70, 11 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-rl;height:70px;font-size:19px;line-height:41px;text-box:trim-end cap alphabetic'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 26.5 70, -3.5 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-rl;height:70px;font-size:19px;line-height:41px;text-box:trim-start cap text'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 29.7 70, 11 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-rl;height:70px;font-size:19px;line-height:41px;text-box:trim-end cap text'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 30.5 70, 0.5 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-lr;height:70px;font-size:19px;line-height:41px;text-box:trim-both text text'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 19 70, 0.5 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-lr;height:70px;font-size:19px;line-height:41px;text-box:trim-start cap alphabetic'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 26.5 70, -3.5 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-lr;height:70px;font-size:19px;line-height:41px;text-box:trim-end cap alphabetic'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 29.7 70, 11 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-lr;height:70px;font-size:19px;line-height:41px;text-box:trim-start cap text'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 30.5 70, 0.5 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-lr;height:70px;font-size:19px;line-height:41px;text-box:trim-end cap text'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 29.7 70, 11 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-rl;text-orientation:sideways;height:70px;font-size:19px;line-height:41px;text-box:trim-both text text'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 19 70, 0 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-rl;text-orientation:sideways;height:70px;font-size:19px;line-height:41px;text-box:trim-start cap alphabetic'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 30.2 70, 11 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-rl;text-orientation:sideways;height:70px;font-size:19px;line-height:41px;text-box:trim-end cap alphabetic'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 26 70, -4 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-rl;text-orientation:sideways;height:70px;font-size:19px;line-height:41px;text-box:trim-start cap text'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 30.2 70, 11 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-rl;text-orientation:sideways;height:70px;font-size:19px;line-height:41px;text-box:trim-end cap text'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 30 70, 0 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-lr;text-orientation:sideways;height:70px;font-size:19px;line-height:41px;text-box:trim-both text text'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 19 70, 0 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-lr;text-orientation:sideways;height:70px;font-size:19px;line-height:41px;text-box:trim-start cap alphabetic'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 26 70, -4 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-lr;text-orientation:sideways;height:70px;font-size:19px;line-height:41px;text-box:trim-end cap alphabetic'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 30.2 70, 11 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-lr;text-orientation:sideways;height:70px;font-size:19px;line-height:41px;text-box:trim-start cap text'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 30 70, 0 57.02 19 19.02"
    )]
    [InlineData(
        "<div style='writing-mode:vertical-lr;text-orientation:sideways;height:70px;font-size:19px;line-height:41px;text-box:trim-end cap text'>xXx<i>x</i></div>",
        "0 0 800 70, 0 0 30.2 70, 11 57.02 19 19.02"
    )]
    public void Text_boxes_are_trimmed_at_the_sides_of_the_letters(string html, string boxes) =>
        FuzzedLayoutTests.MatchesChrome(html, boxes);

    // The places are those of Chrome 150.
    [Theory]
    [InlineData(
        "<div dir=rtl style='position:relative;width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;inset:0;justify-self:start;align-self:end'></i></div>",
        "0 0 800 100, 0 0 200 100, 160 80 40 20"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;inset:0;justify-self:end'></i></div>",
        "0 0 800 100, 0 0 200 100, 0 0 40 20"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;inset:0;justify-self:center'></i></div>",
        "0 0 800 100, 0 0 200 100, 80 0 40 20"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;inset:0;justify-self:left'></i></div>",
        "0 0 800 100, 0 0 200 100, 0 0 40 20"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;inset:0 30px 0 10px;justify-self:self-start;direction:ltr'></i></div>",
        "0 0 800 100, 0 0 200 100, 10 0 40 20"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;inset-inline-start:15px;justify-self:end'></i></div>",
        "0 0 800 100, 0 0 200 100, 145 0 40 20"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;left:15px;justify-self:start;margin:3px 5px'></i></div>",
        "0 0 800 100, 0 0 200 100, 20 3 40 20"
    )]
    [InlineData(
        "<div dir=rtl style='width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;justify-self:start'></i></div>",
        "0 0 800 100, 0 0 200 100, 160 0 40 20"
    )]
    [InlineData(
        "<div dir=rtl style='width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;justify-self:end'></i></div>",
        "0 0 800 100, 0 0 200 100, 160 0 40 20"
    )]
    [InlineData(
        "<div dir=rtl style='width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;justify-self:center'></i></div>",
        "0 0 800 100, 0 0 200 100, 160 0 40 20"
    )]
    [InlineData(
        "<div dir=rtl style='width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;justify-self:end;margin:2px 7px'></i></div>",
        "0 0 800 100, 0 0 200 100, 153 2 40 20"
    )]
    [InlineData(
        "<div style='position:relative;writing-mode:vertical-rl;width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;inset:0;justify-self:end;align-self:start'></i></div>",
        "0 0 800 100, 0 0 200 100, 160 80 40 20"
    )]
    [InlineData(
        "<div style='position:relative;writing-mode:vertical-rl;width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;inset:0;justify-self:center;align-self:end'></i></div>",
        "0 0 800 100, 0 0 200 100, 0 40 40 20"
    )]
    [InlineData(
        "<div style='position:relative;writing-mode:vertical-lr;width:200px;height:100px'><i style='position:absolute;width:40px;height:20px;inset:0;justify-self:end;align-self:end'></i></div>",
        "0 0 800 100, 0 0 200 100, 160 80 40 20"
    )]
    public void A_positioned_box_stands_by_its_own_alignment_on_the_side_lines_begin(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div dir=rtl style='position:relative;display:grid;grid-template:30px 40px/50px 80px;gap:10px;width:200px'><i style='position:absolute;grid-area:2/2;inset:0'></i></div>",
        "0 0 800 80, 0 0 200 80, 0 40 140 40"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;display:grid;grid-template:30px 40px/50px 80px;gap:10px;width:200px'><i style='position:absolute;grid-area:1/1/3/2;inset:0'></i></div>",
        "0 0 800 80, 0 0 200 80, 150 0 50 80"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;display:grid;grid-template:30px 40px/50px 80px;gap:10px;width:200px'><i style='position:absolute;grid-column:1/2;inset:0;width:20px;height:10px;justify-self:end'></i></div>",
        "0 0 800 80, 0 0 200 80, 150 0 20 10"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;display:grid;grid-template:30px 40px/50px 80px;gap:10px;width:200px'><i style='position:absolute;grid-column:2/3;inset:0;width:20px;height:10px;justify-self:start'></i></div>",
        "0 0 800 80, 0 0 200 80, 120 0 20 10"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;display:grid;grid-template:30px 40px/50px 80px;gap:10px;width:200px'><i style='position:absolute;grid-column:2/auto;inset:0'></i></div>",
        "0 0 800 80, 0 0 200 80, 0 0 140 80"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;display:grid;grid-template:30px 40px/50px 80px;gap:10px;width:200px'><i style='position:absolute;grid-column:auto/2;inset:0'></i></div>",
        "0 0 800 80, 0 0 200 80, 150 0 50 80"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;display:grid;grid-template:30px 40px/50px 80px;gap:10px;width:200px'><i style='position:absolute;grid-area:2/2;width:20px;height:10px'></i></div>",
        "0 0 800 80, 0 0 200 80, 120 40 20 10"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;display:grid;grid-template:30px 40px/50px 80px;gap:10px;width:200px'><i style='position:absolute;grid-area:2/2;width:20px;height:10px;justify-self:end;align-self:end'></i></div>",
        "0 0 800 80, 0 0 200 80, 0 70 20 10"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;display:grid;grid-template:30px 40px/50px 80px;gap:10px;width:200px'><i style='position:absolute;grid-area:2/2;right:5px;width:20px;height:10px'></i></div>",
        "0 0 800 80, 0 0 200 80, 115 40 20 10"
    )]
    [InlineData(
        "<div dir=rtl style='position:relative;display:grid;grid-template:30px 40px/50px 80px;gap:10px;width:200px'><i style='position:absolute;width:20px;height:10px;justify-self:center'></i></div>",
        "0 0 800 80, 0 0 200 80, 90 0 20 10"
    )]
    public void The_grid_area_of_a_positioned_box_is_counted_from_the_right(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div dir=rtl style='display:grid;grid-template-columns:50px 80px 40px;column-gap:10px;width:300px'><div style='display:grid;grid-column:2/4;grid-template-columns:subgrid'><i style='height:10px'></i><i style='height:10px'></i></div></div>",
        "0 0 800 10, 0 0 300 10, 110 0 130 10, 160 0 80 10, 110 0 40 10"
    )]
    [InlineData(
        "<div dir=rtl style='display:grid;grid-template-columns:50px 80px 40px;column-gap:10px;width:300px'><div dir=ltr style='display:grid;grid-column:2/4;grid-template-columns:subgrid;padding:0 5px 0 3px'><i style='height:10px'></i><i style='height:10px'></i></div></div>",
        "0 0 800 10, 0 0 300 10, 110 0 130 10, 113 0 37 10, 160 0 75 10"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:[a] 50px [b] 80px [c] 40px;width:300px'><div dir=rtl style='display:grid;grid-column:1/4;grid-template-columns:subgrid'><i style='height:10px;grid-column:b'></i><i style='height:10px;grid-column:c'></i></div></div>",
        "0 0 800 20, 0 0 300 20, 0 0 170 20, 0 0 50 10, 50 10 80 10"
    )]
    public void A_subgrid_takes_its_tracks_from_the_side_lines_begin(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div dir=rtl style='columns:3;column-gap:10px;width:320px;height:50px;column-fill:auto'><p style='height:50px;margin:0'></p><p style='height:20px;width:30px;margin:0'></p></div>",
        "0 0 800 50, 0 0 320 50, 220 0 100 50, 180 0 30 20"
    )]
    [InlineData(
        "<div dir=rtl style='columns:2;column-gap:20px;width:220px'><p style='height:40px;margin:0'></p><p style='height:40px;margin:0'></p></div>",
        "0 0 800 40, 0 0 220 40, 120 0 100 40, 0 0 100 40"
    )]
    public void Columns_fill_from_the_right(string html, string expected) => FuzzedLayoutTests.MatchesChrome(html, expected);

    [Fact]
    public void The_rules_of_columns_from_the_right_lie_between_them()
    {
        const string Style = "columns:3;column-gap:10px;column-rule:2px solid;width:320px;height:50px;column-fill:auto";
        (_, DocumentLayout layout) = WebUnitLayout.Load(
            $"<!doctype html><body style='margin:0'><div dir=rtl style='{Style}'><p style='height:70px;margin:0'></p></div>"
        );

        BorderItem rule = Assert.Single(layout.Paint().Items.OfType<BorderItem>());

        Assert.Equal(new DisplayRect(214, 0, 2, 50), rule.Bounds);
    }

    [Fact]
    public void The_background_of_a_row_from_the_right_is_one_piece()
    {
        int Backgrounds(string direction) =>
            WebUnitLayout
                .Load(
                    $"<!doctype html><table dir={direction} style='border-spacing:0'><tr style='background:linear-gradient(red,blue)'>"
                        + "<td>a</td><td>b</td><td>c</td></tr></table>"
                )
                .Layout.Paint()
                .Items.Count(item => item is GradientItem);

        Assert.Equal(1, Backgrounds("ltr"));
        Assert.Equal(1, Backgrounds("rtl"));
    }
}
