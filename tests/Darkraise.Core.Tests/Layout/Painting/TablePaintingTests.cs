using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Layout.Painting;

[Trait("Category", "Webview")]
public sealed class TablePaintingTests
{
    // Chrome's table layers: every row group, then every row, then the cells, so a later row's background never covers
    // a cell spanning into it. A group's and a row's backgrounds show in each of their cells.
    [Fact]
    public void Row_backgrounds_paint_before_any_cell()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'><table>
            <tbody id=g style='background:gray'>
            <tr id=r1 style='background:yellow'><td id=a rowspan=2 style='background:green'>a</td><td id=b style='background:blue'>b</td></tr>
            <tr id=r2 style='background:red'><td id=c style='background:black'>c</td></tr>
            </tbody></table>
            """
        );
        Paint.AssertBalanced(list);
        string?[] fills = [.. list.Items.OfType<FillItem>().Select(Paint.Id)];
        Assert.Equal([null, "g", "g", "g", "r1", "r1", "r2", "a", "b", "c"], fills);
    }

    // The table's background and border are its grid's: captions sit outside them.
    [Fact]
    public void A_table_paints_its_grid_area_not_its_captions()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'><table id=t style='background:yellow;border:2px solid black;border-spacing:0'>
            <caption style='height:30px'>c</caption><tr><td style='padding:0;height:20px'>x</td></tr></table>
            """
        );
        FillItem fill = Paint.Single<FillItem>(list, "t");
        BorderItem border = Paint.Single<BorderItem>(list, "t");
        Assert.Equal(30, fill.Bounds.Y);
        Assert.Equal(24, fill.Bounds.Height);
        Assert.Equal(fill.Bounds, border.Bounds);
    }

    // Chrome 150's pixels: a collapsed table's edges at their whole width, the strongest border over a joint, none where one
    // is hidden, all of them under a cell that moves; row backgrounds in the visible cells alone.
    [Theory]
    [InlineData(
        "td { border: 2px solid blue } .r { border-color: red } .g { border-left: 4px solid lime }",
        "<tr><td><td class=g><tr><td class=r colspan=2>",
        """
            bbbbbbggggbbbbbb
            bbbbbbggggbbbbbb
            bb....gggg....bb
            bb....gggg....bb
            bbbbbbggggbbbbbb
            bbbbbbggggbbbbbb
            rr............rr
            rr............rr
            rrrrrrrrrrrrrrrr
            rrrrrrrrrrrrrrrr
            """
    )]
    [InlineData(
        "tr { border-bottom: 1px solid black } td { border-right: 2px solid red }",
        "<tr><td><td><tr><td><td>",
        """
            ....rr....rr
            ....rr....rr
            kkkkrrkkkkrr
            ....rr....rr
            ....rr....rr
            kkkkrrkkkkrr
            """
    )]
    [InlineData(
        "td { border: 2px solid blue } .h { border: 2px hidden red }",
        "<tr><td><td class=h><tr><td><td>",
        """
            bbbbbbb.......
            bbbbbbb.......
            bb............
            bb............
            bbbbbbbb......
            bbbbbbbb....bb
            bb....bb....bb
            bb....bb....bb
            bbbbbbbbbbbbbb
            bbbbbbbbbbbbbb
            """
    )]
    [InlineData(
        "table { border: 3px solid lime } td { border: 1px solid red }",
        "<tr><td><td><tr><td rowspan=2><td><tr><td>",
        """
            ggggggggggggggg
            ggggggggggggggg
            ggggggggggggggg
            ggg....r....ggg
            ggg....r....ggg
            gggrrrrrrrrrggg
            ggg....r....ggg
            ggg....r....ggg
            ggg....rrrrrggg
            ggg....r....ggg
            ggg....r....ggg
            ggggggggggggggg
            ggggggggggggggg
            ggggggggggggggg
            """
    )]
    [InlineData(
        "table { border-collapse: separate; border-spacing: 2px } tr { background: red } tr + tr { background: blue }",
        "<tr><td rowspan=2><td><tr><td>",
        """
            ............
            ............
            ..rrrr..rrrr
            ..rrrr..rrrr
            ..rrrr......
            ..rrrr......
            ..rrrr..bbbb
            ..rrrr..bbbb
            """
    )]
    [InlineData(
        "td { border: 2px solid blue; background: lime } .p { position: relative }",
        "<tr><td class=p><td><tr><td><td class=p>",
        """
            bbbbbbbbbbbbbb
            bbbbbbbbbbbbbb
            bbggggbbggggbb
            bbggggbbggggbb
            bbbbbbbbbbbbbb
            bbbbbbbbbbbbbb
            bbggggbbggggbb
            bbggggbbggggbb
            bbbbbbbbbbbbbb
            bbbbbbbbbbbbbb
            """
    )]
    [InlineData(
        "tr { background: lime } td { border: 2px solid blue } .v { visibility: hidden }",
        "<tr><td class=v><td><tr><td><td>",
        """
            bbbbbbbbbbbbbb
            bbbbbbbbbbbbbb
            bb....bbggggbb
            bb....bbggggbb
            bbbbbbbbbbbbbb
            bbbbbbbbbbbbbb
            bbggggbbggggbb
            bbggggbbggggbb
            bbbbbbbbbbbbbb
            bbbbbbbbbbbbbb
            """
    )]
    [InlineData(
        "table { border: 6px solid lime } .b { border-right: 4px solid blue }",
        "<tr><td class=b rowspan=2><tr><td>",
        """
            gggggggggggggggggggggggg
            gggggggggggggggggggggggg
            gggggggggggggggggggggggg
            ggggggggggbbbbgggggggggg
            ggggggggggbbbbgggggggggg
            ggggggggggbbbbgggggggggg
            gggggg....bbbb....gggggg
            gggggg....bbbb....gggggg
            gggggggggggggggggggggggg
            gggggggggggggggggggggggg
            gggggggggggggggggggggggg
            gggggggggggggggggggggggg
            gggggggggggggggggggggggg
            gggggggggggggggggggggggg
            """
    )]
    [InlineData(
        "tbody { border-bottom: 2px solid red } td { border-right: 2px solid blue }",
        "<tbody><tr><td><td><tbody><tr><td><td>",
        """
            ....bb....bb
            ....bb....bb
            rrrrbbrrrrbb
            rrrrbbrrrrbb
            ....bb....bb
            ....bb....bb
            rrrrbbrrrrbb
            rrrrbbrrrrbb
            """
    )]
    [InlineData(
        ".k { border-left: 2px solid blue; border-top: 2px solid red }",
        "<tbody><tr><td><td><tbody><tr><td class=k><td>",
        """
            ......
            ......
            bbrrrr
            bbrrrr
            bb....
            bb....
            """
    )]
    [InlineData(
        ".k { border-left: 2px solid blue; border-top: 2px solid red }",
        "<tbody><tr><td><td><tr><td class=k><td>",
        """
            ......
            ......
            rrrrrr
            rrrrrr
            bb....
            bb....
            """
    )]
    [InlineData(
        "tr { background: red } td { border: 2px solid transparent } .p { position: relative }",
        "<tr><td class=p><td>",
        """
            .............
            .......rrrrrr
            ..rrrr.rrrrrr
            ..rrrr.rrrrrr
            .......rrrrrr
            """
    )]
    [InlineData(
        "table { height: 18px } td { border: 2px solid blue }",
        "<thead><tr><td><td></thead><tbody></tbody><tfoot><tr><td><td></tfoot>",
        """
            bbbbbbbbbbbbbb
            bbbbbbbbbbbbbb
            bb....bb....bb
            bb....bb....bb
            bbbbbbbbbbbbbb
            bbbbbbbbbbbbbb
            ..............
            ..............
            ..............
            ..............
            ..............
            ..............
            ..............
            ..............
            bb....bb....bb
            bb....bb....bb
            bbbbbbbbbbbbbb
            bbbbbbbbbbbbbb
            """
    )]
    [InlineData(
        "table { height: 16px } td { border: 2px solid blue }",
        "<thead><tr><td><td></thead><tbody></tbody>",
        """
            bbbbbbbbbbbbbb
            bbbbbbbbbbbbbb
            bb....bb....bb
            bb....bb....bb
            bbbbbbbbbbbbbb
            bbbbbbbbbbbbbb
            ..............
            """
    )]
    public void A_table_has_Chromes_pixels(string css, string rows, string pixels)
    {
        (_, DisplayList list) = Paint.Load(
            "<!doctype html><style>body { margin: 0 } table { border-collapse: collapse; border-spacing: 0 } "
                + $"td {{ width: 4px; height: 2px; padding: 0; font-size: 0; line-height: 0 }} {css}</style><table>{rows}</table>"
        );
        Paint.AssertBalanced(list);
        string[] expected = pixels.ReplaceLineEndings("\n").Split('\n');
        Assert.Equal(expected, Pixels(list, expected[0].Length, expected.Length));
    }

    // Solid edges in a row are one line. Dashes start anew at every joint, as in Chrome, and a table that is not shown has no
    // edges, whatever its cells ask for.
    [Theory]
    [InlineData("td { border: 2px solid }", 6)]
    [InlineData("td { border: 2px dashed }", 12)]
    [InlineData("table { visibility: hidden } td { border: 2px solid; visibility: visible }", 0)]
    public void A_collapsed_table_paints_lines(string css, int count)
    {
        (_, DisplayList list) = Paint.Load(
            $"<style>table {{ border-collapse: collapse }} {css}</style><table><tr><td>a<td>b<tr><td>c<td>d</table>"
        );
        Assert.Equal(count, list.Items.OfType<BorderItem>().Count());
    }

    // Where edges of one translucent border meet, both cover the joint: it is darker, as in Chrome.
    [Fact]
    public void Translucent_edges_overlap_at_their_joints()
    {
        (_, DisplayList list) = Paint.Load(
            "<!doctype html><body style='margin:0'><table style='border-collapse:collapse'>"
                + "<tr><td style='border:4px solid rgba(0,0,255,.4);padding:0;width:10px;height:10px'></table>"
        );
        DisplayRect[] lines = [.. list.Items.OfType<BorderItem>().Select(line => line.Bounds)];
        Assert.Equal([new(0, 0, 4, 18), new(0, 0, 18, 4), new(14, 0, 4, 18), new(0, 14, 18, 4)], lines.OrderBy(Place));
        static float Place(DisplayRect line) => (line.X + line.Y) * 2 + (line.Width > line.Height ? 1 : 0) + line.Y / 100;
    }

    // A table's overflow is cut at its border box, collapsed borders and a caption being its content, and with rounded corners
    // inside the border its own style asks for.
    [Theory]
    [InlineData("border-collapse:collapse;border:6px solid;overflow:hidden", 0, 0, 0)]
    [InlineData("border-collapse:collapse;border:6px solid;overflow:hidden;border-radius:12px", 0, 6, 6)]
    [InlineData("border-spacing:0;border:6px solid;overflow:hidden", 0, 6, 0)]
    [InlineData("border-spacing:0;border:6px solid;overflow:hidden", 10, 0, 0)]
    public void A_table_clips_what_overflows_it(string style, float caption, float inset, float radius)
    {
        (_, DisplayList list) = Paint.Load(
            $"<!doctype html><body style='margin:0'><table id=t style='{style}'>"
                + (caption > 0 ? $"<caption style='height:{caption}px'></caption>" : "")
                + "<tr><td style='width:50px;height:30px;padding:0'>a</table>"
        );
        PushScrollItem[] clips = [.. list.Items.OfType<PushScrollItem>().Where(item => Paint.Id(item) == "t")];
        var bounds = new DisplayRect(inset, inset, 62 - 2 * inset, 42 + caption - 2 * inset);
        Assert.NotEmpty(clips);
        Assert.All(clips, clip => Assert.Equal((bounds, radius), (clip.Viewport, clip.Radii.TopLeft.X)));
    }

    // The fills, borders and clips of a list on whole pixels, each colour by its letter.
    private static string[] Pixels(DisplayList list, int width, int height)
    {
        var pixels = new char[height][];
        for (int y = 0; y < height; y++)
            pixels[y] = [.. Enumerable.Repeat('.', width)];
        var clips = new Stack<DisplayRect>([new DisplayRect(0, 0, width, height)]);
        foreach (DisplayItem item in list.Items)
        {
            switch (item)
            {
                case FillItem { Element: not null } fill:
                    Fill(fill.Bounds, fill.Color);
                    break;
                case BorderItem { Bounds: var box } border:
                    Fill(box with { Height = border.Top.Width }, border.Top.Color);
                    Fill(box with { X = box.Right - border.Right.Width, Width = border.Right.Width }, border.Right.Color);
                    Fill(box with { Y = box.Bottom - border.Bottom.Width, Height = border.Bottom.Width }, border.Bottom.Color);
                    Fill(box with { Width = border.Left.Width }, border.Left.Color);
                    break;
                case PushClipItem clip:
                    clips.Push(clip.Bounds);
                    break;
                case PopItem:
                    clips.Pop();
                    break;
            }
        }
        return [.. pixels.Select(line => new string(line))];

        void Fill(DisplayRect rect, DisplayColor color)
        {
            char letter = (color.R, color.G, color.B) switch
            {
                (1, 0, 0) => 'r',
                (0, 1, 0) => 'g',
                (0, 0, 1) => 'b',
                _ => 'k',
            };
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                if (Holds(rect, x, y) && clips.All(clip => Holds(clip, x, y)))
                    pixels[y][x] = letter;
        }

        // An edge on the middle of a pixel goes up to the next one, as the painter puts it.
        static bool Holds(DisplayRect rect, int x, int y) =>
            x >= Edge(rect.X) && x < Edge(rect.Right) && y >= Edge(rect.Y) && y < Edge(rect.Bottom);
        static float Edge(float value) => MathF.Floor(value + 0.5f);
    }
}
