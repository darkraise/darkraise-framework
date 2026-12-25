using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation;

/// <summary>The scored matcher against a scan that scores every position, on random pictures, masks and thresholds.</summary>
public class TemplateMatcherRandomTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    // The template sizes from which each choice of blocks is made: none, 4x4, 8x8 and 16x16.
    static readonly (int Width, int Height, int Spread)[] s_sizes = [(1, 1, 16), (19, 11, 14), (39, 23, 10), (79, 47, 8)];

    public static TheoryData<int, int> Batches()
    {
        var data = new TheoryData<int, int>();
        for (var size = 0; size < s_sizes.Length; size++)
        {
            for (var seed = 1; seed <= 6; seed++)
                data.Add(size, seed);
        }
        return data;
    }

    static (ImageData Haystack, ImageData Template) RandomPair(int size, Random random)
    {
        var (width, height, spread) = s_sizes[size];
        width += random.Next(spread);
        height += random.Next(spread);
        var haystack = TestImages.RandomPicture(width + random.Next(26), height + random.Next(18), random);
        // A copy, a copy with other pixels here and there, a noisy copy, or a picture that is not in the haystack.
        var source = random.Next(4) == 0 ? TestImages.RandomPicture(haystack.Width, haystack.Height, random) : haystack;
        var template = source.SubImage(
            random.Next(haystack.Width - width + 1),
            random.Next(haystack.Height - height + 1),
            width,
            height
        );
        var (changed, noise) = random.Next(3) switch
        {
            0 => (0, 0),
            1 => (random.Next(1, 40), 255),
            _ => (100, random.Next(1, 50)),
        };
        for (var i = 0; i < template.Pixels.Length; i++)
        {
            if (random.Next(100) < changed)
                template.Pixels[i] = Jitter(template.Pixels[i], noise);
        }
        TestImages.RandomMask(template, random);
        return (haystack, template);

        uint Jitter(uint pixel, int by) =>
            TestImages.Argb(255, Channel(pixel >> 16, by), Channel(pixel >> 8, by), Channel(pixel, by));

        int Channel(uint value, int by) => Math.Clamp((int)(value & 0xFF) + random.Next(-by, by + 1), 0, 255);
    }

    static void AssertFinds(
        (AutoRect Rect, double Score)[] expected,
        ImageData haystack,
        ImageData template,
        double minScore,
        string what
    )
    {
        var match = TemplateMatcher.Match(haystack, template, minScore, Token);
        var found = match is null ? [] : new[] { (match.Rect, match.Score) };
        Assert.True(
            expected.Take(1).SequenceEqual(found),
            $"Match, {what}: {string.Join(", ", found)}, not {expected.FirstOrDefault()}"
        );
        var all = TemplateMatcher.MatchAll(haystack, template, minScore, Token);
        Assert.True(
            expected.SequenceEqual(all.Select(m => (m.Rect, m.Score))),
            $"MatchAll, {what}: {all.Count} matches, not {expected.Length}, or others"
        );
    }

    [Theory]
    [MemberData(nameof(Batches))]
    public void MatchAndMatchAll_EqualAScanOfEveryPosition(int size, int seed)
    {
        var random = new Random(seed * 100 + size);
        for (var i = 0; i < 6; i++)
        {
            var (haystack, template) = RandomPair(size, random);
            double[] thresholds = [0, 0.3, 0.5, 0.8, 0.9, 0.95, 0.99, 0.999, 1];
            var minScore = thresholds[random.Next(thresholds.Length)];
            var what = $"case {i}: {template.Width}x{template.Height} in {haystack.Width}x{haystack.Height} at {minScore}";
            var expected = TestImages
                .ExhaustiveAll(haystack, template, minScore)
                .Select(e => (AutoRect.FromXYWH(e.X, e.Y, template.Width, template.Height), e.Score))
                .ToArray();
            AssertFinds(expected, haystack, template, minScore, what);

            // The best score itself is reached, and the next double above it is not.
            var best = TestImages.Exhaustive(haystack, template, 0)!.Value.Score;
            Assert.Equal(best, TemplateMatcher.Match(haystack, template, best, Token)?.Score);
            if (best < 1)
                Assert.Null(TemplateMatcher.Match(haystack, template, Math.BitIncrement(best), Token));

            TemplateMatcher.Freeze(template, vectors: false);
            AssertFinds(expected, haystack, template, minScore, what + ", as without SSE2");
        }
    }
}
