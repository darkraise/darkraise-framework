namespace Darkraise.Tests.Win32UI;

using System;
using System.IO;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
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
}
