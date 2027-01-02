using System.Numerics;
using Darkraise.Css;
using Darkraise.Documents.Rendering;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Layout.Paging;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.FontCollections;
using Darkraise.Web;
using Darkraise.Web.Fonts;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>Pages as strips of a sheet, along which items of a display list come once each.</summary>
public sealed class PageStripTests
{
    // Counts what is drawn, wherever that is.
    private sealed class CountingSurface : PageSurface
    {
        internal Dictionary<string, int> Texts { get; } = [];

        internal int Fills { get; private set; }

        internal int Clips { get; private set; }

        internal override void Fill(GraphicsPath path, Paint paint, FillRule rule = FillRule.NonZero) => Fills++;

        internal override void DrawText(string text, PlacedRun run, PointD origin, Paint? paint) =>
            Texts[text] = Texts.GetValueOrDefault(text) + 1;

        internal override void Save() { }

        internal override void Restore() { }

        internal override void Transform(Matrix3x2D matrix) { }

        internal override void Clip(GraphicsPath path, FillRule rule = FillRule.NonZero) => Clips++;

        internal override void Stroke(GraphicsPath path, Stroke stroke, Paint paint) { }

        internal override void DrawImage(WebImageFrame frame, string? location, RectD place, ImageSampling sampling) { }

        internal override void BeginGroup(double opacity, PaintBlend blend) { }

        internal override void EndGroup() { }
    }

    private static readonly DisplayColor Black = new(0, 0, 0, 1);

    [Theory]
    [InlineData(nameof(WritingMode.Horizontal), "5 10 30 20", "10 30", "5 10 30 20")]
    [InlineData(nameof(WritingMode.VerticalRl), "5 10 30 20", "65 95", "5 10 30 20")]
    [InlineData(nameof(WritingMode.VerticalLr), "5 10 30 20", "5 35", "5 10 30 20")]
    public void A_rectangle_has_its_ends_on_the_way_of_the_pages(string modeName, string rect, string span, string back)
    {
        var mode = Enum.Parse<WritingMode>(modeName);
        var axis = new PageAxis(mode, 100);
        float[] sides = [.. rect.Split(' ').Select(float.Parse)];
        var box = new DisplayRect(sides[0], sides[1], sides[2], sides[3]);

        (float from, float to) = axis.SpanOf(box);
        DisplayRect again = axis.IsVertical ? axis.RectOf(from, to, box.Y, box.Height) : axis.RectOf(from, to, box.X, box.Width);

        Assert.Equal(span, $"{from} {to}");
        Assert.Equal(back, $"{again.X} {again.Y} {again.Width} {again.Height}");
        Assert.Equal(from, axis.PlaceOf(mode == WritingMode.VerticalRl ? new(box.Right, box.Bottom) : new(box.X, box.Y)));
    }

    // Lines of 7 pixels on strips of 50, some of whose middles are on the end of a page. One after the other they stand in
    // groups that turn them as the lines of a vertical page are, far from the first page too.
    [Theory]
    [InlineData(nameof(WritingMode.VerticalRl), 0)]
    [InlineData(nameof(WritingMode.VerticalLr), 0)]
    [InlineData(nameof(WritingMode.VerticalRl), 1_200_000)]
    [InlineData(nameof(WritingMode.VerticalLr), 1_200_000)]
    public void Each_line_is_drawn_on_one_page(string modeName, int skipped)
    {
        var mode = Enum.Parse<WritingMode>(modeName);
        FontCollectionBuilder builder = new();
        builder.AddFile(RepositoryFiles.Path("tests/assets/verification/conformance/fonts/cases/truetype/noto-sans-regular.ttf"));
        var measurer = new ShapedTextMeasurer(builder.Build());
        FontHandle font = measurer.ResolveFont(new FontQuery(["Noto Sans"], 6, 400, FontSlant.Normal));
        float ascent = measurer.GetMetrics(font).Ascent;
        const int Count = 60;
        const float Width = 300.3f;
        var items = new List<DisplayItem>();
        for (int i = 0; i < Count; i++)
        {
            float middle = skipped + 3 + 7.1f * i;
            float x = mode == WritingMode.VerticalRl ? Width - middle : middle;
            // Turned by 90 degrees, a place over the baseline is at the right of it.
            items.Add(new PushTransformItem(null, new Matrix3x2(0, 1, -1, 0, x - ascent / 3, 20)));
            items.Add(new TextRunItem(null, $"{i}", font, 0, 0, [.. $"{i}".Select(_ => 3f)], Black));
            items.Add(PopItem.Instance);
        }

        float[] tops = [0, .. Enumerable.Range(0, 11).Select(page => skipped + 49.7f * page)];
        var axis = new PageAxis(mode, Width);
        var pages = new PageItems(items, tops, false, _ => ascent, TestContext.Current.CancellationToken, axis);
        var surface = new CountingSurface();
        for (int page = 0; page + 1 < tops.Length; page++)
        {
            DisplayRect part = axis.RectOf(tops[page], tops[page + 1], 0, 200);
            PagePainter.Paint(pages, page, part, false, surface, measurer, null, 1, TestContext.Current.CancellationToken);
        }

        Assert.Equal(Count, surface.Texts.Count);
        Assert.All(surface.Texts, text => Assert.Equal(1, text.Value));
    }

    // Three pages of 50: what lies on one, goes on over two, reaches over an end by a hair, and is past the last.
    [Theory]
    [InlineData(10, 20, "0", 0)]
    [InlineData(30, 40, "0 1", 2)]
    [InlineData(20, 31, "0", 0)]
    [InlineData(49, 30, "1", 0)]
    [InlineData(160, 30, "", 0)]
    public void Boxes_are_cut_at_the_ends_of_vertical_pages(float from, float length, string expected, int clips)
    {
        foreach (WritingMode mode in new[] { WritingMode.VerticalRl, WritingMode.VerticalLr })
        {
            var axis = new PageAxis(mode, 50);
            var items = new PageItems(
                [new FillItem(null, axis.RectOf(from, from + length, 5, 1000), default, Black)],
                [0, 50, 100, 150],
                false,
                _ => 0,
                TestContext.Current.CancellationToken,
                axis
            );
            var shown = new List<int>();
            int cuts = 0;
            for (int page = 0; page < 3; page++)
            {
                var surface = new CountingSurface();
                PagePainter.Paint(
                    items,
                    page,
                    axis.RectOf(50 * page, 50 * (page + 1), 0, 100),
                    false,
                    surface,
                    null!,
                    null,
                    1,
                    TestContext.Current.CancellationToken
                );
                if (surface.Fills > 0)
                    shown.Add(page);
                cuts += surface.Clips;
            }

            Assert.Equal(expected, string.Join(' ', shown));
            Assert.Equal(clips, cuts);
        }
    }
}
