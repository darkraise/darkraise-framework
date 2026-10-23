using System.Diagnostics;
using System.Reflection;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation;

public class ImageFinderScoreTests
{
    static readonly AutoRect Area = AutoRect.FromXYWH(-300, 50, 64, 48);

    static CancellationToken Token => TestContext.Current.CancellationToken;

    // Two noisy copies: (21, 11) scores about 0.988 and (2, 30) about 0.976, so a lost or swapped score shows.
    static (ImageData Haystack, ImageData Template) TwoNoisyCopies()
    {
        var haystack = TestImages.Noise(64, 48, seed: 7);
        var template = TestImages.Gradient(16, 12);
        TestImages.Plant(haystack, template, 21, 11, noise: 6, seed: 3);
        TestImages.Plant(haystack, template, 2, 30, noise: 12, seed: 4);
        return (haystack, template);
    }

    static Func<AutoRect, ImageData> CaptureOf(ImageData image) =>
        rect => rect == Area ? image : throw new InvalidOperationException($"captured {rect}, not {Area}");

    [Fact]
    public void MatchAndMatchAll_AreTheScoredMatcher()
    {
        var (haystack, template) = TwoNoisyCopies();
        var expected = TemplateMatcher.Match(haystack, template, 0.9, Token);
        var match = ImageFinder.Match(haystack, template, 0.9, Token);
        Assert.NotNull(expected);
        Assert.NotNull(match);
        Assert.Equal(expected.Rect, match.Rect);
        Assert.Equal(expected.Score, match.Score);
        Assert.InRange(match.Score, 0.9, 0.999);
        Assert.Equal(
            TemplateMatcher.MatchAll(haystack, template, 0.9, Token).Select(m => (m.Rect, m.Score)),
            ImageFinder.MatchAll(haystack, template, 0.9, Token).Select(m => (m.Rect, m.Score))
        );
    }

    [Fact]
    public void FindByScore_MovesTheMatchByTheAreaAndKeepsItsScore()
    {
        var (haystack, template) = TwoNoisyCopies();
        var inImage = ImageFinder.Match(haystack, template, 0.9, Token)!;
        var match = ImageFinder.FindByScore(Area, template, 0.9, CaptureOf(haystack), Token);
        Assert.NotNull(match);
        Assert.Equal(AutoRect.FromXYWH(-279, 61, 16, 12), match.Rect);
        Assert.Equal(inImage.Score, match.Score);
    }

