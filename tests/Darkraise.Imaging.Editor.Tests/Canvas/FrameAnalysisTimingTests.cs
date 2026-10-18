using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FrameAnalysisTimingCollectionDefinition
{
    public const string Name = "FrameAnalysisTiming";
}

/// <summary>
/// Spec §6.1's timing budgets, each run with nothing beside it: next to the parallel Canvas classes the 4 ms
/// measurement read 63 to 76 ms (closeout spec section 8), which measured the machine's load rather than the code.
/// </summary>
[Collection(FrameAnalysisTimingCollectionDefinition.Name)]
public sealed class FrameAnalysisTimingTests
{
    private const int Width = 1920;
    private const int Height = 1080;

    private static bool IsDebugBuild =>
        typeof(FrameAnalysisResult).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;

    /// <summary>
    /// Spec §6.1's budget: a two-megapixel viewport binned in at most 2 ms, single pass, no allocation. The figure holds
    /// on the reference machine only, so the test skips elsewhere, and a Debug build skips too. Alone on the
    /// development machine, which is not the reference machine, it measured 4.47 ms on 2026-10-18.
    /// </summary>
    [Fact]
    [Trait("Category", "Timing")]
    public void BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget()
    {
        Assert.SkipWhen(
            IsDebugBuild,
            "The 2 ms budget (spec §6.1) is measured in Release: run tools/test.sh --project editor -c Release FrameAnalysisTiming"
        );
        Assert.SkipUnless(ReferenceMachine.IsCurrent, ReferenceMachine.SkipReason);
        var pixels = Photo(Width, Height);
        var result = new FrameAnalysisResult();
        for (int i = 0; i < 3; i++)
            FrameAnalyzer.Analyze(
                pixels,
                Width * 4,
                Width,
                Height,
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
                Width * 4,
                Width,
                Height,
                FrameAnalysisRequest.Histogram,
                ClippingLimits.Default,
                result
            );
            var elapsed = Stopwatch.GetElapsedTime(start);
            if (elapsed < best)
                best = elapsed;
        }

        Assert.Equal((long)Width * Height, result.PixelCount);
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
