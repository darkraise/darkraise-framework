namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

/// <summary>Pinned rect maths for <see cref="ImageFit.Compute"/> across all seven <see cref="ImageSizeMode"/> values.</summary>
public class ImageFitTests
{
    private const float Tolerance = 3; // decimal digits passed to Assert.Equal(double,double,int)

    private static void AssertRect(float x, float y, float width, float height, RectangleF actual)
    {
        Assert.Equal(x, actual.X, Tolerance);
        Assert.Equal(y, actual.Y, Tolerance);
        Assert.Equal(width, actual.Width, Tolerance);
        Assert.Equal(height, actual.Height, Tolerance);
    }

    [Fact]
    public void Fit_IsTheDefaultEnumValue()
    {
        Assert.Equal(ImageSizeMode.Fit, default(ImageSizeMode));
    }

    // Group A: image wider than the (square) box — 200x100 image in a 100x100 box.
    [Theory]
    [InlineData(ImageSizeMode.Fit, 0f, 25f, 100f, 50f, 0f, 0f, 200f, 100f)]
    [InlineData(ImageSizeMode.Fill, 0f, 0f, 100f, 100f, 50f, 0f, 100f, 100f)]
    [InlineData(ImageSizeMode.Stretch, 0f, 0f, 100f, 100f, 0f, 0f, 200f, 100f)]
    [InlineData(ImageSizeMode.FitWidth, 0f, 25f, 100f, 50f, 0f, 0f, 200f, 100f)]
    [InlineData(ImageSizeMode.FitHeight, -50f, 0f, 200f, 100f, 0f, 0f, 200f, 100f)]
    [InlineData(ImageSizeMode.None, -50f, 0f, 200f, 100f, 0f, 0f, 200f, 100f)]
    [InlineData(ImageSizeMode.ScaleDown, 0f, 25f, 100f, 50f, 0f, 0f, 200f, 100f)]
    public void Compute_WideImageInSquareBox(
        ImageSizeMode mode,
        float destX,
        float destY,
        float destW,
        float destH,
        float srcX,
        float srcY,
        float srcW,
        float srcH
    )
    {
        var (dest, src) = ImageFit.Compute(mode, 200f, 100f, 100f, 100f);
        AssertRect(destX, destY, destW, destH, dest);
        AssertRect(srcX, srcY, srcW, srcH, src);
    }

    // Group B: square image in a wide box — 100x100 image in a 200x100 box.
    [Theory]
    [InlineData(ImageSizeMode.Fit, 50f, 0f, 100f, 100f, 0f, 0f, 100f, 100f)]
    [InlineData(ImageSizeMode.Fill, 0f, 0f, 200f, 100f, 0f, 25f, 100f, 50f)]
    [InlineData(ImageSizeMode.Stretch, 0f, 0f, 200f, 100f, 0f, 0f, 100f, 100f)]
    [InlineData(ImageSizeMode.FitWidth, 0f, -50f, 200f, 200f, 0f, 0f, 100f, 100f)]
    [InlineData(ImageSizeMode.FitHeight, 50f, 0f, 100f, 100f, 0f, 0f, 100f, 100f)]
    [InlineData(ImageSizeMode.None, 50f, 0f, 100f, 100f, 0f, 0f, 100f, 100f)]
    [InlineData(ImageSizeMode.ScaleDown, 50f, 0f, 100f, 100f, 0f, 0f, 100f, 100f)]
    public void Compute_SquareImageInWideBox(
        ImageSizeMode mode,
        float destX,
        float destY,
        float destW,
        float destH,
        float srcX,
        float srcY,
        float srcW,
        float srcH
    )
    {
        var (dest, src) = ImageFit.Compute(mode, 100f, 100f, 200f, 100f);
        AssertRect(destX, destY, destW, destH, dest);
        AssertRect(srcX, srcY, srcW, srcH, src);
    }

