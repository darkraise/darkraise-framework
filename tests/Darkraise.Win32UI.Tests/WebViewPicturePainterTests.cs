using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Css;
using Darkraise.Imaging.Testing;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Web;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Graphics;
using static Darkraise.Win32UI.Tests.WebViewPainting;
using Color = Darkraise.Win32UI.Graphics.Color;
using CornerRadius = Darkraise.Layout.Painting.CornerRadius;

namespace Darkraise.Win32UI.Tests;

public sealed class WebViewPicturePainterTests
{
    [Fact]
    public void An_image_draws_its_pixels_over_its_destination_clipped_to_its_content_box()
    {
        using var page = new Page(
            $"<img id=a src='{RedPixels}' style='display:block;width:40px;height:20px;object-fit:contain'>"
                + $"<img id=b src='{RedPixels}' style='display:block;width:8px;height:8px;image-rendering:pixelated'>"
        );

        Assert.Empty(page.Paint().Images);
        page.Settle();
        RecordingDrawingContext context = page.Paint();

        ImageItem a = page.Item<ImageItem>("a");
        RecordingDrawingContext.RecordedImage[] images = [.. context.Images];
        Assert.Equal(2, images.Length);
        Assert.Equal((2, 2, BitmapInterpolation.Linear), (images[0].PixelWidth, images[0].PixelHeight, images[0].Interpolation));
        Assert.Equal(
            (a.Destination.X, a.Destination.Y, a.Destination.Width),
            (images[0].DestX, images[0].DestY, images[0].DestW)
        );
        Assert.Equal((a.Clip.X, a.Clip.Y, a.Clip.Width, a.Clip.Height), images[0].ActiveClip);
        Assert.Equal(BitmapInterpolation.NearestNeighbor, images[1].Interpolation);
    }

    // The image store rents its arrays: a new picture can lie in the array of an old one, which the backend still holds.
    [Fact]
    public void An_array_that_holds_a_new_picture_is_uploaded_again()
    {
        using var page = new Page($"<img src='{TallPicture(2)}' style='width:40px;height:20px'>");
        page.Paint();
        page.Settle();
        var context = new RecordingDrawingContext();
        void Paint(IDrawingContext to) => page.Painter.Paint(to, page.List, page.Web.Images, new WebPaintOptions());

        Paint(context);
        Paint(context);

        byte[] shown = context.Images[^1].Pixels!;
        Assert.Same(shown, Assert.Single(context.WholeImageRefreshes));

        var other = new RecordingDrawingContext();
        Paint(other);
        Paint(context);

        Assert.Single(other.WholeImageRefreshes);
        Assert.Equal(2, context.WholeImageRefreshes.Count);

        page.Web.LoadHtml(Sheet + $"<img src='{TallPicture(2, 7)}' style='width:40px;height:20px'>", AppContext.BaseDirectory);
        page.Settle();
        Paint(context);
        page.Settle();
        Paint(context);

        Assert.Equal(3, context.WholeImageRefreshes.Count);
        Assert.Same(context.Images[^1].Pixels, context.WholeImageRefreshes[^1]);
    }

    // 24-bit rows bottom up, each in the colour (row mod 256, row / 256, blue).
    private static string TallPicture(int height, byte blue = 0)
    {
        byte[] file = new byte[54 + 4 * height];
        "BM"u8.CopyTo(file);
        BitConverter.TryWriteBytes(file.AsSpan(2), file.Length);
        file[10] = 54;
        file[14] = 40;
        file[18] = 1;
        BitConverter.TryWriteBytes(file.AsSpan(22), height);
        file[26] = 1;
        file[28] = 24;
        for (int y = 0; y < height; y++)
        {
            int at = 54 + 4 * (height - 1 - y);
            (file[at], file[at + 1], file[at + 2]) = (blue, (byte)(y / 256), (byte)y);
        }
        return "data:image/bmp;base64," + Convert.ToBase64String(file);
    }

    [Fact]
    public void A_picture_longer_than_a_bitmap_may_be_is_drawn_in_pieces()
    {
        const int height = 20_000;
        using var page = new Page($"<img id=a src='{TallPicture(height)}' style='display:block;width:1px;height:{height}px'>");
        page.Paint();
        page.Settle();
        Assert.True(page.Web.ScrollBy(0, 8100));
        page.Settle();

        RecordingDrawingContext context = page.Paint();

        Assert.Equal(2, context.Images.Count);
        Assert.Equal([(1, 4100), (1, 4100)], context.Images.Select(piece => (piece.PixelWidth, piece.PixelHeight)));
        RecordingDrawingContext.RecordedClip[] clips = [.. context.ClipsF.TakeLast(2)];
        // The view shows the picture from 8100 on: the second piece ends, and the third starts, at its row 8192.
        Assert.Equal([(-4004f, 4096f), (92f, 4096f)], clips.Select(clip => (clip.Y, clip.H)));
        foreach (RecordingDrawingContext.RecordedImage piece in context.Images)
        {
            int row = (int)(8100 + piece.DestY);
            Assert.Equal(piece.PixelHeight, piece.DestH);
            Assert.Equal((byte)row, piece.Pixels![2]);
            Assert.Equal((byte)(row / 256), piece.Pixels[1]);
        }
    }