    [Fact]
    public void FindAllByScore_MovesEveryMatchAndKeepsItsScore()
    {
        var (haystack, template) = TwoNoisyCopies();
        var inImage = ImageFinder.MatchAll(haystack, template, 0.9, Token);
        var matches = ImageFinder.FindAllByScore(Area, template, 0.9, CaptureOf(haystack), Token);
        Assert.Equal([AutoRect.FromXYWH(-279, 61, 16, 12), AutoRect.FromXYWH(-298, 80, 16, 12)], matches.Select(m => m.Rect));
        Assert.Equal(inImage.Select(m => m.Score), matches.Select(m => m.Score));
        Assert.True(matches[0].Score > matches[1].Score);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FindByScoreInWindow_MovesTheMatchByTheClientAreaAndTheSubRect(bool withSubRect)
    {
        var (haystack, template) = TwoNoisyCopies();
        AutoRect? subRect = withSubRect ? AutoRect.FromXYWH(40, 20, 64, 48) : null;
        (AutoRect? Rect, CaptureOptions Options)? captured = null;
        var match = ImageFinder.FindByScoreInWindow(
            template,
            0.9,
            subRect,
            CaptureOptions.PrintWindow,
            (rect, options) =>
            {
                captured = (rect, options);
                return haystack;
            },
            () => AutoRect.FromXYWH(500, 300, 800, 600),
            Token
        );
        Assert.Equal((subRect, CaptureOptions.PrintWindow), captured);
        Assert.NotNull(match);
        var origin = withSubRect ? (X: 540, Y: 320) : (X: 500, Y: 300);
        Assert.Equal(AutoRect.FromXYWH(origin.X + 21, origin.Y + 11, 16, 12), match.Rect);
        Assert.Equal(ImageFinder.Match(haystack, template, 0.9, Token)!.Score, match.Score);
    }

    [Fact]
    public void TheScoredSearches_OfAnAbsentImage_FindNothing()
    {
        var empty = TestImages.Noise(64, 48, seed: 19);
        var template = TestImages.Gradient(16, 12);
        Assert.Null(ImageFinder.FindByScore(Area, template, 0.9, CaptureOf(empty), Token));
        Assert.Empty(ImageFinder.FindAllByScore(Area, template, 0.9, CaptureOf(empty), Token));
    }

    [Fact]
    public void WaitByScore_ReturnsOnceTheImageAppears()
    {
        var (present, template) = TwoNoisyCopies();
        var absent = TestImages.Noise(64, 48, seed: 19);
        var captures = 0;
        var match = ImageFinder.WaitByScore(Area, template, 0.9, 5, _ => ++captures < 3 ? absent : present, Token);
        Assert.Equal(AutoRect.FromXYWH(-279, 61, 16, 12), match.Rect);
        Assert.Equal(3, captures);
    }

    [Fact]
    public void WaitByScore_TimesOutWhileTheImageIsAbsent()
    {
        var absent = TestImages.Noise(64, 48, seed: 19);
        Assert.Throws<TimeoutException>(() =>
            ImageFinder.WaitByScore(Area, TestImages.Gradient(16, 12), 0.9, 0.3, CaptureOf(absent), Token)
        );
    }

    [Fact]
    public void WaitDisappearByScore_IsTrueOnceTheImageIsGone()
    {
        var (present, template) = TwoNoisyCopies();
        var absent = TestImages.Noise(64, 48, seed: 19);
        var captures = 0;
        Assert.True(ImageFinder.WaitDisappearByScore(Area, template, 0.9, 5, _ => ++captures < 3 ? present : absent, Token));
        Assert.Equal(3, captures);
    }

    [Fact]
    public void WaitDisappearByScore_IsFalseWhileTheImageStays()
    {
        var (present, template) = TwoNoisyCopies();
        Assert.False(ImageFinder.WaitDisappearByScore(Area, template, 0.9, 0.3, CaptureOf(present), Token));
    }

    [Fact]
    public void TheToleranceSearch_MatchesAsBeforeAndReportsTheScore()
    {
        var screenshot = new ImageData([0xFF800000], 1, 1);
        var template = new ImageData([0xFF850000], 1, 1);
        Assert.Null(ImageFinder.FindInImage(screenshot, template, 4, Token));
        var match = ImageFinder.FindInImage(screenshot, template, 5, Token);
        Assert.NotNull(match);
        Assert.Equal(AutoRect.FromXYWH(0, 0, 1, 1), match.Rect);
        Assert.Equal(1 - 5.0 / 765, match.Score, 1e-12);
    }

    [Fact]
    public void FindByTolerance_MovesTheMatchByTheAreaAndKeepsItsScore()
    {
        var (haystack, template) = TwoNoisyCopies();
        var match = ImageFinder.FindByTolerance(Area, template, 12, CaptureOf(haystack), Token);
        Assert.NotNull(match);
        Assert.Equal(AutoRect.FromXYWH(-279, 61, 16, 12), match.Rect);
        Assert.Equal(TemplateMatcher.ScoreAt(haystack, template, 21, 11), match.Score);
        Assert.True(match.Score < 1);
    }

    [Fact]
    public void FindAllByTolerance_MovesEveryMatchAndKeepsItsScore()
    {
        var (haystack, template) = TwoNoisyCopies();
        var matches = ImageFinder.FindAllByTolerance(Area, template, 12, CaptureOf(haystack), Token);
        Assert.Equal([AutoRect.FromXYWH(-279, 61, 16, 12), AutoRect.FromXYWH(-298, 80, 16, 12)], matches.Select(m => m.Rect));
        Assert.Equal(
            [TemplateMatcher.ScoreAt(haystack, template, 21, 11), TemplateMatcher.ScoreAt(haystack, template, 2, 30)],
            matches.Select(m => m.Score)
        );
        Assert.NotEqual(matches[0].Score, matches[1].Score);
    }

    [Fact]
    public void TheToleranceSearches_StillAcceptATemplateWithNoOpaquePixel()
    {
        var haystack = TestImages.Noise(8, 8, seed: 1);
        var transparent = new ImageData(new uint[4], 2, 2);
        var match = ImageFinder.FindByTolerance(AutoRect.FromXYWH(10, 20, 8, 8), transparent, 0, _ => haystack, Token);
        Assert.NotNull(match);
        Assert.Equal(AutoRect.FromXYWH(10, 20, 2, 2), match.Rect);
        Assert.Equal(1, match.Score);
        var all = ImageFinder.FindAllInImage(haystack, transparent, 0, Token);
        Assert.NotEmpty(all);
        Assert.All(all, m => Assert.Equal(1, m.Score));
        Assert.Throws<ArgumentException>(() => ImageFinder.Match(haystack, transparent, 0.9, Token));
    }

    [Fact]
    public void TheMinScoreSearches_PreCancelled_ThrowBeforeCapturing()
    {
        var cancelled = new CancellationToken(canceled: true);
        var template = TestImages.Gradient(4, 4);
        var captures = 0;
        ImageData Capture()
        {
            captures++;
            return TestImages.Noise(64, 48, seed: 1);
        }
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ImageFinder.FindByScore(Area, template, 0.95, _ => Capture(), cancelled)
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ImageFinder.FindAllByScore(Area, template, 0.95, _ => Capture(), cancelled)
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ImageFinder.FindByScoreInWindow(
                template,
                0.95,
                null,
                CaptureOptions.Default,
                (_, _) => Capture(),
                () => Area,
                cancelled
            )
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ImageFinder.WaitByScore(Area, template, 0.95, 5, _ => Capture(), cancelled)
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ImageFinder.WaitDisappearByScore(Area, template, 0.95, 5, _ => Capture(), cancelled)
        );
        Assert.Equal(0, captures);
    }

