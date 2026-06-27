namespace Darkraise.Tests.Win32UI;

using System;
using System.IO;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

public class AppIconTests
{
    private static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
    );

    private static string WriteTempPng()
    {
        var path = Path.Combine(Path.GetTempPath(), "appicon-" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(path, OnePixelPng);
        return path;
    }

    [Fact]
    public void FromKind_CreateControl_IsIconWithKindAndBrandSize()
    {
        var ctrl = AppIcon.FromKind(IconKind.House).CreateControl();
        var icon = Assert.IsType<Icon>(ctrl);
        Assert.Equal(IconKind.House, icon.Kind);
        Assert.Equal(18f, icon.IconSize);
    }

    [Fact]
    public void FromFile_CreateControl_IsChromelessImageView()
    {
        var path = WriteTempPng();
        try
        {
            var ctrl = AppIcon.FromFile(path).CreateControl();
            var iv = Assert.IsType<ImageView>(ctrl);
            Assert.False(iv.ShowCheckerboard);
            Assert.True(iv.HasImage);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void FromFile_Rasterize_CenterPadsToSquare()
    {
        var path = WriteTempPng(); // 1x1 source
        try
        {
            var r = AppIcon.FromFile(path).Rasterize(16);
            Assert.NotNull(r);
            Assert.Equal(16, r!.Value.Width);
            Assert.Equal(16, r.Value.Height);
            Assert.Equal(16 * 16 * 4, r.Value.Bgra.Length);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
