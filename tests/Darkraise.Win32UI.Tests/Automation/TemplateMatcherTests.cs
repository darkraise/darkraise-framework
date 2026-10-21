using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation;

public class TemplateMatcherTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    // 16x16 and 17x13 take the pre-pass, 6x6 the exhaustive path; each lands at even and odd offsets on both axes.
    public static TheoryData<int, int, int, int> Placements()
    {
        var data = new TheoryData<int, int, int, int>();
        foreach (var (width, height) in new[] { (16, 16), (17, 13), (6, 6) })
        {
            foreach (var (x, y) in new[] { (20, 10), (21, 10), (20, 11), (21, 11) })
                data.Add(x, y, width, height);
        }
        return data;
    }

    static void AssertSameAsExhaustive(ImageData haystack, ImageData template, double minScore, ImageMatch? match)
    {
        var expected = TestImages.Exhaustive(haystack, template, minScore);
        Assert.NotNull(expected);
        Assert.NotNull(match);
        Assert.Equal(AutoRect.FromXYWH(expected.Value.X, expected.Value.Y, template.Width, template.Height), match.Rect);
        Assert.Equal(expected.Value.Score, match.Score);
    }

    static void AssertAllSameAsExhaustive(
        ImageData haystack,
        ImageData template,
        double minScore,
        IReadOnlyList<ImageMatch> matches
    ) =>
        Assert.Equal(
            TestImages
                .ExhaustiveAll(haystack, template, minScore)
                .Select(e => (AutoRect.FromXYWH(e.X, e.Y, template.Width, template.Height), e.Score)),
            matches.Select(m => (m.Rect, m.Score))
        );

    public static TheoryData<int, int, int, int, bool> BorderPlacements()
    {
        var data = new TheoryData<int, int, int, int, bool>();
        foreach (var (hayW, hayH) in new[] { (64, 48), (63, 47) })
        {
            foreach (var (w, h) in new[] { (16, 16), (17, 13), (6, 6) })
            {
                foreach (var farCorner in new[] { false, true })
                    data.Add(hayW, hayH, w, h, farCorner);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Placements))]
    public void Match_AnExactCopy_ScoresOneAtItsPosition(int x, int y, int width, int height)
    {
        var haystack = TestImages.Noise(64, 48, seed: 7);
        var template = TestImages.Gradient(width, height);
        TestImages.Plant(haystack, template, x, y);
        var match = TemplateMatcher.Match(haystack, template, 0.95, Token);
        AssertSameAsExhaustive(haystack, template, 0.95, match);
        Assert.Equal(AutoRect.FromXYWH(x, y, width, height), match!.Rect);
        Assert.Equal(1, match.Score);
    }

    [Theory]
    [MemberData(nameof(Placements))]
    public void Match_ANoisyCopy_MatchesTheExhaustiveScan(int x, int y, int width, int height)
    {
        var haystack = TestImages.Noise(64, 48, seed: 9);
        var template = TestImages.Gradient(width, height);
        TestImages.Plant(haystack, template, x, y, noise: 6, seed: 3);
        var match = TemplateMatcher.Match(haystack, template, 0.95, Token);
        AssertSameAsExhaustive(haystack, template, 0.95, match);
        Assert.Equal(AutoRect.FromXYWH(x, y, width, height), match!.Rect);
        Assert.InRange(match.Score, 0.95, 0.999);
    }

    // A crop of noise changes every 2x2 average when it moves one pixel, unlike the smooth gradient above.
    [Theory]
    [InlineData(20, 10)]
    [InlineData(21, 10)]
    [InlineData(20, 11)]
    [InlineData(21, 11)]
    public void ATexturedCrop_IsFoundAtEveryOffset(int x, int y)
    {
        var haystack = TestImages.Noise(64, 48, seed: 13);
        var template = haystack.SubImage(x, y, 16, 16);
        var match = TemplateMatcher.Match(haystack, template, 0.95, Token);
        Assert.Equal(AutoRect.FromXYWH(x, y, 16, 16), match?.Rect);
        Assert.Equal(1, match!.Score);
        var all = TemplateMatcher.MatchAll(haystack, template, 0.95, Token);
        Assert.Equal([AutoRect.FromXYWH(x, y, 16, 16)], all.Select(m => m.Rect));
    }

    [Theory]
    [InlineData(9, 7)]
    [InlineData(10, 8)]
    public void Match_AMaskedTemplate_IgnoresItsTransparentPixels(int x, int y)
    {
        var haystack = TestImages.Noise(40, 30, seed: 11);
        var template = TestImages.Gradient(12, 10);
        TestImages.Plant(haystack, template, x, y);
        var masked = (uint[])template.Pixels.Clone();
        for (var ty = 0; ty < 10; ty++)
        {
            for (var tx = 0; tx < 12; tx++)
            {
                if (tx < 4 || (tx >= 8 && ty < 4))
                {
                    masked[ty * 12 + tx] = 0x00FFFFFF;
                    haystack.Pixels[(y + ty) * 40 + x + tx] = 0xFF000000u | (uint)((tx * 37 + ty * 91) * 7919 % 0x1000000);
                }
            }
        }
        var maskedTemplate = new ImageData(masked, 12, 10);
        var match = TemplateMatcher.Match(haystack, maskedTemplate, 0.95, Token);
        AssertSameAsExhaustive(haystack, maskedTemplate, 0.95, match);
        Assert.Equal(AutoRect.FromXYWH(x, y, 12, 10), match!.Rect);
        Assert.Equal(1, match.Score);
    }

    [Fact]
    public void Match_AFlatTemplate_FindsItsOnlyCopy()
    {
        var haystack = TestImages.Noise(40, 30, seed: 13);
        var template = TestImages.Solid(10, 10, TestImages.Argb(255, 30, 120, 200));
        TestImages.Plant(haystack, template, 15, 11);
        var match = TemplateMatcher.Match(haystack, template, 0.95, Token);
        AssertSameAsExhaustive(haystack, template, 0.95, match);
        Assert.Equal(AutoRect.FromXYWH(15, 11, 10, 10), match!.Rect);
    }

    static (ImageData Haystack, ImageData Template) ThreeNearCopies(int width, int height)
    {
        var haystack = TestImages.Noise(90, 40, seed: 17);
        var template = TestImages.Gradient(width, height);
        TestImages.Plant(haystack, template, 3, 5, noise: 20, seed: 1);
        TestImages.Plant(haystack, template, 31, 20, noise: 4, seed: 2);
        TestImages.Plant(haystack, template, 60, 9, noise: 10, seed: 3);
        return (haystack, template);
    }

    [Theory]
    [InlineData(16, 12)]
    [InlineData(6, 5)]
    public void Match_OfSeveralNearCopies_ReturnsTheBestLikeTheExhaustiveScan(int width, int height)
    {
        var (haystack, template) = ThreeNearCopies(width, height);
        var match = TemplateMatcher.Match(haystack, template, 0.9, Token);
        AssertSameAsExhaustive(haystack, template, 0.9, match);
        Assert.Equal(31, match!.Rect.Left);
    }

    [Theory]
    [InlineData(16, 12)]
    [InlineData(6, 5)]
    public void MatchAll_KeepsNonOverlappingMatchesBestFirst(int width, int height)
    {
        var (haystack, template) = ThreeNearCopies(width, height);
        var matches = TemplateMatcher.MatchAll(haystack, template, 0.9, Token);
        Assert.Equal([31, 60, 3], matches.Select(match => match.Rect.Left));
        Assert.All(matches, match => Assert.True(match.Score >= 0.9));
        Assert.True(matches[0].Score >= matches[1].Score && matches[1].Score >= matches[2].Score);
        for (var i = 0; i < matches.Count; i++)
        {
            for (var j = i + 1; j < matches.Count; j++)
                Assert.False(matches[i].Rect.IntersectsWith(matches[j].Rect));
        }
        AssertAllSameAsExhaustive(haystack, template, 0.9, matches);
    }

    [Theory]
    [MemberData(nameof(BorderPlacements))]
    public void MatchAndMatchAll_AtTheHaystackBorder_MatchTheExhaustiveScan(int hayW, int hayH, int w, int h, bool farCorner)
    {
        var haystack = TestImages.Noise(hayW, hayH, seed: 21);
        var template = TestImages.Gradient(w, h);
        var x = farCorner ? hayW - w : 0;
        var y = farCorner ? hayH - h : 0;
        TestImages.Plant(haystack, template, x, y);
        var match = TemplateMatcher.Match(haystack, template, 0.95, Token);
        AssertSameAsExhaustive(haystack, template, 0.95, match);
        Assert.Equal(AutoRect.FromXYWH(x, y, w, h), match!.Rect);
        Assert.Equal(1, match.Score);
        AssertAllSameAsExhaustive(haystack, template, 0.95, TemplateMatcher.MatchAll(haystack, template, 0.95, Token));
    }

    [Theory]
    [InlineData(16, 16)]
    [InlineData(17, 13)]
    public void MatchAndMatchAll_OfATemplateTheSizeOfTheHaystack_MatchTheExhaustiveScan(int w, int h)
    {
        var haystack = TestImages.Noise(w, h, seed: 23);
        var template = TestImages.Gradient(w, h);
        TestImages.Plant(haystack, template, 0, 0, noise: 6, seed: 4);
        var match = TemplateMatcher.Match(haystack, template, 0.9, Token);
        AssertSameAsExhaustive(haystack, template, 0.9, match);
        Assert.Equal(AutoRect.FromXYWH(0, 0, w, h), match!.Rect);
        AssertAllSameAsExhaustive(haystack, template, 0.9, TemplateMatcher.MatchAll(haystack, template, 0.9, Token));
    }

    [Fact]
    public void MatchAndMatchAll_OfASinglePixelTemplate_MatchTheExhaustiveScan()
    {
        var haystack = TestImages.Noise(63, 47, seed: 25);
        var template = TestImages.Solid(1, 1, TestImages.Argb(255, 30, 120, 200));
        TestImages.Plant(haystack, template, 62, 46);
        var match = TemplateMatcher.Match(haystack, template, 0.95, Token);
        AssertSameAsExhaustive(haystack, template, 0.95, match);
        Assert.Equal(1, match!.Score);
        AssertAllSameAsExhaustive(haystack, template, 0.95, TemplateMatcher.MatchAll(haystack, template, 0.95, Token));
    }

    [Fact]
    public void Match_WithNoPositionReachingMinScore_FindsNothing()
    {
        var haystack = TestImages.Noise(40, 30, seed: 19);
        var template = TestImages.Gradient(10, 10);
        Assert.Null(TemplateMatcher.Match(haystack, template, 0.95, Token));
        Assert.Empty(TemplateMatcher.MatchAll(haystack, template, 0.95, Token));
    }

    [Fact]
    public void Match_OfATemplateLargerThanTheHaystack_FindsNothing()
    {
        var haystack = TestImages.Noise(8, 8, seed: 1);
        var template = TestImages.Gradient(9, 4);
        Assert.Null(TemplateMatcher.Match(haystack, template, 0.95, Token));
        Assert.Empty(TemplateMatcher.MatchAll(haystack, template, 0.95, Token));
    }

    [Fact]
    public void Match_OfAFullyTransparentTemplate_Throws()
    {
        var haystack = TestImages.Noise(8, 8, seed: 1);
        var template = new ImageData(new uint[4], 2, 2);
        Assert.Throws<ArgumentException>(() => TemplateMatcher.Match(haystack, template, 0.95, Token));
        Assert.Throws<ArgumentException>(() => TemplateMatcher.MatchAll(haystack, template, 0.95, Token));
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    [InlineData(double.NaN)]
    public void Match_WithMinScoreOutOfRange_Throws(double minScore)
    {
        var haystack = TestImages.Noise(8, 8, seed: 1);
        var template = TestImages.Gradient(2, 2);
        Assert.Throws<ArgumentOutOfRangeException>(() => TemplateMatcher.Match(haystack, template, minScore, Token));
        Assert.Throws<ArgumentOutOfRangeException>(() => TemplateMatcher.MatchAll(haystack, template, minScore, Token));
    }

    [Fact]
    public void Match_PreCancelled_Throws()
    {
        var cancelled = new CancellationToken(canceled: true);
        var haystack = TestImages.Noise(64, 48, seed: 1);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            TemplateMatcher.Match(haystack, TestImages.Gradient(16, 16), 0.95, cancelled)
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            TemplateMatcher.MatchAll(haystack, TestImages.Gradient(6, 6), 0.95, cancelled)
        );
    }

    [Fact]
    public void PreCancelled_WithATemplateLargerThanTheHaystack_Throws()
    {
        var cancelled = new CancellationToken(canceled: true);
        var haystack = TestImages.Solid(1, 1, TestImages.Argb(255, 10, 20, 30));
        var template = TestImages.Solid(2, 2, TestImages.Argb(255, 10, 20, 30));
        Assert.ThrowsAny<OperationCanceledException>(() => TemplateMatcher.Match(haystack, template, 0.95, cancelled));
        Assert.ThrowsAny<OperationCanceledException>(() => TemplateMatcher.MatchAll(haystack, template, 0.95, cancelled));
        Assert.ThrowsAny<OperationCanceledException>(() => ImageFinder.Match(haystack, template, 0.95, cancelled));
        Assert.ThrowsAny<OperationCanceledException>(() => ImageFinder.MatchAll(haystack, template, 0.95, cancelled));
    }

    [Fact]
    public void ScoreAt_IsOneMinusTheMeanChannelDifference()
    {
        var haystack = new ImageData([0xFF800000], 1, 1);
        var template = new ImageData([0xFF850000], 1, 1);
        Assert.Equal(1 - 5.0 / 765, TemplateMatcher.ScoreAt(haystack, template, 0, 0));
        Assert.Equal(1, TemplateMatcher.ScoreAt(haystack, new ImageData([0x00850000], 1, 1), 0, 0));
    }

    [Fact]
    public void AMatchWithoutAScore_ScoresOne() => Assert.Equal(1, new ImageMatch(AutoRect.FromXYWH(1, 2, 3, 4)).Score);

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void AMatch_RejectsAScoreThatIsNaNOrOutsideZeroToOne(double score) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ImageMatch(AutoRect.FromXYWH(1, 2, 3, 4), score));

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    [InlineData(1.0)]
    public void AMatch_KeepsAScoreFromZeroToOne(double score) =>
        Assert.Equal(score, new ImageMatch(AutoRect.FromXYWH(1, 2, 3, 4), score).Score);

    [Fact]
    public void Match_ThroughThePrePass_ScoresOnlyThePositionsItKeeps()
    {
        var haystack = TestImages.Noise(64, 48, seed: 7);
        var template = TestImages.Gradient(16, 16);
        TestImages.Plant(haystack, template, 21, 11);
        var stats = new MatchStats();
        var match = TemplateMatcher.Match(haystack, template, 0.95, stats, Token);
        AssertSameAsExhaustive(haystack, template, 0.95, match);
        var positions = (64 - 16 + 1) * (48 - 16 + 1);
        Assert.Equal(1, stats.Preparations);
        Assert.Equal(positions, stats.PrePassPositions);
        Assert.InRange(stats.Candidates, 1, positions / 10);
        Assert.True(stats.Abandoned > 0, "no position was abandoned");
        Assert.True(stats.RowsCompared < stats.Candidates * 16, $"{stats.RowsCompared} rows for {stats.Candidates} positions");
    }

    [Fact]
    public void Match_WithoutThePrePass_AbandonsMostPositionsEarly()
    {
        var haystack = TestImages.Noise(64, 48, seed: 7);
        var template = TestImages.Gradient(6, 6);
        TestImages.Plant(haystack, template, 21, 11);
        var stats = new MatchStats();
        AssertSameAsExhaustive(haystack, template, 0.95, TemplateMatcher.Match(haystack, template, 0.95, stats, Token));
        Assert.Equal(0, stats.PrePassPositions);
        Assert.Equal((64 - 6 + 1) * (48 - 6 + 1), stats.Candidates);
        Assert.True(stats.RowsCompared < stats.Candidates * 6 / 2, $"{stats.RowsCompared} rows for {stats.Candidates} positions");
    }

    [Fact]
    public void Match_AbandonsAtTheBestScoreSoFar_SoItComparesLessThanMatchAll()
    {
        var (haystack, template) = ThreeNearCopies(16, 12);
        var best = new MatchStats();
        var all = new MatchStats();
        TemplateMatcher.Match(haystack, template, 0.9, best, Token);
        TemplateMatcher.MatchAll(haystack, template, 0.9, all, Token);
        Assert.Equal(all.Candidates, best.Candidates);
        Assert.True(best.Abandoned > all.Abandoned, $"Match abandoned {best.Abandoned}, MatchAll {all.Abandoned}");
        Assert.True(
            best.RowsCompared < all.RowsCompared,
            $"Match compared {best.RowsCompared} rows, MatchAll {all.RowsCompared}"
        );
    }

    [Fact]
    public void Match_PreparesATemplateForEverySearch_SoAChangeIsSeen()
    {
        var haystack = TestImages.Noise(64, 48, seed: 7);
        var template = TestImages.Gradient(16, 16);
        TestImages.Plant(haystack, template, 21, 11);
        var first = new MatchStats();
        Assert.NotNull(TemplateMatcher.Match(haystack, template, 0.95, first, Token));
        for (var i = 0; i < template.Pixels.Length; i++)
            template.Pixels[i] ^= 0x00FFFFFF;
        var second = new MatchStats();
        Assert.Null(TemplateMatcher.Match(haystack, template, 0.95, second, Token));
        Array.Fill(template.Pixels, 0u);
        Assert.Throws<ArgumentException>(() => TemplateMatcher.Match(haystack, template, 0.95, Token));
        Assert.Equal(1, first.Preparations);
        Assert.Equal(1, second.Preparations);
        Assert.False(TemplateMatcher.IsFrozen(template));
    }

    [Fact]
    public void AFrozenTemplate_KeepsItsPreparation()
    {
        var haystack = TestImages.Noise(64, 48, seed: 7);
        var template = TestImages.Gradient(16, 16);
        TestImages.Plant(haystack, template, 21, 11);
        TemplateMatcher.Freeze(template);
        var stats = new MatchStats();
        AssertSameAsExhaustive(haystack, template, 0.95, TemplateMatcher.Match(haystack, template, 0.95, stats, Token));
        Assert.True(TemplateMatcher.IsFrozen(template));
        Assert.Equal(0, stats.Preparations);
    }

    [Fact]
    public void PreCancelled_WithAnInvalidArgument_ReportsTheArgument()
    {
        var cancelled = new CancellationToken(canceled: true);
        var haystack = TestImages.Noise(16, 16, seed: 1);
        var template = TestImages.Gradient(4, 4);
        var transparent = new ImageData(new uint[16], 4, 4);
        Assert.Throws<ArgumentOutOfRangeException>(() => TemplateMatcher.Match(haystack, template, 1.5, cancelled));
        Assert.Throws<ArgumentOutOfRangeException>(() => TemplateMatcher.MatchAll(haystack, template, 1.5, cancelled));
        Assert.Throws<ArgumentException>(() => TemplateMatcher.Match(haystack, transparent, 0.9, cancelled));
        Assert.Throws<ArgumentException>(() => TemplateMatcher.MatchAll(haystack, transparent, 0.9, cancelled));
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(0, 3)]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    public void ScoreAt_WhereTheTemplateLeavesTheHaystack_Throws(int x, int y)
    {
        var haystack = TestImages.Noise(4, 4, seed: 1);
        var template = TestImages.Gradient(2, 2);
        Assert.Throws<ArgumentOutOfRangeException>(() => TemplateMatcher.ScoreAt(haystack, template, x, y));
    }

    // Every position ties at score 1, so the kept tiling depends only on the order of equal scores: row, then column.
    [Theory]
    [InlineData(6)]
    [InlineData(10)]
    public void MatchAll_OfAFlatTemplateOnAFlatHaystack_TilesItLikeTheExhaustiveScan(int side)
    {
        var color = TestImages.Argb(255, 30, 120, 200);
        var haystack = TestImages.Solid(40, 30, color);
        var template = TestImages.Solid(side, side, color);
        var matches = TemplateMatcher.MatchAll(haystack, template, 0.95, Token);
        Assert.Equal((40 / side) * (30 / side), matches.Count);
        AssertAllSameAsExhaustive(haystack, template, 0.95, matches);
    }
}