    // Two smooth clips that share a pixel let the page show through it, so hard ones cut the pieces between whole pixels.
    [Theory]
    [InlineData(20_000, 8100, 93)]
    [InlineData(2_000, 300, 110)]
    public void Pieces_that_meet_inside_a_device_pixel_are_cut_at_one_whole_pixel(int height, int scroll, float cut)
    {
        string picture = $"<img src='{TallPicture(20_000)}' style='display:block;width:1px;height:{height}px'>";
        using var page = new Page($"<div style='transform:translateY(.5px)'>{picture}</div>");
        page.Paint();
        page.Settle();
        Assert.True(page.Web.ScrollBy(0, scroll));
        page.Settle();

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedImage[] pieces = [.. context.Images];
        RecordingDrawingContext.RecordedClip[] clips = [.. context.ClipsF.TakeLast(2)];
        Assert.Equal(2, pieces.Length);
        Assert.All(clips, clip => Assert.True(clip.Aliased));
        Assert.Equal((cut, cut), (MathF.Round(clips[0].Y + clips[0].H, 2), MathF.Round(clips[1].Y, 2)));
        // The smooth edges of the bitmaps lie more than a pixel outside the clips.
        Assert.True(pieces[0].DestY + pieces[0].DestH > cut + 1);
        Assert.True(pieces[1].DestY < cut - 1);
    }

    [Fact]
    public void Pieces_in_a_turned_group_overlap_by_a_device_pixel()
    {
        const string turned = "transform:rotate(1deg);transform-origin:0 4096px";
        using var page = new Page($"<img src='{TallPicture(20_000)}' style='display:block;width:1px;height:20000px;{turned}'>");
        page.Paint();
        page.Settle();
        Assert.True(page.Web.ScrollBy(0, 4000));
        page.Settle();

        RecordingDrawingContext context = page.Paint();

        Assert.Equal(2, context.Images.Count);
        IReadOnlyList<(float X, float Y)>[] clips = [.. context.ClipPathPoints.TakeLast(2)];
        Near(clips[1].Min(point => point.Y) + 1, clips[0].Max(point => point.Y));
    }

    // 256 copies of it side by side would be a sheet 20,000 pixels high.
    [Fact]
    public void A_long_picture_that_repeats_is_drawn_in_pieces()
    {
        using var page = new Page($"<div style='width:300px;height:20000px;background:url({TallPicture(20_000)})'></div>");
        page.Paint();
        page.Settle();
        page.Paint();
        page.Settle();

        RecordingDrawingContext context = page.Paint();

        // One for each column of the box.
        Assert.Equal(300, context.Images.Count);
        Assert.All(context.Images, piece => Assert.InRange(piece.PixelHeight, 1, 16_384));
    }

    [Theory]
    [InlineData("border-radius:20px", 20, 40)]
    [InlineData("border-radius:20px;border:4px solid;padding:6px", 10, 40)]
    [InlineData("border-radius:50%;object-fit:cover", 20, 40)]
    public void An_images_corners_are_rounded_with_its_box(string style, float radius, float size)
    {
        using var page = new Page($"<img id=a src='{RedPixels}' style='display:block;width:40px;height:40px;{style}'>");
        page.Paint();
        page.Settle();
        RecordingDrawingContext context = page.Paint();

        Assert.Single(context.Images);
        RecordingDrawingContext.RecordedRect clip = Assert.Single(context.RoundedClips);
        Assert.Equal((size, size, radius), (clip.W, clip.H, clip.Radius));
    }

    [Fact]
    public void A_broken_image_draws_its_icon_with_its_alt_text_or_in_a_silver_frame_without_one()
    {
        using var page = new Page(
            "<img id=a src='missing.png' alt='Gone' width=120 height=40 style='display:block;color:rgb(0,0,255);font:10px/30px a'>"
                + "<img id=b src='missing.png' width=120 height=40 style='display:block'>"
        );
        page.Settle();

        RecordingDrawingContext context = page.Paint();

        ImageItem a = page.Item<ImageItem>("a");
        Assert.Equal(WebImageState.Broken, page.Web.Images!.StateOf(a));
        RecordingDrawingContext.RecordedRect frame = Assert.Single(context.Rects, r => r.Color == new Color(192, 192, 192));
        Assert.Equal(("DrawRectangle", 1f), (frame.Op, frame.Thickness));
        NearRect(page.Item<ImageItem>("b").Clip, frame);
        var icon = new DisplayRect(a.Clip.X, a.Clip.Y, 16, 16);
        Assert.Contains(
            context.Rects,
            r => r.Color == Color.White && r.X >= icon.X && r.Right() <= icon.Right && r.Y >= icon.Y && r.Bottom() <= icon.Bottom
        );
        RecordingDrawingContext.RecordedGlyphs alt = Assert.Single(context.ShapedDraws);
        Assert.Equal(("Gone", Blue), (alt.Text, alt.Color));
        Near(a.Clip.X + 16, alt.X);
        Near(a.Clip.Y + 18, alt.Baseline);
    }

