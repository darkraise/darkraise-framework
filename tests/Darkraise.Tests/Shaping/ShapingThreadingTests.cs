using System.Collections.Concurrent;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Shaping;

/// <summary>
/// Eight threads that share fonts and a block get what one thread gets (shaping plan D11): the fonts' plan caches and
/// lookup digests are filled while the threads race, since each font is created fresh and shaped first by them.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class ShapingThreadingTests
{
    private const int Threads = 8;

    // Every fifth running case of the commit set: each matches HarfBuzz single-threaded, in ShapingConformanceTests.
    [Fact]
    public void Threads_sharing_fonts_shape_every_case_as_HarfBuzz_does()
    {
        ShapingCorpus.Require("shaping", "cases.json");
        ShapingCase[] cases =
        [
            .. ShapingCorpus
                .Sets.Single(set => set.Corpus == "shaping")
                .Cases.Where(ShapingCorpus.IsRunning)
                .Where((_, i) => i % 5 == 0),
        ];
        var fonts = new ConcurrentDictionary<string, ShapingFont>(StringComparer.Ordinal);
        foreach (ShapingCase c in cases)
        {
            ShapingCorpus.Require("shaping", c.Font!);
            ShapingConformanceTests.AddFont(c, fonts);
        }

        var failures = new ConcurrentBag<string>();
        Run(thread =>
        {
            for (int i = 0; i < cases.Length; i++)
            {
                ShapingCase c = cases[(i + (thread * cases.Length / Threads)) % cases.Length];
                if (ShapingConformanceTests.Check(c, fonts) is { } failure)
                {
                    failures.Add($"{c.Id}: {failure}");
                }
            }
        });

        Assert.Empty(failures);
    }

    [Fact]
    public void Threads_breaking_one_block_get_the_lines_of_one_thread()
    {
        ShapingFont font = LineFonts.Create(
            [(0x20, 0x20, 250), (0x61, 0x7A, 500), (0x5D0, 0x5EA, 600)],
            null,
            ("kern", LineFonts.Kern((27, 1, -100), (2, 27, -50)))
        );
        string text = string.Concat(Enumerable.Repeat("abc \u05D0\u05D1 zz a b ", 40));
        TextBlock block = TextBlock.Create(
            text,
            [new TextStyleRun(0, text.Length, new FontFallback([font]), 10, [], null)],
            BidiDirection.LeftToRight,
            TestContext.Current.CancellationToken
        );
        float[] widths = [0, 12, 45, 100, 1_000];
        string[] expected = [.. widths.Select(width => Describe(block.BreakLines(width)))];
        var actual = new string[Threads][];

        Run(thread => actual[thread] = [.. widths.Select(width => Describe(block.BreakLines(width)))]);

        Assert.All(actual, lines => Assert.Equal(expected, lines));
    }

    private static string Describe(IReadOnlyList<TextLine> lines) =>
        string.Join(
            ";",
            lines.Select(line =>
                $"{line.Start}+{line.Length}:{line.Width}:"
                + string.Join(",", line.Runs.SelectMany(run => run.Run.Glyphs.ToArray().Select(g => $"{g.GlyphId}/{g.XAdvance}")))
            )
        );

    private static void Run(Action<int> work)
    {
        using var start = new Barrier(Threads);
        var errors = new ConcurrentBag<Exception>();
        Thread[] threads =
        [
            .. Enumerable
                .Range(0, Threads)
                .Select(i => new Thread(() =>
                {
                    start.SignalAndWait();
                    try
                    {
                        work(i);
                    }
                    catch (Exception error)
                    {
                        errors.Add(error);
                    }
                })),
        ];
        foreach (Thread thread in threads)
        {
            thread.Start();
        }

        foreach (Thread thread in threads)
        {
            thread.Join();
        }

        Assert.Empty(errors);
    }
}
