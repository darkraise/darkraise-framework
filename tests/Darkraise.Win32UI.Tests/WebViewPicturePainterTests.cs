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

    // Two smooth clips that share a pixel let the page show through it. Direct2D gives the pixel to one of two aliased ones.
    [Theory]
    [InlineData(20_000, 8100)]
    [InlineData(2_000, 300)]
    public void Pieces_that_meet_inside_a_device_pixel_leave_no_line_between_them(int height, int scroll)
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
        float cut = clips[1].Y;
        Assert.InRange(clips[0].Y + clips[0].H, cut, cut + 0.1f);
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
    [InlineData("width:100px;height:100px;transform:rotate(45deg)", "135deg,rgb(255,0,0),rgb(0,0,255)", 50, 150, 150)]
    [InlineData("width:200px;height:100px;transform:skewY(-3deg)", "rgb(0,0,0) 1px,transparent 1px", 20, 220, 120)]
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
        // The images that cover the box, and one more each way.
        Assert.Equal((width, height), (sheet.PixelWidth, sheet.PixelHeight));
        int Pixel(int x, int y) => BitConverter.ToInt32(sheet.Pixels!, (y * width + x) * 4);
        Assert.Equal(Pixel(0, 0), Pixel(side, height - side));
        Assert.NotEqual(Pixel(0, 0), Pixel(side - 1, side - 1));
    }

    // Images 2.5 px wide are 6.25 device pixels wide in a group magnified 2.5 times, as in Chrome 150, and the pixel where two
    // meet is one's alone. Where none follows the edge is smooth.
    [Theory]
    [InlineData("0 0/2.5px 100%", new[] { -2, 6.3125f, 6.25f, 12.5625f, 12.5f, 18.8125f, 18.75f, 27.0625f }, 0)]
    [InlineData("0 2px/2.5px 3px repeat-x", new[] { -2, 6.3125f, 6.25f, 12.5625f, 12.5f, 18.8125f, 18.75f, 27.0625f }, 4)]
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
        Assert.Equal(edges, hard.SelectMany(clip => new[] { clip.X, clip.X + clip.W }));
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

    // Their bitmaps' smooth edges would let the page show between them.
    [Theory]
    [InlineData("transform:scale(1.1)", 120, 60)]
    [InlineData("transform:translate(.5px)", 120, 60)]
    [InlineData("transform:rotate(3deg)", 120, 60)]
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

        Assert.Equal((100, 1), Assert.Single(context.Images.Select(i => (i.PixelWidth, i.PixelHeight))));
        Assert.Empty(context.ClipsF);
        Assert.Equal(2, context.PathClips.Count);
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