    [Fact]
    public void A_broken_image_of_text_from_right_to_left_has_its_icon_at_the_right_and_its_alt_text_beside_it()
    {
        using var page = new Page(
            "<div dir=rtl><img id=a src='missing.png' alt='\u05D0\u05D1 ab' width=120 height=40 style='display:block;font:10px/30px a'></div>"
        );
        page.Settle();

        RecordingDrawingContext context = page.Paint();

        ImageItem a = page.Item<ImageItem>("a");
        RecordingDrawingContext.RecordedRect icon = Assert.Single(context.Rects, r => r.Color == Color.White && r.W == 14);
        Near(a.Clip.Right - 15, icon.X);
        Assert.Equal(["ab", "\u05D0\u05D1 "], context.ShapedDraws.Select(draw => draw.Text));
        Assert.Equal([null, true], context.Shapes.Select(shape => shape.Context?.IsRightToLeft));
        float[] widths = [.. context.Shapes.Select(shape => shape.Clusters.Sum(cluster => cluster.Advance))];
        Near(a.Clip.Right - 16 - widths.Sum(), context.ShapedDraws[0].X);
        Near(a.Clip.Right - 16 - widths[1], context.ShapedDraws[1].X);
    }

    [Fact]
    public void Gradients_draw_a_strip_along_a_linear_line_and_a_raster_of_a_radial_one_at_the_device_size()
    {
        using var page = new Page(
            "<div style='width:100px;height:50px;background:linear-gradient(to right, rgb(255,0,0), rgb(0,0,255))'></div>"
                + "<div style='width:100px;height:50px;background:radial-gradient(rgb(255,0,0), rgb(0,0,255))'></div>"
        );

        RecordingDrawingContext context = page.Paint(new WebPaintOptions { Zoom = 2 });

        Assert.Equal([(200, 1), (200, 100)], context.Images.Select(i => (i.PixelWidth, i.PixelHeight)));
        Assert.Equal(BitmapInterpolation.Linear, context.Images[0].Interpolation);
    }

    // Where the images start and end in device pixels. Those that repeat share whole pixels, and 15 px at 125% stay 18.75
    // apart. A single one ends inside a pixel, as in Chrome.
    [Theory]
    [InlineData(1.5f, 33, "linear-gradient(90deg,#123,#234)", new float[] { 0, 50 })]
    [InlineData(1.25f, 120, "linear-gradient(#123,#234) 0 0/100% 15px", new float[] { 0, 19, 38, 56, 75, 94, 113, 131, 150 })]
    [InlineData(1.25f, 120, "linear-gradient(#123,#234) 0 3px/100% 15px no-repeat", new float[] { 4, 22.75f })]
    public void The_images_of_a_gradient_meet_on_device_pixels(float scale, int height, string background, float[] edges)
    {
        using var page = new Page($"<div style='width:100px;height:{height}px;background:{background}'></div>");

        RecordingDrawingContext context = page.Paint(new WebPaintOptions { DeviceScale = scale });

        // The first clip is the box's, and each image has its own.
        RecordingDrawingContext.RecordedClip[] clips = [.. context.ClipsF.Skip(1)];
        Assert.Equal(edges[..^1], clips.Select(clip => MathF.Round(clip.Y * scale, 2)));
        Assert.Equal(edges[1..], clips.Select(clip => MathF.Round((clip.Y + clip.H) * scale, 2)));
        Assert.Equal(clips.Length, context.Images.Count);
    }

    // 33 px cover 50 device pixels at 150%, half of them 25.
    [Fact]
    public void The_images_of_a_radial_gradient_share_the_device_pixels_of_its_box()
    {
        using var page = new Page(
            "<div style='width:100px;height:33px;background:radial-gradient(rgb(255,0,0), rgb(0,0,255)) 0 0/100% 50%'></div>"
        );
        page.Web.SetViewport(400, 300, 1.5);
        page.Settle();

        RecordingDrawingContext context = page.Paint(new WebPaintOptions { DeviceScale = 1.5f });

        Assert.Equal([(150, 25), (150, 25)], context.Images.Select(i => (i.PixelWidth, i.PixelHeight)));
        Assert.Equal(
            [(0f, 25f), (25f, 25f)],
            context.Images.Select(i => (MathF.Round(i.DestY * 1.5f, 2), MathF.Round(i.DestH * 1.5f, 2)))
        );
    }

    // 200,000 images, of which the page shows 20 by 15: a group that moves them does not draw the rest.
    [Theory]
    [InlineData("transform:translate(1px)")]
    [InlineData("transform:scale(-1)")]
    public void The_images_of_a_long_box_in_a_transformed_group_are_drawn_where_the_page_shows_it(string transform)
    {
        const string dots = "radial-gradient(rgb(255,0,0) 2px, rgb(0,0,255) 2px) 0 0/20px 20px";
        using var page = new Page($"<div style='{transform};width:400px;height:200000px;background:{dots}'></div>");
        Assert.True(page.Web.ScrollBy(0, 100_000));
        page.Web.Update();

        RecordingDrawingContext context = page.Paint();

        Assert.InRange(context.Images.Count, 1, 23 * 18);
        Assert.InRange(context.Images.Min(i => i.DestY), -2048, 0);
        Assert.InRange(context.Images.Max(i => i.DestY + i.DestH), 300, 300 + 2048);
    }

