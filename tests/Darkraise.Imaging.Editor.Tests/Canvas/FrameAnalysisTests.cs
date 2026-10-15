using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Canvas;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class FrameAnalysisTests
{
    private static byte[] Pixels(params (byte B, byte G, byte R, byte A)[] pixels)
    {
        var bytes = new byte[pixels.Length * 4];
        for (int i = 0; i < pixels.Length; i++)
        {
            bytes[i * 4] = pixels[i].B;
            bytes[(i * 4) + 1] = pixels[i].G;
            bytes[(i * 4) + 2] = pixels[i].R;
            bytes[(i * 4) + 3] = pixels[i].A;
        }
        return bytes;
    }

    [Fact]
    public void ARowWhoseWidthIsNotAMultipleOfFour_BinsEveryPixel()
    {
        const int width = 7;
        const int height = 2;
        const int stride = 32;
        var bytes = new byte[stride * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = (y * stride) + (x * 4);
                bytes[offset + 2] = (byte)((y * width) + x + 1);
                bytes[offset + 3] = 255;
            }
            int padding = (y * stride) + (width * 4);
            bytes[padding] = bytes[padding + 1] = bytes[padding + 2] = bytes[padding + 3] = 255;
        }
        var result = new FrameAnalysisResult();

        FrameAnalyzer.Analyze(bytes, stride, width, height, FrameAnalysisRequest.Histogram, ClippingLimits.Default, result);

        Assert.Equal(14, result.PixelCount);
        for (int r = 1; r <= 14; r++)
            Assert.Equal(1, result.R[r]);
        Assert.Equal(0, result.R[255]);
    }

    [Fact]
    public void BinsEveryOpaquePixel_AndSkipsTheLetterbox()
    {
        var pixels = Pixels((10, 20, 30, 255), (10, 20, 30, 255), (0, 0, 0, 0), (255, 255, 255, 255));
        var result = new FrameAnalysisResult();

        FrameAnalyzer.Analyze(pixels, 16, 4, 1, FrameAnalysisRequest.Histogram, ClippingLimits.Default, result);

        Assert.Equal(3, result.PixelCount);
        Assert.Equal(2, result.R[30]);
        Assert.Equal(2, result.G[20]);
        Assert.Equal(2, result.B[10]);
        Assert.Equal(1, result.R[255]);
        Assert.Equal(0, result.R[0]); // the letterbox pixel is not binned as black
        Assert.Equal(2, result.Luma[((30 * 77) + (20 * 151) + (10 * 28)) >> 8]);
        Assert.Equal(1, result.Luma[255]);
        Assert.Equal(4, result.Width);
        Assert.Equal(1, result.Height);
    }

    [Fact]
    public void ReadsRowsByStride()
    {
        // One pixel per row, two pixels of stride: the padding pixel is opaque white and must not be counted.
        var pixels = new byte[16];
        Pixels((0, 0, 50, 255), (255, 255, 255, 255)).CopyTo(pixels, 0);
        Pixels((0, 0, 60, 255), (255, 255, 255, 255)).CopyTo(pixels, 8);
        var result = new FrameAnalysisResult();

        FrameAnalyzer.Analyze(pixels, 8, 1, 2, FrameAnalysisRequest.Histogram, ClippingLimits.Default, result);

        Assert.Equal(2, result.PixelCount);
        Assert.Equal(1, result.R[50]);
        Assert.Equal(1, result.R[60]);
        Assert.Equal(0, result.R[255]);
    }

    [Fact]
    public void AReusedResult_StartsFromEmptyBins()
    {
        var result = new FrameAnalysisResult();
        FrameAnalyzer.Analyze(Pixels((0, 0, 200, 255)), 4, 1, 1, FrameAnalysisRequest.Histogram, ClippingLimits.Default, result);

        FrameAnalyzer.Analyze(Pixels((0, 0, 100, 255)), 4, 1, 1, FrameAnalysisRequest.Histogram, ClippingLimits.Default, result);

        Assert.Equal(1, result.PixelCount);
        Assert.Equal(0, result.R[200]);
        Assert.Equal(1, result.R[100]);
    }

    [Fact]
    public void WithoutTheHistogramFlag_TheBinsAreEmpty()
    {
        var result = new FrameAnalysisResult();
        FrameAnalyzer.Analyze(Pixels((0, 0, 200, 255)), 4, 1, 1, FrameAnalysisRequest.Histogram, ClippingLimits.Default, result);

        FrameAnalyzer.Analyze(Pixels((0, 0, 200, 255)), 4, 1, 1, FrameAnalysisRequest.ClipMask, ClippingLimits.Default, result);

        Assert.Equal(0, result.PixelCount);
        Assert.All(result.R, count => Assert.Equal(0, count));
    }

    [Fact]
    public void WithTheClipMask_ThereIsOneFlagPerPixel()
    {
        var pixels = Pixels((128, 128, 255, 255), (0, 128, 128, 255), (0, 0, 0, 0));
        var result = new FrameAnalysisResult();

        FrameAnalyzer.Analyze(pixels, 12, 3, 1, FrameAnalysisRequest.ClipMask, ClippingLimits.Default, result);

        Assert.NotNull(result.ClipFlags);
        var flags = result.ClipFlags;
        Assert.True(flags.Length >= 3);
        Assert.Equal(ClippingMask.HighR, flags[0]);
        Assert.Equal(ClippingMask.LowB, flags[1]);
        Assert.Equal(0, flags[2]);
    }

    [Fact]
    public void WithoutTheClipMask_ThereAreNoFlags()
    {
        var result = new FrameAnalysisResult();
        FrameAnalyzer.Analyze(Pixels((0, 0, 255, 255)), 4, 1, 1, FrameAnalysisRequest.ClipMask, ClippingLimits.Default, result);

        FrameAnalyzer.Analyze(Pixels((0, 0, 255, 255)), 4, 1, 1, FrameAnalysisRequest.Histogram, ClippingLimits.Default, result);

        Assert.Null(result.ClipFlags);
    }

    [Theory]
    [InlineData(FrameAnalysisRequest.None, false, false)]
    [InlineData(FrameAnalysisRequest.Histogram, false, true)]
    [InlineData(FrameAnalysisRequest.ClipMask, false, true)]
    [InlineData(FrameAnalysisRequest.IncludePreviewFrames, false, false)]
    [InlineData(FrameAnalysisRequest.Histogram, true, false)]
    [InlineData(FrameAnalysisRequest.Histogram | FrameAnalysisRequest.IncludePreviewFrames, true, true)]
    public void OnlyARequestedMeasure_OfAWantedFrame_IsTaken(FrameAnalysisRequest request, bool preview, bool wanted)
    {
        Assert.Equal(wanted, FrameAnalyzer.Wants(request, preview));
    }

    /// <summary>
    /// Spec §6.1's budget: a two-megapixel viewport binned in at most 2 ms, single pass, no allocation. A Release
    /// figure, so a Debug build skips rather than fails.
    /// </summary>
    [Fact]
    [Trait("Category", "Timing")]
    public void BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget()
    {
        Assert.SkipWhen(
            typeof(FrameAnalysisResult).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The 2 ms budget (spec §6.1) is measured in Release: run tools/test.sh --project editor -c Release FrameAnalysis"
        );
        const int width = 1920;
        const int height = 1080;
        var pixels = Photo(width, height);
        var result = new FrameAnalysisResult();
        for (int i = 0; i < 3; i++)
            FrameAnalyzer.Analyze(
                pixels,
                width * 4,
                width,
                height,
                FrameAnalysisRequest.Histogram,
                ClippingLimits.Default,
                result
            );

        var best = TimeSpan.MaxValue;
        for (int i = 0; i < 9; i++)
        {
            long start = Stopwatch.GetTimestamp();
            FrameAnalyzer.Analyze(
                pixels,
                width * 4,
                width,
                height,
                FrameAnalysisRequest.Histogram,
                ClippingLimits.Default,
                result
            );
            var elapsed = Stopwatch.GetElapsedTime(start);
            if (elapsed < best)
                best = elapsed;
        }

        Assert.Equal((long)width * height, result.PixelCount);
        Assert.True(best <= TimeSpan.FromMilliseconds(2), $"the best of nine passes took {best.TotalMilliseconds:F2} ms");
    }

    /// <summary>
    /// Gradients with a little noise: long runs of one bin on neighbouring pixels are the slow case for a histogram,
    /// and a photograph has them.
    /// </summary>
    private static byte[] Photo(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        uint state = 2463534242;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            int noise = (int)(state & 3);
            int o = ((y * width) + x) * 4;
            pixels[o] = (byte)Math.Min(255, (x * 255 / width) + noise);
            pixels[o + 1] = (byte)Math.Min(255, (y * 255 / height) + noise);
            pixels[o + 2] = (byte)(((x + y) / 8) & 0xFF);
            pixels[o + 3] = 255;
        }
        return pixels;
    }
}
