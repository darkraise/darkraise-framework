using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation;

public class TemplateMatcherTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    // 16x16 takes the pre-pass, 17x13 and 6x6 the exhaustive path; each lands at even and odd offsets on both axes.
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

    // The kinds of masked game icon a half-size comparison missed: lines thinner than a block, and blobs with gaps.
    static ImageData Icon(string name)
    {
        const uint pale = 0xFFE4F2EE;
        return name switch
        {
            "cross" => TestImages.CutOut(12, 12, pale, (x, y) => x == y || x + y == 11),
            "thick cross" => TestImages.CutOut(12, 12, pale, (x, y) => x == y || x == y + 1 || x + y == 11 || x + y == 12),
            "ring and arrow" => TestImages.CutOut(31, 32, pale, (x, y) => Ring(x, y, 8, 8, 8, 6) || (y >= 18 && x >= 48 - y)),
            "two discs" => TestImages.CutOut(26, 31, pale, (x, y) => Disc(x, y, 5, 8, 5.5) || Disc(x, y, 20, 14, 5.5)),
            "discs and arc" => TestImages.CutOut(
                31,
                24,
                pale,
                (x, y) => Disc(x, y, 9, 10, 4.5) || Disc(x, y, 21, 10, 6) || Ring(x, y, 15, 2, 20.5, 19.5)
            ),
            "lens" => TestImages.CutOut(18, 18, pale, (x, y) => Disc(x, y, 7, 7, 7.4) || (x > 11 && Math.Abs(x - y) <= 1)),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "No such icon."),
        };

        static bool Disc(int x, int y, double centerX, double centerY, double radius) =>
            (x - centerX) * (x - centerX) + (y - centerY) * (y - centerY) <= radius * radius;

        static bool Ring(int x, int y, double centerX, double centerY, double outer, double inner) =>
            Disc(x, y, centerX, centerY, outer) && !Disc(x, y, centerX, centerY, inner);
    }

    public static TheoryData<string, bool, int, int> MaskedIcons()
    {
        var data = new TheoryData<string, bool, int, int>();
        foreach (var icon in new[] { "cross", "thick cross", "ring and arrow", "two discs", "discs and arc", "lens" })
        {
            foreach (var onNoise in new[] { false, true })
            {
                foreach (var (x, y) in new[] { (20, 10), (21, 10), (20, 11), (21, 11) })
                    data.Add(icon, onNoise, x, y);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(MaskedIcons))]
    public void MatchAndMatchAll_AMaskedIcon_FindItsCopyAtEveryOffset(string icon, bool onNoise, int x, int y)
    {
        var haystack = onNoise ? TestImages.Noise(56, 46, seed: 5) : TestImages.Solid(56, 46, 0xFF283038);
        var template = Icon(icon);
        TestImages.Plant(haystack, template, x, y);
        var match = TemplateMatcher.Match(haystack, template, 0.95, Token);
        AssertSameAsExhaustive(haystack, template, 0.95, match);
        Assert.Equal(AutoRect.FromXYWH(x, y, template.Width, template.Height), match!.Rect);
        Assert.Equal(1, match.Score);
        AssertAllSameAsExhaustive(haystack, template, 0.95, TemplateMatcher.MatchAll(haystack, template, 0.95, Token));
    }

    // The odd last row and column hold the pixels that match, so averages of the blocks before them say 0.749.
    [Fact]
    public void Match_WithItsAgreeingPixelsInAnOddLastRowAndColumn_IsFound()
    {
        var template = TestImages.Solid(9, 9, 0xFF000000);
        var haystack = TestImages.Solid(9, 9, 0xFF000000);
        TestImages.Plant(haystack, TestImages.Solid(8, 8, 0xFF404040), 0, 0);
        var match = TemplateMatcher.Match(haystack, template, 0.8, Token);
        AssertSameAsExhaustive(haystack, template, 0.8, match);
        Assert.Equal(0.8017, match!.Score, 4);
        Assert.Single(TemplateMatcher.MatchAll(haystack, template, 0.8, Token));
        Assert.Null(TemplateMatcher.Match(haystack, template, 0.81, Token));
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

    // A perfect match ends the search with its row, so rows 0 to 11 are all that is looked at here and below.
    [Fact]
    public void Match_ThroughThePrePass_ScoresOnlyThePositionsItKeeps()
    {
        var haystack = TestImages.Noise(64, 48, seed: 7);
        var template = TestImages.Gradient(16, 16);
        TestImages.Plant(haystack, template, 21, 11);
        var stats = new MatchStats();
        var match = TemplateMatcher.Match(haystack, template, 0.95, stats, Token);
        AssertSameAsExhaustive(haystack, template, 0.95, match);
        Assert.Equal(1, stats.Preparations);
        Assert.Equal((64 - 16 + 1) * (11 + 1), stats.PrePassPositions);
        Assert.Equal(1, stats.Candidates);
        Assert.Equal(16, stats.RowsCompared);
        Assert.Equal(0, stats.Abandoned);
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
        Assert.Equal((64 - 6 + 1) * (11 + 1), stats.Candidates);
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

    // The widest block of which every offset still leaves eight whole ones, and none for a shape without whole blocks.
    [Theory]
    [InlineData(18, 11, 1)]
    [InlineData(19, 11, 4)]
    [InlineData(38, 23, 4)]
    [InlineData(39, 23, 8)]
    [InlineData(78, 47, 8)]
    [InlineData(79, 47, 16)]
    public void ThePrePass_ComparesTheLargestBlocksTheTemplateHoldsEnoughOf(int width, int height, int side)
    {
        var haystack = TestImages.Noise(width, height, seed: 1);
        var stats = new MatchStats();
        TemplateMatcher.Match(haystack, TestImages.Gradient(width, height), 0.95, stats, Token);
        Assert.Equal(side, stats.BlockSide);
        Assert.Equal(side > 1 ? 1 : 0, stats.PrePassPositions);

        var lines = TestImages.CutOut(width, height, 0xFFE4F2EE, (x, y) => x % 4 == 0 || y % 4 == 0);
        TemplateMatcher.Match(haystack, lines, 0.95, stats, Token);
        Assert.Equal(1, stats.BlockSide);
    }

    [Fact]
    public void Match_ACopyInAPictureOfNoise_ScoresNoOtherPosition()
    {
        var haystack = TestImages.Noise(800, 500, seed: 3);
        var template = haystack.SubImage(301, 203, 400, 60);
        var stats = new MatchStats();
        var match = TemplateMatcher.Match(haystack, template, 0.95, stats, Token);
        Assert.Equal(AutoRect.FromXYWH(301, 203, 400, 60), match?.Rect);
        Assert.Equal(16, stats.BlockSide);
        Assert.Equal(1, stats.Candidates);
        Assert.Equal(60, stats.RowsCompared);
    }

    [Fact]
    public void MatchAll_OnAFlatPicture_ScoresNoPositionThatOverlapsAMatch()
    {
        var haystack = TestImages.Solid(200, 150, 0xFFF4F4F4);
        var stats = new MatchStats();
        var matches = TemplateMatcher.MatchAll(haystack, TestImages.Solid(24, 16, 0xFFF4F4F4), 0.95, stats, Token);
        Assert.Equal((200 / 24) * (150 / 16), matches.Count);
        Assert.Equal(matches.Count, stats.Candidates);
    }

    // The template is a level darker in one pixel of every block of a side, and lies on the grid at its copy. So the
    // averages of all those blocks are a whole level off, which proves an error as large as the true one and no larger.
    // The 4x4 blocks are the first of a small template. The 2x2 ones come after larger ones, once many
    // positions were scored, as those over the chequered part are: its averages are the copy's.
    [Theory]
    [InlineData(24, 24, 4, 4)]
    [InlineData(40, 24, 8, 2)]
    public void ACopyWhoseAveragesAllRoundTheOtherWay_IsFound(int width, int height, int firstSide, int side)
    {
        var (copy, template) = TemplateLayerTests.TightCase(width, height, side);
        var haystack = TestImages.Noise(80, 60, seed: 9);
        TestImages.Plant(haystack, Chequered(80, 32, 118, 123), 0, 0);
        TestImages.Plant(haystack, copy, 16, 32);
        var minScore = TemplateMatcher.ScoreAt(haystack, template, 16, 32);
        Assert.InRange(minScore, 0.999, 0.9999);
        var stats = new MatchStats();
        var match = TemplateMatcher.Match(haystack, template, minScore, stats, Token);
        Assert.Equal(firstSide, stats.BlockSide);
        AssertSameAsExhaustive(haystack, template, minScore, match);
        Assert.Equal(AutoRect.FromXYWH(16, 32, width, height), match!.Rect);
        AssertAllSameAsExhaustive(haystack, template, minScore, TemplateMatcher.MatchAll(haystack, template, minScore, Token));
    }

    // One grey on every other pixel and a second one between, so that every block averages the grey half way.
    static ImageData Chequered(int width, int height, int one, int other)
    {
        var image = TestImages.Solid(width, height, TestImages.Argb(255, one, one, one));
        for (var i = 0; i < image.Pixels.Length; i++)
        {
            if ((i % width + i / width) % 2 == 0)
                image.Pixels[i] = TestImages.Argb(255, other, other, other);
        }
        return image;
    }

    // Averages of 16x16 pixels of noise are all alike, so they rule out nothing here; those of 4x4 do.
    [Fact]
    public void Match_WhereTheLargestBlocksSayNothing_LeavesTheRestToSmallerOnes()
    {
        var haystack = TestImages.Noise(300, 200, seed: 3);
        var stats = new MatchStats();
        Assert.Null(TemplateMatcher.Match(haystack, TestImages.Noise(100, 60, seed: 4), 0.95, stats, Token));
        Assert.Equal(16, stats.BlockSide);
        Assert.Equal((300 - 100 + 1) * (200 - 60 + 1), stats.PrePassPositions);
        Assert.InRange(stats.Candidates, 1, stats.PrePassPositions / 100);
    }

    // Both copies are two levels off in every pixel, but only the upper one's averages show it, so the lower is scored first.
    [Fact]
    public void OfTwoEquallyGoodPositions_TheUpperWins_ThoughItsAveragesLookWorse()
    {
        var template = TestImages.Solid(24, 24, TestImages.Argb(255, 100, 100, 100));
        var haystack = TestImages.Noise(80, 90, seed: 9);
        TestImages.Plant(haystack, TestImages.Solid(24, 24, TestImages.Argb(255, 102, 102, 102)), 41, 7);
        TestImages.Plant(haystack, Chequered(24, 24, 98, 102), 6, 50);
        Assert.Equal(TemplateMatcher.ScoreAt(haystack, template, 41, 7), TemplateMatcher.ScoreAt(haystack, template, 6, 50));
        var match = TemplateMatcher.Match(haystack, template, 0.95, Token);
        Assert.Equal(AutoRect.FromXYWH(41, 7, 24, 24), match?.Rect);
        var all = TemplateMatcher.MatchAll(haystack, template, 0.95, Token);
        Assert.Equal([AutoRect.FromXYWH(41, 7, 24, 24), AutoRect.FromXYWH(6, 50, 24, 24)], all.Select(m => m.Rect));
    }

    // Black and white tiles average the same grey in every block larger than a tile, so only blocks of its size or smaller
    // tell them from a template of nearly that grey. The position with the lowest bound is scored after each size.
    [Theory]
    [InlineData(8, new long[] { 0, 0, 0, 440 }, 1)]
    [InlineData(4, new long[] { 0, 0, 439, 440 }, 2)]
    [InlineData(2, new long[] { 0, 438, 439, 440 }, 3)]
    public void Match_RulesOutWithEachSizeOfBlocks_WhatTheLargerOnesLeft(int tile, long[] finerPositions, int candidates)
    {
        var (haystack, template) = TilesAndGrey(tile);
        var stats = new MatchStats();
        Assert.Null(TemplateMatcher.Match(haystack, template, 0.95, stats, Token));
        Assert.Equal(16, stats.BlockSide);
        Assert.Equal(441, stats.PrePassPositions);
        Assert.Equal(finerPositions, stats.FinerPositions);
        Assert.Equal(candidates, stats.Candidates);

        // MatchAll averages by smaller blocks once it has read as many pixels without them.
        var all = new MatchStats();
        Assert.Empty(TemplateMatcher.MatchAll(haystack, template, 0.95, all, Token));
        Assert.Equal(finerPositions.Select(count => count > 0), all.FinerPositions.Select(count => count > 0));
        Assert.InRange(all.Candidates, 1, 40);
    }

    static (ImageData Haystack, ImageData Template) TilesAndGrey(int tile)
    {
        var haystack = TestImages.Solid(180, 116, 0xFF000000);
        TestImages.Plant(haystack, TestImages.CutOut(180, 116, 0xFFFFFFFF, (x, y) => (x / tile + y / tile) % 2 == 0), 0, 0);
        return (haystack, TestImages.Solid(160, 96, TestImages.Argb(255, 118, 118, 118)));
    }

    // No blocks tell tiles of one pixel from grey, so every position goes through every loop: Match takes 21 rows, then
    // the three smaller sizes of blocks from steps 23, 464 and 904 on, then the scores from step 1343 on, and MatchAll
    // scores right after its rows. Cancelled within a loop, a search may finish the position it is at, which takes four
    // steps at most.
    [Theory]
    [InlineData(false, 5)]
    [InlineData(false, 200)]
    [InlineData(false, 700)]
    [InlineData(false, 1100)]
    [InlineData(false, 1500)]
    [InlineData(true, 5)]
    [InlineData(true, 200)]
    public void MatchAndMatchAll_CancelledWithinAnyLoop_StopThere(bool all, int step)
    {
        var (haystack, template) = TilesAndGrey(1);
        AssertStopsWithinAPosition(haystack, template, all, step);
    }

    // One row can hold thousands of positions, and each may cost a comparison of the whole template: where the averages prove
    // nothing at all, in Match, and where a shape of thin lines leaves no whole block to average.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MatchAndMatchAll_CancelledWithinARow_StopBeforeItsEnd(bool lines, bool all)
    {
        var template = TestImages.CutOut(160, 96, 0xFF808080, (x, y) => !lines || x % 4 == 0 || y % 4 == 0);
        AssertStopsWithinAPosition(GreyWithDots(), template, all, step: 5);
    }

    // Every fourth pixel is a level lighter, which each average rounds away, so no bound is above 0 and no score is 1.
    static ImageData GreyWithDots()
    {
        var picture = TestImages.Solid(180, 116, 0xFF808080);
        TestImages.Plant(picture, TestImages.CutOut(180, 116, 0xFF818181, (x, y) => x % 2 == 0 && y % 2 == 0), 0, 0);
        return picture;
    }

    // Until then every match waits, because a position still to be scored could be better.
    [Fact]
    public void MatchAll_CancelledAfterTheLastScore_DoesNotSortOutTheMatches()
    {
        using var cancel = new CancellationTokenSource();
        var stats = new MatchStats();
        stats.Counted = () =>
        {
            if (stats.Candidates == 21 * 21)
                cancel.Cancel();
        };
        Assert.ThrowsAny<OperationCanceledException>(() =>
            Search(GreyWithDots(), TestImages.Solid(160, 96, 0xFF808080), all: true, stats, cancel.Token)
        );
    }

    // Sorted at once, the millions of positions a large plain picture leaves hold a search for up to a second.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MatchAndMatchAll_CancelledWhileSorting_StopThere(bool all)
    {
        var haystack = TestImages.Solid(500, 400, TestImages.Argb(255, 128, 128, 128));
        var template = TestImages.Solid(24, 24, TestImages.Argb(255, 131, 131, 131));
        var stats = new MatchStats();
        Search(haystack, template, all, stats, Token);
        Assert.Equal((477 * 377 + TemplateMatcher.SortedAtOnce - 1) / TemplateMatcher.SortedAtOnce, stats.SortedPieces);

        using var cancel = new CancellationTokenSource();
        var stopped = new MatchStats();
        stopped.Counted = () =>
        {
            if (stopped.SortedPieces == 2)
                cancel.Cancel();
        };
        Assert.ThrowsAny<OperationCanceledException>(() => Search(haystack, template, all, stopped, cancel.Token));
        Assert.Equal(2, stopped.SortedPieces);
    }

    static void Search(ImageData haystack, ImageData template, bool all, MatchStats stats, CancellationToken token)
    {
        if (all)
            TemplateMatcher.MatchAll(haystack, template, 0.95, stats, token);
        else
            TemplateMatcher.Match(haystack, template, 0.95, stats, token);
    }

    static void AssertStopsWithinAPosition(ImageData haystack, ImageData template, bool all, int step)
    {
        using var cancel = new CancellationTokenSource();
        var steps = 0;
        var stats = new MatchStats
        {
            Counted = () =>
            {
                if (++steps == step)
                    cancel.Cancel();
            },
        };
        Assert.ThrowsAny<OperationCanceledException>(() => Search(haystack, template, all, stats, cancel.Token));
        Assert.InRange(steps, step, step + 3);
    }

    // The same with a real clock and another thread. Nothing can be ruled out in this picture, so an uncancelled search
    // scores all 416,000 positions.
    [Fact]
    public void MatchAndMatchAll_CancelledFromAnotherThread_StopPromptly()
    {
        var random = new Random(5);
        var haystack = TestImages.Solid(1365, 500, 0xFF808080);
        for (var i = 0; i < haystack.Pixels.Length; i++)
            haystack.Pixels[i] += (uint)random.Next(2);
        var template = TestImages.Solid(400, 70, 0xFF808080);
        using (var cancel = new TimedCancellation(100))
            Cancellation.AssertPrompt(() => TemplateMatcher.Match(haystack, template, 0.95, cancel.Token), 2000);
        using (var cancel = new TimedCancellation(100))
            Cancellation.AssertPrompt(() => TemplateMatcher.MatchAll(haystack, template, 0.95, cancel.Token), 2000);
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

    // The averages of smaller blocks take as much memory again for each size, and most searches need none of them.
    [Theory]
    [InlineData(1000)] // 16x16 blocks
    [InlineData(6)] // Lines between whole blocks of 8x8 pixels and no larger ones.
    public void Freeze_AveragesOnlyTheBlocksASearchStartsWith(int gap)
    {
        var template = TestImages.CutOut(480, 320, 0xFF808080, (x, y) => (x + 1) % (gap + 8) != 0 && (y + 1) % (gap + 8) != 0);
        var before = GC.GetAllocatedBytesForCurrentThread();
        TemplateMatcher.Freeze(template);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        // Eight bytes a pixel for the sums, and four each for the pixels and the averages.
        Assert.InRange(bytes, 16 * 480 * 320, 18 * 480 * 320);
    }

    [Fact]
    public void AFrozenTemplate_IsMatchedFromSeveralThreadsAtOnce()
    {
        var haystack = TestImages.Noise(200, 120, seed: 7);
        var template = TestImages.Gradient(40, 24);
        TestImages.Plant(haystack, template, 21, 11, noise: 9);
        TestImages.Plant(haystack, template, 90, 62, noise: 12);
        var expected = TemplateMatcher.MatchAll(haystack, template, 0.9, Token).Select(m => (m.Rect, m.Score)).ToArray();
        Assert.Equal(2, expected.Length);
        TemplateMatcher.Freeze(template);
        Parallel.For(
            0,
            16,
            _ =>
            {
                var match = TemplateMatcher.Match(haystack, template, 0.9, Token);
                Assert.Equal(expected[0], (match!.Rect, match.Score));
                var all = TemplateMatcher.MatchAll(haystack, template, 0.9, Token);
                Assert.Equal(expected, all.Select(m => (m.Rect, m.Score)));
            }
        );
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