    // Direct2D clips to a turned rectangle with a layer of its own, and the page shows along two such clips that meet.
    [Theory]
    [InlineData("width:100px;height:100px;transform:rotate(45deg)", "135deg,rgb(255,0,0),rgb(0,0,255)", 50, 102, 102)]
    [InlineData("width:200px;height:100px;transform:skewY(-3deg)", "rgb(0,0,0) 1px,transparent 1px", 20, 202, 102)]
    public void The_images_of_a_gradient_in_a_turned_group_are_one_sheet(
        string box,
        string gradient,
        int side,
        int width,
        int height
    )
    {
        using var page = new Page($"<div style='{box};background:linear-gradient({gradient}) 0 0/{side}px {side}px'></div>");

        RecordingDrawingContext context = page.Paint();

        // The only clip is the box's own, along its turned sides.
        Assert.Empty(context.ClipsF);
        Assert.Single(context.PathClips);
        RecordingDrawingContext.RecordedImage sheet = Assert.Single(context.Images);
        // The box, with a pixel of the images beside it on each side.
        Assert.Equal((width, height), (sheet.PixelWidth, sheet.PixelHeight));
        int Pixel(int x, int y) => BitConverter.ToInt32(sheet.Pixels!, (y * width + x) * 4);
        Assert.Equal(Pixel(1, 1), Pixel(side + 1, side + 1));
        Assert.NotEqual(Pixel(1, 1), Pixel(side, side));
    }

