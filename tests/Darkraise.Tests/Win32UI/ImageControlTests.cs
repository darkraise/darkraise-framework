namespace Darkraise.Tests.Win32UI;

using System;
using System.IO;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// T-3.1: the passive Image display primitive (the `<img>`). Geometry rides the software-DC residency
// harness exactly like ImageSourceTests — the fake RecordingDrawingContext hands GetBitmap a REAL retained
// bitmap through a standalone target, then records the resulting DrawRetainedBitmap so the per-SizeMode
// dest+src rect can be asserted headlessly. Measure and ownership need no GPU.
[Collection("ThemeManager")]
public class ImageControlTests
{
    public ImageControlTests() => ThemeManager.Initialize();

    // Solid 3-byte RGB PNG at the requested size; decodes to an ImageSource whose Width/Height drive fit.
    private static byte[] SolidPng(int w, int h)
    {
        var rgb = new byte[w * h * 3];
        for (int i = 0; i < rgb.Length; i += 3)
        {
            rgb[i] = 120;
            rgb[i + 1] = 160;
            rgb[i + 2] = 200;
        }
        return PngEncoder.EncodeRgb(rgb, w, h);
    }

    private static string WriteTempPng(int w, int h)
    {
        var path = Path.Combine(Path.GetTempPath(), "drui_image_" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(path, SolidPng(w, h));
        return path;
    }

    // ── Paint geometry: a 16x8 image into an 8x8 box, one blit per SizeMode ──────────────────────
    //
    // Fill crops the SOURCE (src narrowed to the box aspect, dest == box); FitHeight/None overflow the box
    // (negative dest X). Each expected rect is the known-correct ImageFit result for 16x8 -> 8x8.

    [Theory]
    [InlineData(ImageSizeMode.Fit, 0f, 2f, 8f, 4f, 0f, 0f, 16f, 8f, false)]
    [InlineData(ImageSizeMode.Fill, 0f, 0f, 8f, 8f, 4f, 0f, 8f, 8f, false)]
    [InlineData(ImageSizeMode.Stretch, 0f, 0f, 8f, 8f, 0f, 0f, 16f, 8f, false)]
    [InlineData(ImageSizeMode.FitWidth, 0f, 2f, 8f, 4f, 0f, 0f, 16f, 8f, true)]
    [InlineData(ImageSizeMode.FitHeight, -4f, 0f, 16f, 8f, 0f, 0f, 16f, 8f, true)]
    [InlineData(ImageSizeMode.None, -4f, 0f, 16f, 8f, 0f, 0f, 16f, 8f, true)]
    [InlineData(ImageSizeMode.ScaleDown, 0f, 2f, 8f, 4f, 0f, 0f, 16f, 8f, false)]
    public void Paint_BlitsExpectedDestAndSrcRect_PerSizeMode(
        ImageSizeMode mode,
        float dx,
        float dy,
        float dw,
        float dh,
        float sx,
        float sy,
        float sw,
        float sh,
        bool expectClip
    )
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(16);
        var ctx = new RecordingDrawingContext
        {
            RetainedBitmapFactory = (w, h) => manager.CreateRetainedBitmap(scope.RenderTarget, w, h),
        };
        using var source = ImageSource.FromBytes(SolidPng(16, 8))!;
        var image = new Image
        {
            Width = 8,
            Height = 8,
            Source = source,
            SizeMode = mode,
        };

        VisualTreeRenderer.Render(image, ctx, 8, 8);

        var blit = Assert.Single(ctx.Images);
        Assert.Equal("DrawRetainedBitmap", blit.Op);
        Assert.Equal(dx, blit.DestX, 0.01);
        Assert.Equal(dy, blit.DestY, 0.01);
        Assert.Equal(dw, blit.DestW, 0.01);
        Assert.Equal(dh, blit.DestH, 0.01);
        Assert.Equal(sx, blit.SrcX, 0.01);
        Assert.Equal(sy, blit.SrcY, 0.01);
        Assert.Equal(sw, blit.SrcW, 0.01);
        Assert.Equal(sh, blit.SrcH, 0.01);
        Assert.Equal(BitmapInterpolation.Linear, blit.Interpolation); // display default: smooth sampling

        if (expectClip)
        {
            var clip = Assert.Single(ctx.Clips);
            Assert.Equal(0f, clip.X, 0.01);
            Assert.Equal(0f, clip.Y, 0.01);
            Assert.Equal(8f, clip.W, 0.01);
            Assert.Equal(8f, clip.H, 0.01);
        }
        else
        {
            Assert.Empty(ctx.Clips);
        }
    }

