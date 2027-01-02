using System.Globalization;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Tests.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Painting;

/// <summary>What lines and fields from right to left paint. The box font's letters are as wide as they are high.</summary>
[Trait("Category", "Webview")]
public sealed class RightToLeftPaintingTests
{
    private const string Style = "<style>body { margin: 0 } p, div { margin: 0; font: 16px WebBox; width: 400px }</style>";

    private static (HtmlDocument Document, DocumentLayout Layout, LayoutBox Box) Load(string html, string levels)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(Style + html);
        return (document, layout, HandMadeLines.Reorder(layout, document.GetElementById("p")!, levels));
    }

    private static string Runs(DisplayList list) =>
        string.Join(
            " | ",
            list.Items.OfType<TextRunItem>()
                .Select(run =>
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{run.Text} {run.X:0.#}+{run.Width:0.#}{(run.Context is { IsRightToLeft: true } ? " rtl" : "")}"
                    )
                )
        );

    [Fact]
    public void Each_level_is_a_run_at_its_own_place()
    {
        (_, DocumentLayout layout, _) = Load("<p id=p>ab \u05D0\u05D1\u05D2 cd</p>", "000111000");

        Assert.Equal("ab  0+48 | \u05D0\u05D1\u05D2 48+48 rtl |  cd 96+48", Runs(layout.Paint()));
    }

    [Fact]
    public void A_run_from_right_to_left_keeps_its_advances_and_offsets_in_the_order_of_the_text()
    {
        (_, DocumentLayout layout, LayoutBox box) = Load("<p id=p>\u05D0\u05D1\u05D2</p>", "111");
        box.PlacedAdvances![0] = 30;

        TextRunItem run = Assert.Single(layout.Paint().Items.OfType<TextRunItem>());

        Assert.Equal([30, 16, 16], run.Advances);
        Assert.Equal([0, 1, 2], run.Offsets!);
    }

    [Fact]
    public void A_run_brings_the_letters_it_joins()
    {
        // The letters of one Arabic word in two boxes.
        (_, DocumentLayout layout, _) = Load("<p id=p>\u0628\u0628<b>\u0628</b></p>", "111");

        TextRunItem[] runs = [.. layout.Paint().Items.OfType<TextRunItem>()];

        Assert.Equal(("", "\u0628"), (runs[0].Context!.Before, runs[0].Context!.After));
        Assert.Equal(("\u0628\u0628", ""), (runs[1].Context!.Before, runs[1].Context!.After));
    }

    [Fact]
    public void A_line_from_left_to_right_has_no_context()
    {
        (_, DocumentLayout layout) = WebUnitLayout.Load(Style + "<p>ab<b>c</b></p>");

        Assert.All(layout.Paint().Items.OfType<TextRunItem>(), run => Assert.Null(run.Context));
    }

    // Letters of ever changing direction make a run each.
    [Fact]
    public void The_runs_of_a_line_count_against_the_size_of_the_list()
    {
        const int Letters = 20_000;
        (_, DocumentLayout layout, _) = Load(
            $"<p id=p style='white-space: nowrap'>{string.Concat(Enumerable.Repeat("a\u05D0", Letters / 2))}</p>",
            string.Concat(Enumerable.Repeat("01", Letters / 2))
        );

        Assert.Equal(Letters, layout.Paint().Items.OfType<TextRunItem>().Count());
        DisplayList cut = layout.Paint(most: 1_000_000);
        Assert.Equal(DisplayListCut.Size, cut.Cut);
        Assert.InRange(cut.Items.OfType<TextRunItem>().Count(), 1_000, 1_000_000 / LayoutLimits.BytesPerDisplayItem);
    }

    // What is left of a cut run stands at its right for one from right to left whose end is hidden, and at its right too for one
    // from left to right whose beginning is.
    [Theory]
    [InlineData("\u05D0\u05D1\u05D2\u05D3", "1111", 0, 3, "\u05D0\u05D1\u05D2 16+48 rtl")]
    [InlineData("\u05D0\u05D1\u05D2\u05D3", "1111", 2, 4, "\u05D2\u05D3 0+32 rtl")]
    [InlineData("abcd", "2222", 1, 4, "bcd 16+48")]
    [InlineData("abcd", "2222", 0, 2, "ab 0+32")]
    [InlineData("abcd", "2222", 2, 2, "")]
    public void An_ellipsis_leaves_the_letters_where_they_were(string text, string levels, int from, int to, string expected)
    {
        (_, DocumentLayout layout, LayoutBox box) = Load($"<p id=p>{text}</p>", levels);
        box.Lines![0].Shown = [(from, to)];

        Assert.Equal(expected, Runs(layout.Paint()));
    }

    [Fact]
    public void An_ellipsis_hides_the_boxes_it_leaves_nothing_of()
    {
        const string Block = "<i style='display: inline-block; width: 20px; height: 10px; background: red'></i>";
        (_, DocumentLayout layout, LayoutBox box) = Load($"<p id=p>\u05D0{Block}\u05D1</p>", "111");
        LineBox line = box.Lines![0];
        line.EllipsisAt = 1;
        line.Shown = [.. line.Fragments.Select(f => f.Kind == LineFragmentKind.Atomic ? (f.Start, f.Start) : (f.Start, f.End))];

        Assert.DoesNotContain(layout.Paint().Items.OfType<FillItem>(), fill => fill.Element is { LocalName: "i" });
        line.Shown = null;
        line.EllipsisAt = -1;
        Assert.Single(layout.Paint().Items.OfType<FillItem>(), fill => fill.Element is { LocalName: "i" });
    }

    [Fact]
    public void Small_capitals_go_from_the_right()
    {
        (_, DocumentLayout layout, _) = Load("<p id=p style='font-variant-caps: small-caps'>Abc(</p>", "1111");

        string runs = Runs(layout.Paint());

        // 16 px for A and the bracket, 11 for the small ones.
        Assert.Equal("A 38+16 rtl | BC 16+22 rtl | ( 0+16 rtl", runs);
    }

    [Fact]
    public void Lines_and_shadows_go_with_their_run()
    {
        (_, DocumentLayout layout, _) = Load("<p id=p style='text-decoration: underline'>ab<b>\u05D0\u05D1</b></p>", "0011");

        IEnumerable<string> lines = layout
            .Paint()
            .Items.OfType<DecorationItem>()
            .Select(line => string.Create(CultureInfo.InvariantCulture, $"{line.Bounds.X:0.#}+{line.Bounds.Width:0.#}"));

        Assert.Equal(["0+32", "32+32"], lines);
    }

    [Theory]
    [InlineData((byte)BoxSides.Right, (byte)BoxSides.Left)]
    [InlineData((byte)BoxSides.None, (byte)BoxSides.Both)]
    public void An_inline_box_has_the_edges_of_its_sides(byte first, byte second)
    {
        BoxSides[] given = [(BoxSides)first, (BoxSides)second];
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            Style + "<p><b id=b style='border: solid; border-width: 1px 2px 3px 4px'>ab<br>cd</b></p>"
        );
        layout.BoxOf(document.GetElementById("b")!)!.FragmentSides = [.. given];

        BorderItem[] borders = [.. layout.Paint().Items.OfType<BorderItem>()];

        Assert.Equal(2, borders.Length);
        foreach ((BorderItem border, BoxSides sides) in borders.Zip(given))
            Assert.Equal(
                ((sides & BoxSides.Left) != 0 ? 4 : 0, (sides & BoxSides.Right) != 0 ? 2 : 0),
                (border.Left.Width, border.Right.Width)
            );
    }

    [Theory]
    [InlineData("ltr", MarkerShape.DisclosureClosed)]
    [InlineData("rtl", MarkerShape.DisclosureClosedLeft)]
    public void A_closed_triangle_points_along_the_line(string direction, MarkerShape expected)
    {
        (_, DisplayList list) = Paint.Load($"<details dir={direction}><summary>x</summary>y</details>");

        Assert.Equal(expected, Assert.Single(list.Items.OfType<MarkerItem>()).Shape);
    }

    // The lines of the columns as a table from right to left has them: the first one at the right.
    [Fact]
    public void The_borders_of_a_row_begin_at_its_right_end()
    {
        const string Html =
            "<table id=t style='border-collapse: collapse; margin: 0'><tr><td style='width: 30px; border: 4px solid red'><td style='width: 50px'></table>";
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(Style + Html);
        LayoutBox table = layout.BoxOf(document.GetElementById("t")!)!;
        string before = Borders(layout, item => item.Bounds);

        float[] lines = table.Table!.ColumnLines;
        table.Flow = Darkraise.Css.StyleFlow.RightToLeft;
        table.Table.ColumnLines = [.. lines.Select(x => table.Width - x)];
        string after = Borders(layout, item => item.Bounds with { X = table.Width - item.Bounds.Right });

        Assert.Equal(before, after);

        static string Borders(DocumentLayout layout, Func<BorderItem, DisplayRect> place) =>
            string.Join(" | ", layout.Paint().Items.OfType<BorderItem>().Select(place).Select(r => $"{r}"));
    }
}