    // Group C: image and box share the same aspect ratio — 100x100 image in a 200x200 box.
    [Theory]
    [InlineData(ImageSizeMode.Fit, 0f, 0f, 200f, 200f, 0f, 0f, 100f, 100f)]
    [InlineData(ImageSizeMode.Fill, 0f, 0f, 200f, 200f, 0f, 0f, 100f, 100f)]
    [InlineData(ImageSizeMode.Stretch, 0f, 0f, 200f, 200f, 0f, 0f, 100f, 100f)]
    [InlineData(ImageSizeMode.FitWidth, 0f, 0f, 200f, 200f, 0f, 0f, 100f, 100f)]
    [InlineData(ImageSizeMode.FitHeight, 0f, 0f, 200f, 200f, 0f, 0f, 100f, 100f)]
    [InlineData(ImageSizeMode.None, 50f, 50f, 100f, 100f, 0f, 0f, 100f, 100f)]
    [InlineData(ImageSizeMode.ScaleDown, 50f, 50f, 100f, 100f, 0f, 0f, 100f, 100f)] // clamp triggers: Fit would upscale 2x
    public void Compute_EqualAspectRatio(
        ImageSizeMode mode,
        float destX,
        float destY,
        float destW,
        float destH,
        float srcX,
        float srcY,
        float srcW,
        float srcH
    )
    {
        var (dest, src) = ImageFit.Compute(mode, 100f, 100f, 200f, 200f);
        AssertRect(destX, destY, destW, destH, dest);
        AssertRect(srcX, srcY, srcW, srcH, src);
    }

    // Group D: image larger than the box on both axes — ScaleDown must match Fit exactly (no clamp needed).
    [Theory]
    [InlineData(ImageSizeMode.Fit)]
    [InlineData(ImageSizeMode.ScaleDown)]
    public void Compute_ScaleDown_LargerThanBox_MatchesFit_NoClampNeeded(ImageSizeMode mode)
    {
        var (dest, src) = ImageFit.Compute(mode, 400f, 300f, 100f, 100f);
        AssertRect(0f, 12.5f, 100f, 75f, dest);
        AssertRect(0f, 0f, 400f, 300f, src);
    }

    // Group E: image smaller than the box on both axes — Fit upscales, ScaleDown must clamp to native size.
    [Fact]
    public void Compute_Fit_SmallerThanBox_Upscales()
    {
        var (dest, src) = ImageFit.Compute(ImageSizeMode.Fit, 50f, 50f, 300f, 200f);
        AssertRect(50f, 0f, 200f, 200f, dest);
        AssertRect(0f, 0f, 50f, 50f, src);
    }

    [Fact]
    public void Compute_ScaleDown_SmallerThanBox_ClampsToNativeSize()
    {
        var (dest, src) = ImageFit.Compute(ImageSizeMode.ScaleDown, 50f, 50f, 300f, 200f);
        AssertRect(125f, 75f, 50f, 50f, dest);
        AssertRect(0f, 0f, 50f, 50f, src);
    }

    [Theory]
    [InlineData(ImageSizeMode.Fit)]
    [InlineData(ImageSizeMode.Fill)]
    [InlineData(ImageSizeMode.Stretch)]
    [InlineData(ImageSizeMode.FitWidth)]
    [InlineData(ImageSizeMode.FitHeight)]
    [InlineData(ImageSizeMode.None)]
    [InlineData(ImageSizeMode.ScaleDown)]
    public void Compute_ZeroImageWidth_ReturnsEmptyForEveryMode(ImageSizeMode mode)
    {
        var (dest, src) = ImageFit.Compute(mode, 0f, 50f, 100f, 100f);
        Assert.Equal(RectangleF.Empty, dest);
        Assert.Equal(RectangleF.Empty, src);
    }

    [Theory]
    [InlineData(-10f, 50f, 100f, 100f)] // negative image width
    [InlineData(50f, 0f, 100f, 100f)] // zero image height
    [InlineData(50f, -20f, 100f, 100f)] // negative image height
    [InlineData(50f, 50f, 0f, 100f)] // zero box width
    [InlineData(50f, 50f, -100f, 100f)] // negative box width
    [InlineData(50f, 50f, 100f, 0f)] // zero box height
    [InlineData(50f, 50f, 100f, -100f)] // negative box height
    public void Compute_DegenerateDimensions_ReturnEmptyRects(float imgW, float imgH, float boxW, float boxH)
    {
        var (dest, src) = ImageFit.Compute(ImageSizeMode.Fit, imgW, imgH, boxW, boxH);
        Assert.Equal(RectangleF.Empty, dest);
        Assert.Equal(RectangleF.Empty, src);
    }

    [Fact]
    public void Compute_Fill_ZeroBoxHeight_ReturnsEmpty_NotNaN()
    {
        var (dest, src) = ImageFit.Compute(ImageSizeMode.Fill, 100f, 100f, 100f, 0f);
        Assert.Equal(RectangleF.Empty, dest);
        Assert.Equal(RectangleF.Empty, src);
    }
}