    [Fact]
    public void FitHeight_OverflowsTheBox_WhichIsWhyItClips()
    {
        // Teeth for the clip: at FitHeight a 16x8 image in an 8x8 box is drawn 16 wide starting at x=-4,
        // so it overflows both edges and would paint over siblings without the content clip.
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(16);
        var ctx = new RecordingDrawingContext
        {
            RetainedBitmapFactory = (w, h) => manager.CreateRetainedBitmap(scope.RenderTarget, w, h),
        };
        using var source = ImageSource.FromBytes(SolidPng(16, 8))!;

        VisualTreeRenderer.Render(new Image { Source = source, SizeMode = ImageSizeMode.FitHeight }, ctx, 8, 8);

        var blit = Assert.Single(ctx.Images);
        Assert.True(blit.DestX < 0f && blit.DestW > 8f, "FitHeight must overflow or the clip proves nothing");
        Assert.Single(ctx.Clips);
    }

    [Fact]
    public void Paint_NoSource_DrawsNothing()
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(new Image { SizeMode = ImageSizeMode.Fit }, ctx, 8, 8);
        Assert.Empty(ctx.Images);
    }

    // ── Measure ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Measure_ExplicitWidthAndHeight_WinOverSource()
    {
        using var source = ImageSource.FromBytes(SolidPng(4, 8))!;
        var size = new Image
        {
            Width = 30,
            Height = 40,
            Source = source,
        }.MeasureOverride(new Size(1000, 1000));
        Assert.Equal(30, size.Width);
        Assert.Equal(40, size.Height);
    }

    [Fact]
    public void Measure_ExplicitWidthOnly_DerivesHeightFromAspect()
    {
        using var source = ImageSource.FromBytes(SolidPng(4, 8))!; // H/W = 2
        var size = new Image { Width = 30, Source = source }.MeasureOverride(new Size(1000, 1000));
        Assert.Equal(30, size.Width);
        Assert.Equal(60, size.Height); // 30 * 8/4
    }

    [Fact]
    public void Measure_ExplicitHeightOnly_DerivesWidthFromAspect()
    {
        using var source = ImageSource.FromBytes(SolidPng(4, 8))!;
        var size = new Image { Height = 40, Source = source }.MeasureOverride(new Size(1000, 1000));
        Assert.Equal(20, size.Width); // 40 * 4/8
        Assert.Equal(40, size.Height);
    }

    [Fact]
    public void Measure_NoExplicit_UsesNaturalSizeCappedToAvailable()
    {
        using var source = ImageSource.FromBytes(SolidPng(16, 8))!;
        var size = new Image { Source = source }.MeasureOverride(new Size(10, 100));
        Assert.Equal(10, size.Width); // natural 16 capped to available 10
        Assert.Equal(8, size.Height); // natural 8 < available 100
    }

    [Fact]
    public void Measure_NoSource_IsZero()
    {
        var size = new Image().MeasureOverride(new Size(500, 500));
        Assert.Equal(0, size.Width);
        Assert.Equal(0, size.Height);
    }

    // ── Ownership ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Dispose_DoesNotDisposeCallerSuppliedSource()
    {
        var source = ImageSource.FromBytes(SolidPng(4, 4))!;
        var image = new Image { Source = source };

        image.Dispose();

        Assert.NotNull(source.ShadowForTest); // caller owns it; the control must not free the pixels
        source.Dispose();
    }

    [Fact]
    public void Dispose_DisposesControlCreatedSource()
    {
        var path = WriteTempPng(4, 4);
        try
        {
            var image = new Image { SourcePath = path };
            var created = image.Source;
            Assert.NotNull(created);

            image.Dispose();

            Assert.Null(created!.ShadowForTest); // control created it via SourcePath, so it owns and frees it
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SourcePath_Replaced_DisposesPreviousControlCreatedSource()
    {
        var path = WriteTempPng(4, 4);
        try
        {
            var image = new Image { SourcePath = path };
            var first = image.Source;

            image.SourcePath = path; // decodes a fresh source; the previous control-created one is freed

            Assert.NotNull(first);
            Assert.Null(first!.ShadowForTest);
            Assert.NotSame(first, image.Source);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ComputeBoxStyle_ClipsOnlyForOverflowingModes()
    {
        Assert.False(
            new Image { SizeMode = ImageSizeMode.Fit }
                .CurrentBoxStyle
                .ClipContent
        );
        Assert.False(
            new Image { SizeMode = ImageSizeMode.Fill }
                .CurrentBoxStyle
                .ClipContent
        );
        Assert.False(
            new Image { SizeMode = ImageSizeMode.Stretch }
                .CurrentBoxStyle
                .ClipContent
        );
        Assert.False(
            new Image { SizeMode = ImageSizeMode.ScaleDown }
                .CurrentBoxStyle
                .ClipContent
        );
        Assert.True(
            new Image { SizeMode = ImageSizeMode.FitWidth }
                .CurrentBoxStyle
                .ClipContent
        );
        Assert.True(
            new Image { SizeMode = ImageSizeMode.FitHeight }
                .CurrentBoxStyle
                .ClipContent
        );
        Assert.True(
            new Image { SizeMode = ImageSizeMode.None }
                .CurrentBoxStyle
                .ClipContent
        );
    }
}
