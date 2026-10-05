using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Verification;

public sealed class ImageCompareTests
{
    private static PixelBuffer Solid(int v)
    {
        var b = PixelBuffer.Allocate(8, 8, 4, BitDepth.Eight);
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        for (int c = 0; c < 4; c++)
            b.SetSample(x, y, c, v);
        return b;
    }

    // A non-flat pattern so SSIM's variance and covariance terms are non-zero and the
    // 11×11 window loop genuinely runs (needs each dimension >= 11).
    private static PixelBuffer Textured(int w, int h, bool invert = false)
    {
        var b = PixelBuffer.Allocate(w, h, 4, BitDepth.Eight);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int v = (x * 13 + y * 7) & 0xFF;
            if (invert)
                v = 255 - v;
            b.SetSample(x, y, 0, v);
            b.SetSample(x, y, 1, v);
            b.SetSample(x, y, 2, v);
            b.SetSample(x, y, 3, 255);
        }
        return b;
    }

    private static ToleranceSpec Tol(double max, double? mean = null) =>
        new(max, mean, null, null, ReferenceBasis.Self, null);

    [Fact]
    public void Diff_WithinTolerance_Passes()
    {
        var a = Solid(100);
        var e = Solid(101); // delta 1 everywhere
        var r = ImageCompare.Diff(a, e, Tol(max: 2, mean: 1.5));
        Assert.True(r.Pass);
        Assert.Equal(1, r.MaxDelta);
    }

    [Fact]
    public void Diff_ExceedingMax_FailsAndWritesEvidence()
    {
        var a = Solid(100);
        var e = Solid(150); // delta 50
        var dir = Path.Combine(Path.GetTempPath(), $"diff_{Guid.NewGuid():N}");
        var r = ImageCompare.Diff(a, e, Tol(max: 2), dir);
        Assert.False(r.Pass);
        Assert.Equal(50, r.MaxDelta);
        Assert.True(File.Exists(r.DiffImagePath));
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void Ssim_OfIdenticalImages_IsOne()
    {
        var a = Textured(20, 20);
        Assert.Equal(1.0, ImageCompare.Ssim(a, a), precision: 6);
    }

    [Fact]
    public void Ssim_OfDistinctImages_IsWellBelowOne()
    {
        var a = Textured(20, 20);
        var b = Textured(20, 20, invert: true); // anti-correlated content
        Assert.True(ImageCompare.Ssim(a, b) < 0.5);
    }

    [Fact]
    public void Ssim_OnMismatchedDimensions_Throws()
    {
        var a = Textured(20, 20);
        var b = Textured(24, 20);
        Assert.Throws<ArgumentException>(() => ImageCompare.Ssim(a, b));
    }

    [Fact]
    public void CompareMasks_IdenticalMattes_IoUIsOne()
    {
        var m = PixelBuffer.Allocate(8, 8, 1, BitDepth.Eight);
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 4; x++)
            m.SetSample(x, y, 0, 255);
        Assert.Equal(1.0, ImageCompare.CompareMasks(m, m).IoU, precision: 6);
    }

    [Fact]
    public void CompareMasks_OnMismatchedDimensions_Throws()
    {
        var a = PixelBuffer.Allocate(8, 8, 1, BitDepth.Eight);
        var b = PixelBuffer.Allocate(8, 4, 1, BitDepth.Eight);
        Assert.Throws<ArgumentException>(() => ImageCompare.CompareMasks(a, b));
    }

    [Fact]
    public void CompareMasks_PartialOverlap_IoUIsOneThird()
    {
        // 4×4 masks: A = rows {0,1} on, B = rows {1,2} on.
        // Intersection = row 1 (4 px); union = rows {0,1,2} (12 px); IoU = 1/3.
        var a = PixelBuffer.Allocate(4, 4, 1, BitDepth.Eight);
        var b = PixelBuffer.Allocate(4, 4, 1, BitDepth.Eight);
        for (int x = 0; x < 4; x++)
        {
            a.SetSample(x, 0, 0, 255);
            a.SetSample(x, 1, 0, 255);
            b.SetSample(x, 1, 0, 255);
            b.SetSample(x, 2, 0, 255);
        }
        var m = ImageCompare.CompareMasks(a, b);
        Assert.True(Math.Abs(m.IoU - 1.0 / 3.0) < 1e-9);
        Assert.True(m.MeanAbsoluteError > 0);
    }
}