    // Images 2.5 px wide are 6.25 device pixels wide in a group magnified 2.5 times, as in Chrome 150, and each image has the
    // pixels whose centres lie in it. Where none follows the edge is smooth.
    [Theory]
    [InlineData("0 0/2.5px 100%", new[] { -2f, 6, 6, 13, 13, 19, 19, 27 }, 0)]
    [InlineData("0 2px/2.5px 3px repeat-x", new[] { -2f, 6, 6, 13, 13, 19, 19, 27 }, 4)]
    public void The_images_of_a_linear_gradient_in_a_scaled_group_are_cut_hard_where_they_meet(
        string place,
        float[] edges,
        int smooth
    )
    {
        const string group = "width:10px;height:10px;transform:scale(2.5);transform-origin:0 0";
        using var page = new Page(
            $"<div style='{group};background:linear-gradient(90deg,rgb(255,0,0),rgb(0,0,255)) {place}'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedClip[] hard = [.. context.ClipsF.Where(clip => clip.Aliased)];
        Assert.Equal(edges, hard.SelectMany(clip => new[] { MathF.Round(clip.X, 2), MathF.Round(clip.X + clip.W, 2) }));
        // The first clip is the box's.
        RecordingDrawingContext.RecordedClip[] others = [.. context.ClipsF.Where(clip => !clip.Aliased).Skip(1)];
        Assert.Equal(Enumerable.Repeat((5f, 7.5f), smooth), others.Select(clip => (clip.Y, clip.H)));
        Assert.Equal(4, context.Images.Count);
        // The line is 7 pixels long at the size it is shown at, and goes on in its end colours outside the cut.
        Assert.All(context.Images, strip => Assert.Equal((15, 1), (strip.PixelWidth, strip.PixelHeight)));
        int[] texels = MemoryMarshal.Cast<byte, int>(context.Images[0].Pixels).ToArray();
        Assert.Equal((1, 1), (texels[..5].Distinct().Count(), texels[^5..].Distinct().Count()));
        Assert.Equal(7, texels.Distinct().Count());
        RecordingDrawingContext.RecordedImage second = context.Images[1];
        Near(6.25f - 4 * 6.25f / 7, second.DestX);
    }

    // The same images from right to left, down and up. Chromium 159 changes colour at pixels 24 and 11 of the first group, which
    // are 94 and 81 of one 70 px further right, and at 6 and 19 of the second; the join between lies on a pixel's centre.
    [Theory]
    [InlineData("translateX(30px) scale(-2.5,2.5)", false, new[] { 24f, 32, 18, 24, 11, 18, 3, 11 })]
    [InlineData("translateX(30px) rotate(90deg) scale(2.5)", true, new[] { -2f, 6, 6, 13, 13, 19, 19, 27 })]
    [InlineData("translateY(30px) rotate(-90deg) scale(2.5)", true, new[] { 24f, 32, 18, 24, 11, 18, 3, 11 })]
    public void The_images_of_a_gradient_in_a_mirrored_or_quarter_turned_group_meet_at_whole_pixels(
        string transform,
        bool isDown,
        float[] edges
    )
    {
        const string gradient = "linear-gradient(90deg,rgb(255,0,0),rgb(0,0,255)) 0 0/2.5px 100%";
        using var page = new Page(
            $"<div style='width:10px;height:10px;transform:{transform};transform-origin:0 0;background:{gradient}'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        IEnumerable<(float Start, float Length)> hard = context
            .ClipsF.Where(clip => clip.Aliased)
            .Select(clip => isDown ? (clip.Y, clip.H) : (clip.X, clip.W));
        Assert.Equal(edges, hard.SelectMany(cut => new[] { MathF.Round(cut.Start, 2), MathF.Round(cut.Start + cut.Length, 2) }));
    }

    // The fourth image starts at 99.75 px. Chromium 159 draws the column at 299 in its first colours.
    [Fact]
    public void An_image_that_shows_as_one_column_of_the_screen_in_a_magnified_group_is_drawn()
    {
        const string group = "width:100px;height:10px;transform:scale(3);transform-origin:0 0";
        using var page = new Page(
            $"<div style='{group};background:linear-gradient(90deg,rgb(255,0,0),rgb(0,0,255)) 0 0/33.26px 100%'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        Assert.Equal([-2f, 100, 200, 299], context.ClipsF.Where(clip => clip.Aliased).Select(clip => MathF.Round(clip.X, 2)));
    }

    // Chromium 159 gives the pixel a fifth of the line's colour.
    [Fact]
    public void An_image_narrower_than_a_pixel_of_the_screen_in_a_small_group_is_drawn()
    {
        using var page = new Page(
            "<div style='width:100px;height:100px;transform:scale(.2);transform-origin:0 0;"
                + "background:linear-gradient(rgb(0,0,0),rgb(0,0,0)) 0 0/1px 100% no-repeat'></div>"
        );

        Assert.Single(page.Paint().Images);
    }

    // Their bitmaps' smooth edges would let the page show between them. A magnified group has them twice as fine.
    [Theory]
    [InlineData("transform:scale(1.1)", 202, 82)]
    [InlineData("transform:translate(.5px)", 102, 42)]
    [InlineData("transform:rotate(3deg)", 102, 42)]
    [InlineData("transform:translate(3px)", 20, 20)]
    public void The_images_of_a_radial_gradient_that_meet_inside_device_pixels_are_one_sheet(
        string transform,
        int width,
        int height
    )
    {
        const string dots = "radial-gradient(rgb(255,0,0) 2px, rgb(0,0,255) 2px) 0 0/20px 20px";
        using var page = new Page($"<div style='width:100px;height:40px;{transform};background:{dots}'></div>");

        RecordingDrawingContext context = page.Paint();

        Assert.All(context.Images, image => Assert.Equal((width, height), (image.PixelWidth, image.PixelHeight)));
        Assert.Equal(width == 20 ? 10 : 1, context.Images.Count);
    }

    // Under a border one pixel of the images beside the box's own shows. The sheet is no larger for it than the box with a pixel
    // more on each side, is made once for all the frames of a movement, and from the raster or picture that is drawn at rest,
    // which is there again when the movement ends. The image starts in the sheet's row and column `at`.
    [Theory]
    [InlineData(
        "box-sizing:border-box;width:100px;height:60px;border:1px solid transparent;"
            + "background:radial-gradient(rgb(255,0,0),rgb(0,0,255))",
        new[] { 98, 58 },
        new[] { 102, 62 },
        new[] { 2, 2 }
    )]
    [InlineData("width:50px;height:300px;background:url(PICTURE) repeat-y", new[] { 1, 200 }, new[] { 1, 302 }, new[] { 0, 1 })]
    public void A_box_that_moves_is_drawn_from_one_sheet_of_its_own_size(string style, int[] image, int[] sheet, int[] at)
    {
        style = style.Replace("PICTURE", TallPicture(200), StringComparison.Ordinal);
        using var page = new Page($"<div style='{style}'></div>");
        for (int i = 0; i < 2; i++)
        {
            page.Paint();
            page.Settle();
        }
        DisplayItem layer = page.List.Items.Single(item => item is GradientItem or ImageItem);
        var scaled = new PushTransformItem(null, Matrix3x2.CreateScale(1.05f));

        RecordingDrawingContext.RecordedImage[] rest = Paint(layer);
        RecordingDrawingContext.RecordedImage first = Assert.Single(Paint(scaled, layer, PopItem.Instance));
        RecordingDrawingContext.RecordedImage second = Assert.Single(Paint(scaled, layer, PopItem.Instance));
        RecordingDrawingContext.RecordedImage third = Assert.Single(Paint(scaled, layer, PopItem.Instance));
        RecordingDrawingContext.RecordedImage[] after = Paint(layer);

        Assert.Equal((image[0], image[1]), (rest[0].PixelWidth, rest[0].PixelHeight));
        Assert.Equal((sheet[0], sheet[1]), (first.PixelWidth, first.PixelHeight));
        Assert.Same(first.Pixels, second.Pixels);
        Assert.Same(first.Pixels, third.Pixels);
        Assert.All(after, drawn => Assert.Same(rest[0].Pixels, drawn.Pixels));
        Near(-1.05f, first.DestY);
        Near(1.05f * sheet[1], first.DestH);
        for (int y = 0; y < image[1]; y++)
            Assert.Equal(Pixel(rest[0], 0, y), Pixel(first, at[0], at[1] + y));

        RecordingDrawingContext.RecordedImage[] Paint(params DisplayItem[] items)
        {
            var context = new RecordingDrawingContext();
            page.Painter.Paint(context, new DisplayList(items, [], 400, 300), page.Web.Images, new WebPaintOptions());
            return [.. context.Images];
        }

        static int Pixel(RecordingDrawingContext.RecordedImage of, int x, int y) =>
            BitConverter.ToInt32(of.Pixels!, (y * of.PixelWidth + x) * 4);
    }

    [Theory]
    [InlineData("transform:scale(1.1)", 302, 42, 1)]
    [InlineData("transform:rotate(3deg)", 302, 42, 1)]
    [InlineData("transform:translate(3px)", 256, 256, 2)]
    [InlineData("transform:scale(1.1);background-size:100% 100%", 2, 2, 1)]
    [InlineData("background-size:100% 100%", 2, 2, 1)]
    public void Pictures_that_meet_inside_device_pixels_are_one_sheet_and_one_alone_is_none(
        string style,
        int width,
        int height,
        int count
    )
    {
        using var page = new Page($"<div style='width:300px;height:40px;background:url({RedPixels});{style}'></div>");
        for (int i = 0; i < 2; i++)
        {
            page.Paint();
            page.Settle();
        }

        RecordingDrawingContext context = page.Paint();

        Assert.Equal(count, context.Images.Count);
        Assert.All(context.Images, image => Assert.Equal((width, height), (image.PixelWidth, image.PixelHeight)));
    }

    [Fact]
    public void A_single_gradient_in_a_turned_group_is_a_strip_cut_to_the_box()
    {
        using var page = new Page(
            "<div style='width:100px;height:100px;transform:rotate(45deg);background:linear-gradient(#123,#234)'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        // Two texels more at each end keep the strip's own smooth edges off the box's.
        Assert.Equal((104, 1), Assert.Single(context.Images.Select(i => (i.PixelWidth, i.PixelHeight))));
        Assert.Empty(context.ClipsF);
        Assert.Equal(2, context.PathClips.Count);
    }

    // Chromium 159 keeps a hard stop hard in a magnified group: red ends at pixel 99 of a circle of 25 px in scale(4). A
    // gradient without one looks the same from the raster it has at rest.
    [Theory]
    [InlineData("radial-gradient(circle at 0 0,#f00 25px,#00f 25px)", "scale(4)", 200)]
    [InlineData("radial-gradient(circle at 0 0,#f00 25px,#00f 25px)", "scale(3)", 200)]
    [InlineData("radial-gradient(circle at 0 0,#f00 25px,#00f 25px)", "scale(.5)", 50)]
    [InlineData("radial-gradient(circle at 0 0,#f00 25px,#00f 25px)", "rotate(30deg)", 50)]
    [InlineData("repeating-radial-gradient(#f00 0 10px,#00f 10px 20px)", "scale(2)", 100)]
    [InlineData("conic-gradient(#f00 50%,#00f 50%)", "scale(4)", 200)]
    [InlineData("radial-gradient(#f00,#00f)", "scale(4)", 50)]
    [InlineData("conic-gradient(#f00,#00f,#f00)", "scale(4)", 50)]
    public void A_gradient_with_an_edge_is_rasterized_as_fine_as_its_group_shows_it(string gradient, string transform, int side)
    {
        using var page = new Page(
            $"<div style='width:50px;height:50px;transform-origin:0 0;transform:{transform};background:{gradient}'></div>"
        );

        RecordingDrawingContext.RecordedImage raster = Assert.Single(page.Paint().Images);

        Assert.Equal((side, side), (raster.PixelWidth, raster.PixelHeight));
        if (transform == "scale(4)" && gradient.StartsWith("radial-gradient(circle", StringComparison.Ordinal))
            Assert.Equal(
                [unchecked((int)0xFFFF0000), unchecked((int)0xFF0000FF)],
                MemoryMarshal.Cast<byte, int>(raster.Pixels).Slice(99, 2).ToArray()
            );
    }

    [Fact]
    public void A_gradient_keeps_its_raster_while_the_scale_of_its_group_moves()
    {
        using var page = new Page(
            "<div style='width:50px;height:50px;background:radial-gradient(#f00 10px,#00f 10px) no-repeat'></div>"
        );
        DisplayItem layer = page.List.Items.OfType<GradientItem>().Single();

        byte[]?[] rasters = [.. new[] { 1.1f, 1.4f, 1.7f, 2f, 2.1f }.Select(Raster)];

        Assert.All(rasters[1..4], raster => Assert.Same(rasters[0], raster));
        Assert.NotSame(rasters[0], rasters[4]);

        byte[]? Raster(float scale)
        {
            var context = new RecordingDrawingContext();
            var group = new PushTransformItem(null, Matrix3x2.CreateScale(scale));
            var list = new DisplayList([group, layer, PopItem.Instance], [], 400, 300);
            page.Painter.Paint(context, list, page.Web.Images, new WebPaintOptions());
            return Assert.Single(context.Images).Pixels;
        }
    }

    [Fact]
    public void A_gradient_keeps_its_finer_raster_while_the_scale_of_its_group_pulses_around_one()
    {
        using var page = new Page(
            "<div style='width:50px;height:50px;background:radial-gradient(#f00 10px,#00f 10px) no-repeat'></div>"
        );
        DisplayItem layer = page.List.Items.OfType<GradientItem>().Single();

        byte[]?[] rasters = [.. new[] { 1.05f, 1f, 1f, 1f, 1f, 1.05f, 1f }.Select(Raster)];

        Assert.All(rasters, raster => Assert.Same(rasters[0], raster));
        // One more than twice as fine is not kept.
        byte[]? fine = Raster(4);
        Assert.NotSame(fine, Raster(1));

        byte[]? Raster(float scale)
        {
            var context = new RecordingDrawingContext();
            var group = new PushTransformItem(null, Matrix3x2.CreateScale(scale));
            var list = new DisplayList([group, layer, PopItem.Instance], [], 400, 300);
            page.Painter.Paint(context, list, page.Web.Images, new WebPaintOptions());
            return Assert.Single(context.Images).Pixels;
        }
    }

    // Chromium 159 draws the row in which these sheets meet, 1899.06 px down the page, as it draws the others: no part of the
    // page shows between them. One sheet for the whole box would have 4.8 million texels.
    [Fact]
    public void Sheets_too_large_to_be_one_are_cut_at_one_whole_pixel_where_they_meet()
    {
        using var page = LargePattern("scale(.93)", "0 0");
        Assert.True(page.Web.ScrollBy(0, 1750));
        page.Settle();

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedImage[] sheets = [.. context.Images];
        Assert.Equal([(1208, 2048), (1208, 2048)], sheets.Select(sheet => (sheet.PixelWidth, sheet.PixelHeight)));
        RecordingDrawingContext.RecordedClip[] clips = [.. context.ClipsF.TakeLast(2)];
        Assert.All(clips, clip => Assert.True(clip.Aliased));
        Assert.Equal((149f, 149f), (MathF.Round(clips[0].Y + clips[0].H, 2), MathF.Round(clips[1].Y, 2)));
        // Three texels of the one beside it lie on each side of a sheet, and its smooth edges with them.
        Near(149.06f + 2.79f, sheets[0].DestY + sheets[0].DestH);
        Near(149.06f - 2.79f, sheets[1].DestY);
        Assert.Equal(0, context.ClipDepth);
    }

    [Fact]
    public void Sheets_in_a_turned_group_overlap_by_a_device_pixel()
    {
        using var page = LargePattern("rotate(1deg)", "0 2044px");
        Assert.True(page.Web.ScrollBy(0, 1900));
        page.Settle();

        RecordingDrawingContext context = page.Paint();

        Assert.Equal(2, context.Images.Count);
        IReadOnlyList<(float X, float Y)>[] clips = [.. context.ClipPathPoints.TakeLast(2)];
        Near(clips[1].Min(point => point.Y) + 1, clips[0].Max(point => point.Y));
    }

    private static Page LargePattern(string transform, string origin)
    {
        var page = new Page(
            $"<div style='width:1200px;height:4000px;transform:{transform};transform-origin:{origin};background:url({RedPixels})'></div>"
        );
        for (int i = 0; i < 2; i++)
        {
            page.Paint();
            page.Settle();
        }
        return page;
    }

    // Each column of the box is a picture of its own, too long for a sheet: it reaches two pixels past its hard clip.
    [Fact]
    public void Pictures_too_large_for_a_sheet_are_cut_where_they_meet()
    {
        using var page = new Page(
            $"<div style='width:3px;height:20000px;transform:scale(4);transform-origin:0 0;background:url({TallPicture(20_000)})'></div>"
        );
        for (int i = 0; i < 2; i++)
        {
            page.Paint();
            page.Settle();
        }

        RecordingDrawingContext context = page.Paint();

        Assert.Equal([(-2f, 8f), (2f, 8f), (6f, 8f)], context.Images.Select(image => (image.DestX, image.DestW)));
        Assert.Contains((4f, 4f, true), context.ClipsF.Select(clip => (clip.X, clip.W, clip.Aliased)));
    }

    // In a group moved by half a pixel Chromium 159 covers the first and the last row of each by half. A smooth clip where the
    // image itself ends would leave a quarter, so only the sides past which it reaches are clipped: left, top, right, bottom.
    [Theory]
    [InlineData("<img src='PICTURE' style='display:block;BOX'>", new[] { -2f, -1.5f, 42, 22.5f })]
    [InlineData("<img src='PICTURE' style='display:block;object-fit:cover;BOX'>", new[] { -2f, 0.5f, 42, 20.5f })]
    [InlineData("<div style='background:url(PICTURE) 0 0/100% 100% no-repeat;BOX'></div>", new[] { -2f, -1.5f, 42, 22.5f })]
    [InlineData("<div style='background:url(PICTURE) 0 0/10px 100% repeat-x;BOX'></div>", new[] { 0f, -1.5f, 40, 22.5f })]
    [InlineData("<div style='background:radial-gradient(#123,#234);BOX'></div>", new[] { -2f, -1.5f, 42, 22.5f })]
    [InlineData("<div style='background:linear-gradient(#123,#234);BOX'></div>", new[] { -2f, -1.5f, 42, 22.5f })]
    [InlineData(
        "<div style='background:linear-gradient(#123,#234) 0 0/100% 10px no-repeat;BOX'></div>",
        new[] { -2f, -1.5f, 42, 10.5f }
    )]
    public void An_image_that_ends_with_its_box_is_not_clipped_there_in_a_moved_group(string html, float[] sides)
    {
        html = html.Replace("PICTURE", RedPixels, StringComparison.Ordinal)
            .Replace("BOX", "width:40px;height:20px;transform:translateY(.5px)", StringComparison.Ordinal);
        using var page = new Page(html);
        for (int i = 0; i < 2; i++)
        {
            page.Paint();
            page.Settle();
        }

        RecordingDrawingContext.RecordedClip clip = page.Paint().ClipsF[^1];

        Assert.False(clip.Aliased);
        Assert.Equal(sides, new[] { clip.X, clip.Y, clip.X + clip.W, clip.Y + clip.H }.Select(side => MathF.Round(side, 2)));
    }

    // The box's clip alone draws the half rows: the strip goes on in its end colours two pixels past the line.
    [Fact]
    public void The_strip_of_a_linear_gradient_reaches_past_its_box_in_a_moved_group()
    {
        using var page = new Page(
            "<div style='width:40px;height:20px;transform:translateY(.5px);background:linear-gradient(#123,#234)'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedImage strip = Assert.Single(context.Images);
        Near(-1.5f, strip.DestY);
        Near(24, strip.DestH);
        Assert.Equal((0.5f, 20f), (context.ClipsF[0].Y, context.ClipsF[0].H));
    }

    // The three images leave .0078 px between them. In Chromium 159 the colours start again within the pixels 36 and 73, and no
    // pixel of the 110 is lighter than its neighbours.
    [Fact]
    public void Images_spaced_by_what_rounding_their_size_left_meet()
    {
        using var page = new Page(
            "<div style='width:100px;height:20px;transform:scale(1.1);transform-origin:0 0;"
                + "background:linear-gradient(90deg,#f00,#00f) 0 0/33.33% 100% space'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        Assert.Equal(
            [-2f, 37, 37, 73, 73, 112],
            context
                .ClipsF.Where(clip => clip.Aliased)
                .SelectMany(clip => new[] { MathF.Round(clip.X, 2), MathF.Round(clip.X + clip.W, 2) })
        );
    }

    [Fact]
    public void A_background_image_is_tiled_over_its_area_from_a_sheet_of_copies()
    {
        using var page = new Page(
            $"<div id=a style='width:300px;height:40px;background:url({RedPixels})'></div>"
                + $"<div id=b style='width:40px;height:20px;background:url({RedPixels}) 5px 6px no-repeat;border-radius:4px'></div>"
        );

        // Its header gives the tile's size and a new layout, whose paint has the pixels decoded.
        Assert.Empty(page.Paint().Images);
        page.Settle();
        Assert.Empty(page.Paint().Images);
        page.Settle();
        RecordingDrawingContext context = page.Paint();

        RecordingDrawingContext.RecordedImage[] images = [.. context.Images];
        Assert.Equal(3, images.Length);
        // A 2x2 image is repeated 128 times each way into one 256x256 bitmap; 300 pixels take two of them.
        Assert.Equal(
            [(256, 256, 0f, 0f, 256f), (256, 256, 256f, 0f, 256f)],
            images[..2].Select(i => (i.PixelWidth, i.PixelHeight, i.DestX, i.DestY, i.DestW))
        );
        Assert.Equal((0f, 0f, 300f, 40f), images[0].ActiveClip);
        Assert.Equal(
            (2, 2, 5f, 46f, 2f),
            (images[2].PixelWidth, images[2].PixelHeight, images[2].DestX, images[2].DestY, images[2].DestW)
        );
    }

    // Where Chrome 150 draws the first image in a box 33 px high at 3 px from the top, in device pixels: its start and height.
    // The first row is a sheet of 128 copies, each 18.75 pixels high.
    [Theory]
    [InlineData(1.25, "0 0/15px 15px", 4, 2400)]
    [InlineData(1.5, "0 0/100% 100% no-repeat", 5, 49)]
    [InlineData(1.5, "0 50%/60% 60% no-repeat", 14, 30)]
    public void A_background_image_is_drawn_between_device_pixels(double scale, string place, float start, float height)
    {
        using var page = new Page(
            "<div style='height:3px'></div>" + $"<div style='width:100px;height:33px;background:url({RedPixels}) {place}'></div>"
        );
        page.Web.SetViewport(400, 300, scale);
        for (int i = 0; i < 2; i++)
        {
            page.Settle();
            page.Paint();
        }
        page.Settle();

        RecordingDrawingContext context = page.Paint(new WebPaintOptions { DeviceScale = (float)scale });

        RecordingDrawingContext.RecordedImage image = context.Images[0];
        Near(start, image.DestY * (float)scale);
        Near(height, image.DestH * (float)scale);
    }

    [Fact]
    public void A_missing_background_image_draws_nothing()
    {
        using var page = new Page("<div style='width:40px;height:40px;background:url(missing.png)'></div>");
        page.Settle();

        RecordingDrawingContext context = page.Paint();

        Assert.Empty(context.Images);
        Assert.Equal((400f, 300f), Assert.Single(context.Rects.Select(r => (r.W, r.H))));
    }

    // Direct2D's bitmaps end at 16,384 pixels on most hardware; a longer strip would not be drawn at all.
    [Fact]
    public void A_gradient_longer_than_a_bitmap_is_drawn_from_a_shorter_strip()
    {
        using var page = new Page("<div style='height:30000px;background:linear-gradient(rgb(255,0,0), rgb(0,0,255))'></div>");

        RecordingDrawingContext context = page.Paint(new WebPaintOptions { Zoom = 2 });

        Assert.Equal((16384, 1), Assert.Single(context.Images.Select(i => (i.PixelWidth, i.PixelHeight))));
    }

    // Under the border the images meet, and a strip cut there goes on past both ends of its line.
    [Fact]
    public void A_strip_that_is_cut_hard_is_no_longer_than_a_bitmap_either()
    {
        using var page = new Page(
            "<div style='box-sizing:border-box;height:16382px;border:1px solid transparent;transform:scale(1.05);"
                + "transform-origin:0 0;background:linear-gradient(rgb(255,0,0), rgb(0,0,255)) repeat-y'></div>"
        );

        RecordingDrawingContext context = page.Paint();

        Assert.Equal([(16384, 1), (16384, 1)], context.Images.Select(i => (i.PixelWidth, i.PixelHeight)));
    }

    [Fact]
    public void A_small_repeating_gradient_over_a_huge_box_draws_only_the_tiles_on_screen()
    {
        using var page = new Page(
            "<div style='width:100000px;height:100000px;background:radial-gradient(rgb(255,0,0), rgb(0,0,255)) 2px 2px / 4px 4px'></div>"
        );

        RecordingDrawingContext context = page.Paint(new WebPaintOptions());

        // Columns at -2, 2, 6, ... 398 and rows at -2, 2, ... 298 reach the 400x300 view; the rest of the box is skipped.
        Assert.Equal(101 * 76, context.Images.Count);
    }
}