    public static TheoryData<double, bool> InvalidSearches() =>
        new()
        {
            { 1.5, false },
            { double.NaN, false },
            { 0.9, true },
        };

    [Theory]
    [MemberData(nameof(InvalidSearches))]
    public void TheMinScoreSearches_RejectAnInvalidArgument_BeforeCapturing(double minScore, bool transparent)
    {
        var template = transparent ? new ImageData(new uint[16], 4, 4) : TestImages.Gradient(4, 4);
        var expected = transparent ? typeof(ArgumentException) : typeof(ArgumentOutOfRangeException);
        var captures = 0;
        ImageData Capture()
        {
            captures++;
            return TestImages.Noise(64, 48, seed: 1);
        }
        var watch = Stopwatch.StartNew();
        Assert.IsType(expected, Record.Exception(() => ImageFinder.FindByScore(Area, template, minScore, _ => Capture(), Token)));
        Assert.IsType(
            expected,
            Record.Exception(() => ImageFinder.FindAllByScore(Area, template, minScore, _ => Capture(), Token))
        );
        Assert.IsType(
            expected,
            Record.Exception(() =>
                ImageFinder.FindByScoreInWindow(
                    template,
                    minScore,
                    null,
                    CaptureOptions.Default,
                    (_, _) => Capture(),
                    () => Area,
                    Token
                )
            )
        );
        // A wait reports the bad argument at once instead of polling until it times out.
        Assert.IsType(
            expected,
            Record.Exception(() => ImageFinder.WaitByScore(Area, template, minScore, 5, _ => Capture(), Token))
        );
        Assert.IsType(
            expected,
            Record.Exception(() => ImageFinder.WaitDisappearByScore(Area, template, minScore, 5, _ => Capture(), Token))
        );
        Assert.Equal(0, captures);
        Assert.True(watch.ElapsedMilliseconds < 2000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void TheMinScoreWaits_Cancelled_ThrowPromptly()
    {
        var (present, template) = TwoNoisyCopies();
        var absent = TestImages.Noise(64, 48, seed: 19);
        using (var cancel = new TimedCancellation(200))
            Cancellation.AssertPrompt(() => ImageFinder.WaitByScore(Area, template, 0.9, 10, CaptureOf(absent), cancel.Token));
        using (var cancel = new TimedCancellation(200))
            Cancellation.AssertPrompt(() =>
                ImageFinder.WaitDisappearByScore(Area, template, 0.9, 10, CaptureOf(present), cancel.Token)
            );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheToleranceSearchesInAWindow_MoveTheMatchesByTheClientAreaAndTheSubRect(bool withSubRect)
    {
        var (haystack, template) = TwoNoisyCopies();
        AutoRect? subRect = withSubRect ? AutoRect.FromXYWH(40, 20, 64, 48) : null;
        var captured = new List<(AutoRect?, CaptureOptions)>();
        ImageData Capture(AutoRect? rect, CaptureOptions options)
        {
            captured.Add((rect, options));
            return haystack;
        }
        static AutoRect Client() => AutoRect.FromXYWH(500, 300, 800, 600);
        var match = ImageFinder.FindByToleranceInWindow(
            template,
            12,
            subRect,
            CaptureOptions.PrintWindow,
            Capture,
            Client,
            Token
        );
        var matches = ImageFinder.FindAllByToleranceInWindow(
            template,
            12,
            subRect,
            CaptureOptions.PrintWindow,
            Capture,
            Client,
            Token
        );
        Assert.Equal([(subRect, CaptureOptions.PrintWindow), (subRect, CaptureOptions.PrintWindow)], captured);
        var origin = withSubRect ? (X: 540, Y: 320) : (X: 500, Y: 300);
        Assert.NotNull(match);
        Assert.Equal(AutoRect.FromXYWH(origin.X + 21, origin.Y + 11, 16, 12), match.Rect);
        Assert.Equal(
            [AutoRect.FromXYWH(origin.X + 21, origin.Y + 11, 16, 12), AutoRect.FromXYWH(origin.X + 2, origin.Y + 30, 16, 12)],
            matches.Select(m => m.Rect)
        );
    }

    [Theory]
    [InlineData(0xFF102030u, 0xFF102030u, 0, true)]
    [InlineData(0xFF102030u, 0xFF112030u, 0, false)]
    [InlineData(0xFF800000u, 0xFF850000u, 5, true)]
    [InlineData(0xFF800000u, 0xFF850000u, 4, false)]
    [InlineData(0x00102030u, 0xFF102030u, 0, true)]
    public void ColorFinderAndImageFinder_ShareTheToleranceMeaning(uint pixel, uint target, int tolerance, bool expected)
    {
        var color = new PixelColor((byte)(target >> 16), (byte)(target >> 8), (byte)target, (byte)(target >> 24));
        Assert.Equal(expected, ImageFinder.ColorsMatch(pixel, target, tolerance));
        Assert.Equal(expected, ColorFinder.PixelMatches(pixel, color, tolerance));
    }

    [Fact]
    public void EveryPublicTolerance_DefaultsToZero()
    {
        var defaults = new[] { typeof(ImageFinder), typeof(ColorFinder) }
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .SelectMany(method => method.GetParameters())
            .Where(parameter => parameter.Name == "tolerance")
            .ToArray();
        Assert.NotEmpty(defaults);
        Assert.All(defaults, parameter => Assert.Equal(0, parameter.DefaultValue));
    }
}
