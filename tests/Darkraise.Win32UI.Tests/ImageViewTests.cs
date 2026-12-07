namespace Darkraise.Win32UI.Tests;

using System;
using System.IO;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ImageViewTests
{
    public ImageViewTests() => ThemeManager.Initialize();

    // A minimal valid 1x1 PNG (decodes via GDI+).
    private static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
    );

    [Fact]
    public void LoadFile_NonexistentPath_ReturnsFalse_AndLeavesNoImage()
    {
        var view = new ImageView();
        var missing = Path.Combine(Path.GetTempPath(), "imgview-missing-" + Guid.NewGuid().ToString("N") + ".png");
        Assert.False(view.LoadFile(missing));
        Assert.False(view.HasImage);
    }

    [Fact]
    public void LoadFile_ValidPng_LoadsImage()
    {
        var path = Path.Combine(Path.GetTempPath(), "imgview-" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(path, OnePixelPng);
        try
        {
            var view = new ImageView();
            Assert.True(view.LoadFile(path));
            Assert.True(view.HasImage);
            Assert.Equal(1, view.ImageWidth);
            Assert.Equal(1, view.ImageHeight);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ShowCheckerboard_DefaultsTrue()
    {
        Assert.True(new ImageView().ShowCheckerboard);
    }

    [Fact]
    public void MeasureOverride_ExplicitSize_ReturnsThatSize_NotAvailable()
    {
        var iv = new ImageView { Width = 20, Height = 20 };
        var measured = iv.MeasureOverride(new Darkraise.Win32UI.Layout.Size(200, 100));
        Assert.Equal(20, measured.Width);
        Assert.Equal(20, measured.Height);
    }

    [Fact]
    public void MeasureOverride_ExplicitWidth_AppliesTheImageAspectInsideThePadding()
    {
        var iv = new ImageView { Width = 120, Padding = new Padding(10) };
        iv.SetImage(new byte[200 * 100 * 4], 200, 100); // 2:1

        var measured = iv.MeasureOverride(new Darkraise.Win32UI.Layout.Size(500, 500));

        Assert.Equal((120, 50 + 20), (measured.Width, measured.Height)); // content 100 x 50, plus the Padding
    }

    [Fact]
    public void MeasureOverride_ExplicitHeight_AppliesTheImageAspectInsideThePadding()
    {
        var iv = new ImageView { Height = 70, Padding = new Padding(10) };
        iv.SetImage(new byte[200 * 100 * 4], 200, 100);

        var measured = iv.MeasureOverride(new Darkraise.Win32UI.Layout.Size(500, 500));

        Assert.Equal((100 + 20, 70), (measured.Width, measured.Height)); // content 100 x 50, plus the Padding
    }

    // ── Zoom overflow (T-1.4) ──

    private static ImageView ZoomedView(float zoom)
    {
        var view = new ImageView { Width = 100, Height = 100 };
        view.SetImage(new byte[64 * 64 * 4], 64, 64);
        view.Zoom = zoom;
        return view;
    }

    [Fact]
    public void Render_ZoomedPastFit_ClipsTheImageToTheContentBox()
    {
        // Past contain-fit the scaled image is bigger than the view, so without a content clip it
        // paints over whatever sits beside it. BoxStyle.ClipContent is what keeps it inside.
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(ZoomedView(4f), ctx, 100, 100);

        var image = Assert.Single(ctx.Images);
        Assert.True(image.DestW > 100f, "the zoomed image must overflow the view or this test proves nothing");

        var clip = Assert.Single(ctx.Clips);
        Assert.Equal(0f, clip.X, 1f);
        Assert.Equal(0f, clip.Y, 1f);
        Assert.Equal(100f, clip.W, 1f);
        Assert.Equal(100f, clip.H, 1f);
    }

    [Fact]
    public void ComputeBoxStyle_OptsIntoContentClipping()
    {
        Assert.True(new ImageView().CurrentBoxStyle.ClipContent);
    }

    // ── SizeMode (T-3.4) ──

    [Fact]
    public void SizeMode_DefaultsToFit()
    {
        Assert.Equal(ImageSizeMode.Fit, new ImageView().SizeMode);
    }

    [Fact]
    public void Render_DefaultSizeMode_PinsPreT34FitGeometry()
    {
        // The exact formula OnPaintContent used before SizeMode existed: fit = min(boxW/imgW, boxH/imgH),
        // centered. If this test ever needs to change, ImageView's shipped default behaviour has regressed.
        var view = new ImageView { Width = 100, Height = 60 };
        view.SetImage(new byte[64 * 40 * 4], 64, 40);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 100, 60);

        float fit = MathF.Min(100f / 64, 60f / 40);
        float expectedW = 64 * fit;
        float expectedH = 40 * fit;
        float expectedX = (100 - expectedW) / 2f;
        float expectedY = (60 - expectedH) / 2f;

        var image = Assert.Single(ctx.Images);
        Assert.Equal("DrawImageData", image.Op);
        Assert.Equal(expectedX, image.DestX, 0.01f);
        Assert.Equal(expectedY, image.DestY, 0.01f);
        Assert.Equal(expectedW, image.DestW, 0.01f);
        Assert.Equal(expectedH, image.DestH, 0.01f);
    }

    // A 16x8 image into an 8x8 box — the same pairing ImageFitTests/ImageControlTests use — converted to
    // the overflow-dest form option (c) requires: DrawImageData has no source rectangle, so Fill's crop
    // becomes an oversized dest over the FULL image instead of a narrowed source. Every other mode's Src
    // is already the full image, so the conversion is a no-op and these equal ImageFit.Compute's own Dest.
    [Theory]
    [InlineData(ImageSizeMode.Fit, 0f, 2f, 8f, 4f)]
    [InlineData(ImageSizeMode.Fill, -4f, 0f, 16f, 8f)]
    [InlineData(ImageSizeMode.Stretch, 0f, 0f, 8f, 8f)]
    [InlineData(ImageSizeMode.FitWidth, 0f, 2f, 8f, 4f)]
    [InlineData(ImageSizeMode.FitHeight, -4f, 0f, 16f, 8f)]
    [InlineData(ImageSizeMode.None, -4f, 0f, 16f, 8f)]
    [InlineData(ImageSizeMode.ScaleDown, 0f, 2f, 8f, 4f)]
    public void Render_PerSizeMode_BlitsExpectedGeometry(ImageSizeMode mode, float dx, float dy, float dw, float dh)
    {
        var view = new ImageView
        {
            Width = 8,
            Height = 8,
            SizeMode = mode,
        };
        view.SetImage(new byte[16 * 8 * 4], 16, 8);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 8, 8);

        var image = Assert.Single(ctx.Images);
        Assert.Equal(dx, image.DestX, 0.01f);
        Assert.Equal(dy, image.DestY, 0.01f);
        Assert.Equal(dw, image.DestW, 0.01f);
        Assert.Equal(dh, image.DestH, 0.01f);

        // ImageView always clips (ClipContent = true unconditionally), so Fill's overflowing dest never
        // paints past the box even though DrawImageData itself has no source rectangle to crop it.
        var clip = Assert.Single(ctx.Clips);
        Assert.Equal(0f, clip.X, 0.01f);
        Assert.Equal(0f, clip.Y, 0.01f);
        Assert.Equal(8f, clip.W, 0.01f);
        Assert.Equal(8f, clip.H, 0.01f);
    }

    [Fact]
    public void Render_FillModeWithZoom_ScalesAndRecentersOnTheOverflowDestForm()
    {
        // Zoom is relative to the MODE's base scale, applied AFTER the option-(c) conversion: the base
        // dest' is (-4,0,16,8) for this 16x8-into-8x8 Fill pairing (see the per-mode theory above). At
        // Zoom=2 it doubles in place around the box centre (4,4) — not around (0,0) — because ImageFit
        // always centers its result on the box, and the conversion preserves that centering.
        var view = new ImageView
        {
            Width = 8,
            Height = 8,
            SizeMode = ImageSizeMode.Fill,
        };
        view.SetImage(new byte[16 * 8 * 4], 16, 8);
        view.Zoom = 2f;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 8, 8);

        var image = Assert.Single(ctx.Images);
        Assert.Equal(-12f, image.DestX, 0.01f);
        Assert.Equal(-4f, image.DestY, 0.01f);
        Assert.Equal(32f, image.DestW, 0.01f);
        Assert.Equal(16f, image.DestH, 0.01f);
    }

    [Fact]
    public void ScaleDown_SmallImage_NeverUpscales()
    {
        // A 4x4 image in a 100x100 box: Fit would blow it up to 100x100 (see the next test); ScaleDown
        // must clamp to the image's native 4x4 size, centered — the never-upscale semantic FileDialogs-3
        // needs for its preview pane.
        var view = new ImageView
        {
            Width = 100,
            Height = 100,
            SizeMode = ImageSizeMode.ScaleDown,
        };
        view.SetImage(new byte[4 * 4 * 4], 4, 4);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 100, 100);

        var image = Assert.Single(ctx.Images);
        Assert.Equal(4f, image.DestW, 0.01f);
        Assert.Equal(4f, image.DestH, 0.01f);
        Assert.Equal(48f, image.DestX, 0.01f);
        Assert.Equal(48f, image.DestY, 0.01f);
    }

    [Fact]
    public void Fit_SmallImage_Upscales_UnlikeScaleDown()
    {
        var view = new ImageView { Width = 100, Height = 100 };
        view.SetImage(new byte[4 * 4 * 4], 4, 4);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 100, 100);

        var image = Assert.Single(ctx.Images);
        Assert.Equal(100f, image.DestW, 0.01f);
        Assert.Equal(100f, image.DestH, 0.01f);
    }

    // ── CanPan gating (T-9) ──

    [Fact]
    public void NativeSizeImageLargerThanBox_CanPan()
    {
        var view = new ImageView
        {
            Width = 100,
            Height = 100,
            SizeMode = ImageSizeMode.None,
        };
        view.SetImage(new byte[400 * 400 * 4], 400, 400);

        Assert.True(view.CanPan);
    }

    [Fact]
    public void NativeSizeImageSmallerThanBox_CannotPan()
    {
        var view = new ImageView
        {
            Width = 400,
            Height = 400,
            SizeMode = ImageSizeMode.None,
        };
        view.SetImage(new byte[50 * 50 * 4], 50, 50);

        Assert.False(view.CanPan);
    }

    [Fact]
    public void ZoomedInPastFit_CanPan()
    {
        // Regression test: ensure that the existing behaviour (zoom > 1 allows panning) is preserved.
        var view = new ImageView
        {
            Width = 100,
            Height = 100,
            SizeMode = ImageSizeMode.Fit,
        };
        view.SetImage(new byte[64 * 64 * 4], 64, 64);
        view.Zoom = 2f;

        Assert.True(view.CanPan);
    }

    // ── Input-driven drag tests (T-9 review) ──

    [Fact]
    public void Drag_PannableImage_UpdatesPanOffset()
    {
        // Native size larger than box (the case this task enables): drag must move the image.
        var view = new ImageView
        {
            Width = 100,
            Height = 100,
            SizeMode = ImageSizeMode.None,
        };
        view.SetImage(new byte[400 * 400 * 4], 400, 400);

        var (panXBefore, panYBefore) = view.TestGetPanOffset();
        Assert.Equal(0f, panXBefore);
        Assert.Equal(0f, panYBefore);

        // Simulate a drag from (50, 50) to (80, 70) — a 30 right, 20 down movement.
        view.OnMouseDown(MouseButton.Left, 50, 50);
        view.OnMouseMove(80, 70);

        var (panXAfter, panYAfter) = view.TestGetPanOffset();
        Assert.Equal(30f, panXAfter);
        Assert.Equal(20f, panYAfter);
    }

    [Fact]
    public void Drag_NonPannableImage_DoesNotUpdatePanOffset()
    {
        // Small image in a large box: drag must be ignored.
        var view = new ImageView
        {
            Width = 400,
            Height = 400,
            SizeMode = ImageSizeMode.None,
        };
        view.SetImage(new byte[50 * 50 * 4], 50, 50);

        var (panXBefore, panYBefore) = view.TestGetPanOffset();
        Assert.Equal(0f, panXBefore);
        Assert.Equal(0f, panYBefore);

        // Simulate a drag from (200, 200) to (250, 250).
        view.OnMouseDown(MouseButton.Left, 200, 200);
        view.OnMouseMove(250, 250);

        var (panXAfter, panYAfter) = view.TestGetPanOffset();
        // Pan should not have changed.
        Assert.Equal(0f, panXAfter);
        Assert.Equal(0f, panYAfter);
    }

    [Fact]
    public void An_offscreen_render_of_a_shown_view_keeps_its_hit_test_cache()
    {
        var window = WindowTreeFixture.Create();
        window.MarkShownForTest();
        using var view = new ImageView();
        window.Add(view);
        (view.X, view.Y, view.Width, view.Height) = (0, 0, 400, 300);
        view.SetImage(new byte[100 * 75 * 4], 100, 75);
        D2DOffscreenHarness.Render(512, ctx => VisualTreeRenderer.Render(window, ctx, 800, 600));
        bool mapped = view.TryViewToImage(300f, 200f, out float px, out float py);
        Assert.True(mapped);

        using (var renderer = new OffscreenRenderer(100, 75))
            renderer.Render(view);

        Assert.True(view.TryViewToImage(300f, 200f, out float afterX, out float afterY));
        Assert.Equal(px, afterX, 3);
        Assert.Equal(py, afterY, 3);
    }

    [Fact]
    public void An_offscreen_render_of_a_shown_view_leaves_its_pixel_update_for_the_screen()
    {
        var window = WindowTreeFixture.Create();
        window.MarkShownForTest();
        using var view = new ImageView();
        window.Add(view);
        (view.X, view.Y, view.Width, view.Height) = (0, 0, 400, 300);
        view.SetImage(new byte[100 * 75 * 4], 100, 75);
        view.UpdatePixels(0, 0, 10, 10);

        using (var renderer = new OffscreenRenderer(100, 75))
            renderer.Render(view);

        Assert.True(view.HasPendingPixelsForTest);
    }

    [Fact]
    public void A_detached_view_rendered_offscreen_takes_its_pixel_update()
    {
        using var view = new ImageView { Width = 400, Height = 300 };
        view.SetImage(new byte[100 * 75 * 4], 100, 75);
        view.UpdatePixels(0, 0, 10, 10);

        using (var renderer = new OffscreenRenderer(400, 300))
            renderer.Render(view);

        Assert.False(view.HasPendingPixelsForTest);
    }

    [Fact]
    public void A_detached_view_rendered_offscreen_fills_its_hit_test_cache()
    {
        using var view = new ImageView { Width = 400, Height = 300 };
        view.SetImage(new byte[100 * 75 * 4], 100, 75);

        using (var renderer = new OffscreenRenderer(400, 300))
            renderer.Render(view);

        Assert.True(view.TryViewToImage(200f, 150f, out float px, out float py));
        Assert.Equal(50f, px, 3);
        Assert.Equal(37.5f, py, 3);
    }
}
