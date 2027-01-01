using System.Numerics;
using Darkraise.Layout;
using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Layout.Painting;

// CSS Backgrounds 3 §5: a picture of 30 by 30, or a gradient, around a box of 100 by 80 with a border of 10 pixels.
[Trait("Category", "Webview")]
public sealed class BorderImageTests
{
    private static DisplayList Load(string style, bool isKnown = true) =>
        Paint
            .Load(
                $"<body style='margin:0'><div id=b style='width:80px;height:60px;border:10px solid red;{style}'></div>",
                background: isKnown ? new ImageSize(30, 30) : null
            )
            .List;

    // Where each picture shows, and which part of it: the clip around it, and that clip in the picture's own pixels.
    private static List<string> Parts(DisplayList list)
    {
        var parts = new List<string>();
        var around = new List<DisplayItem>();
        foreach (DisplayItem item in list.Items)
        {
            if (item is PopItem)
                around.RemoveAt(around.Count - 1);
            else if (item is PushClipItem or PushTransformItem)
                around.Add(item);
            if (item is not (ImageItem or GradientItem))
                continue;
            DisplayRect shown = around.OfType<PushClipItem>().Last().Bounds;
            Assert.True(Matrix3x2.Invert(around.OfType<PushTransformItem>().Single().Transform, out Matrix3x2 back));
            Vector2 start = Vector2.Transform(new(shown.X, shown.Y), back);
            Vector2 end = Vector2.Transform(new(shown.Right, shown.Bottom), back);
            parts.Add(
                FormattableString.Invariant(
                    $"{shown.X:0.##} {shown.Y:0.##} {shown.Width:0.##} {shown.Height:0.##} of {start.X:0.#} {start.Y:0.#} {end.X - start.X:0.#} {end.Y - start.Y:0.#}"
                )
            );
        }
        return parts;
    }

    [Fact]
    public void A_picture_is_cut_in_nine_and_stretched_over_the_border()
    {
        DisplayList list = Load("border-image:url(a.png) 12 fill");
        Assert.Equal(
            [
                "0 0 10 10 of 0 0 12 12",
                "90 0 10 10 of 18 0 12 12",
                "90 70 10 10 of 18 18 12 12",
                "0 70 10 10 of 0 18 12 12",
                "10 0 80 10 of 12 0 6 12",
                "10 70 80 10 of 12 18 6 12",
                "0 10 10 60 of 0 12 12 6",
                "90 10 10 60 of 18 12 12 6",
                "10 10 80 60 of 12 12 6 6",
            ],
            Parts(list)
        );
        Assert.Empty(list.Items.OfType<BorderItem>());
        Paint.AssertBalanced(list);
    }

    // Where the pictures of the top edge start: in whole pixels, so that no line shows between two.
    [Theory]
    [InlineData("url(a.png) 10 repeat", "5 15 25 35 45 55 65 75 85")]
    [InlineData("url(a.png) 10 / 12px repeat", "8 20 32 44 56 68 80")]
    [InlineData("url(a.png) 10 / 12px round", "12 25 37 50 63 75")]
    [InlineData("url(a.png) 10 / 12px space", "13 25 38 50 63 75")]
    public void Edges_repeat(string image, string expected)
    {
        IEnumerable<string[]> top = Parts(Load($"border-image:{image} stretch")).Skip(4).Select(part => part.Split(' '));
        Assert.Equal(expected, string.Join(' ', top.Where(part => part[1] == "0" && part[6] == "0").Select(part => part[0])));
    }

    [Theory]
    // Widths: a length, a number of border widths, a percentage of the area, the slice's own size; shrunk together where two
    // that face each other have no room.
    [InlineData("url(a.png) 10 / 20px 5px", "0 0 5 20 of 0 0 10 10")]
    [InlineData("url(a.png) 10 / 2", "0 0 20 20 of 0 0 10 10")]
    [InlineData("url(a.png) 10 / 25%", "0 0 25 20 of 0 0 10 10")]
    [InlineData("url(a.png) 15 / auto", "0 0 15 15 of 0 0 15 15")]
    [InlineData("url(a.png) 10 / 80px", "0 0 40 40 of 0 0 10 10")]
    // Outsets, percentages of the picture, and a picture of two pixels for each of the page's, whose slices count the page's.
    [InlineData("url(a.png) 10 / 1 / 5px 1", "-10 -5 10 10 of 0 0 10 10")]
    [InlineData("url(a.png) 20% 50%", "0 0 10 10 of 0 0 15 6")]
    [InlineData("url(a.png) 99", "0 0 10 10 of 0 0 30 30")]
    [InlineData("image-set(url(a.png) 2x) 10", "0 0 10 10 of 0 0 10 10")]
    [InlineData("linear-gradient(red, blue) 1", "0 0 10 10 of 0 0 1 1")]
    public void The_first_corner(string image, string expected) =>
        Assert.Equal(expected, Parts(Load($"border-image:{image}"))[0]);

    [Fact]
    public void A_border_stays_while_its_picture_is_not_known()
    {
        DisplayList list = Load("border-image:url(a.png) 10", isKnown: false);
        Assert.Single(list.Items.OfType<BorderItem>());
        Assert.Empty(list.Items.OfType<ImageItem>());
    }

    [Theory]
    [InlineData("border-style:none;border-image:linear-gradient(red, blue) 1", 0)]
    [InlineData("border-style:none;border-image:linear-gradient(red, blue) 1 / 4px", 8)]
    public void A_picture_needs_a_width_and_no_border_style(string style, int count) =>
        Assert.Equal(count, Parts(Load(style)).Count);

    [Fact]
    public void Pictures_past_the_limit_are_stretched()
    {
        DisplayList list = Load("width:30000px;height:3000px;border-image:url(a.png) 10 fill / 10px repeat");
        Assert.True(Parts(list).Count <= 2048);
    }

    // The pictures are a twentieth of a pixel wide, so that the first has no pixel of its own.
    [Fact]
    public void The_stops_of_a_gradient_take_room_wherever_it_first_shows()
    {
        Assert.Equal(998 * 32, LeastRoom(500) - LeastRoom(1));

        static long LeastRoom(int pairs)
        {
            string stops = string.Join(',', Enumerable.Repeat("red,blue", pairs));
            (_, DocumentLayout layout) = WebUnitLayout.Load(
                "<body style='margin:0'><div style='width:4px;height:79px;border:0 solid;border-top-width:1px;"
                    + $"border-image:linear-gradient({stops}) 100% 0 0 0 / 1px 0 0 0 repeat'></div>"
            );
            (long least, long most) = (0, 1_000_000);
            while (least < most)
            {
                long room = (least + most) / 2;
                if (layout.Paint(room).Cut == DisplayListCut.None)
                    most = room;
                else
                    least = room + 1;
            }
            return least;
        }
    }
}
