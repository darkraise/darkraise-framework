namespace Darkraise.Tests.Win32UI;

using System;
using System.IO;
using Darkraise.Win32UI.Controls;

public class ImageViewTests
{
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
}
