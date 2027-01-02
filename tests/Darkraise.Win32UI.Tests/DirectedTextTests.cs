using Darkraise.Layout.Text;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Tests;

// What DirectWrite is given for a run in its context, and what is kept of its answer. Nothing here calls DirectWrite.
public sealed class DirectedTextTests
{
    [Theory]
    [InlineData(true, "", "", "\u202Eab", 1)]
    [InlineData(false, "", "", "\u202Dab", 1)]
    [InlineData(true, "\u0628", "\u062A\u062B", "\u202E\u0628ab\u062A\u062B", 2)]
    public void A_run_stands_behind_an_override_between_what_is_beside_it(
        bool isRightToLeft,
        string before,
        string after,
        string expected,
        int start
    )
    {
        var run = DirectedText.Of(
            "ab",
            new TextRunContext
            {
                IsRightToLeft = isRightToLeft,
                Before = before,
                After = after,
            }
        );

        Assert.Equal((expected, start, 2), (run.Text, run.Start, run.Length));
    }

    [Fact]
    public void A_character_that_would_end_the_line_or_the_override_is_one_without_width() =>
        Assert.Equal(
            "a\u200B\u200B\u200B\u200B\u200B\u200Bb\uFFFD\U0001F600",
            DirectedText.Plain("a\n\u2028\u2029\u0085\u202C\u2069b\uD83D\U0001F600")
        );

    // One glyph for a letter and the one beside it would be drawn and counted by both runs.
    [Fact]
    public void A_glyph_shared_with_what_is_beside_the_run_is_asked_for_once_more_with_a_joiner()
    {
        var run = DirectedText.Of(
            "\u0644",
            new TextRunContext
            {
                IsRightToLeft = true,
                Before = "\u0644",
                After = "\u0627",
            }
        );

        Assert.Null(run.Separated([true, true, true, true]));
        Assert.Equal("\u202E\u0644\u0644\u200D", run.Separated([true, true, true, false])!.Value.Text);
        Assert.Equal("\u202E\u200D\u0644\u0627", run.Separated([true, true, false, true])!.Value.Text);
        DirectedText both = run.Separated([true, true, false, false])!.Value;
        Assert.Equal("\u202E\u200D\u0644\u200D", both.Text);
        Assert.Null(both.Separated([true, false, false, false]));
    }

    [Fact]
    public void The_override_may_share_a_cluster_with_the_first_letter() =>
        Assert.Null(DirectedText.Of("ab", new TextRunContext { IsRightToLeft = true }).Separated([true, false, true]));

    [Fact]
    public void Carets_grow_from_the_beginning_of_the_run_and_leave_out_what_is_around_it()
    {
        var run = DirectedText.Of(
            "abcd",
            new TextRunContext
            {
                IsRightToLeft = true,
                Before = "x",
                After = "yz",
            }
        );
        float[] carets = new float[5];

        run.WriteCarets([Cluster(0, 1), Cluster(7, 1), Cluster(10, 1), Cluster(20, 2), Cluster(5, 1), Cluster(9, 2)], carets);
        Assert.Equal([0, 10, 10, 30, 35], carets);

        // A cluster that reaches over the run's ends counts whole.
        run.WriteCarets([Cluster(0, 1), Cluster(7, 2), Cluster(10, 2), Cluster(4, 3)], carets);
        Assert.Equal([0, 7, 7, 17, 21], carets);

        run.WriteCarets([Cluster(0, 1), Cluster(7, 1), Cluster(10, 1)], carets);
        Assert.Equal([0, 10, 10, 10, 10], carets);
    }

    private static DWRITE_CLUSTER_METRICS Cluster(float width, ushort length) => new() { Width = width, Length = length };

    // Glyphs 0 to 5 for the units 0 to 5: unit 2 has two glyphs, units 3 and 4 share one.
    private static GlyphRunData Run(uint level) =>
        new()
        {
            EmSize = 10,
            X = 100,
            Y = 12,
            BidiLevel = level,
            TextStart = 1,
            Indices = [10, 11, 12, 13, 14, 15],
            ClusterMap = [0, 1, 2, 4, 4, 5],
            Advances = [1, 2, 4, 0, 8, 16],
            Offsets = [default, default, default, new() { AdvanceOffset = 3, AscenderOffset = 5 }, default, default],
        };

    [Fact]
    public void A_part_of_a_run_from_right_to_left_has_its_glyphs_in_the_order_they_are_seen()
    {
        GlyphRunData part = Run(1).Part(2, 4)!;

        // The units 1 to 4: from the right edge at 100 past the first glyph, then 2, 4, 0 and 8 to the left.
        Assert.Equal((0u, 0, 85f, 12f), (part.BidiLevel, part.TextStart, part.X, part.Y));
        Assert.Equal<ushort>([14, 13, 12, 11], part.Indices);
        Assert.Equal<float>([8, 0, 4, 2], part.Advances);
        Assert.Equal<ushort>([3, 1, 0, 0], part.ClusterMap);
        Assert.Equal((-3f, 5f), (part.Offsets[1].AdvanceOffset, part.Offsets[1].AscenderOffset));
    }

    [Fact]
    public void A_part_of_a_run_from_left_to_right_begins_where_its_first_glyph_does()
    {
        GlyphRunData part = Run(2).Part(2, 3)!;

        Assert.Equal((2u, 0, 101f), (part.BidiLevel, part.TextStart, part.X));
        Assert.Equal<ushort>([11, 12, 13, 14], part.Indices);
        // The units 1 to 3; the last one's glyph stands for the next one too.
        Assert.Equal<ushort>([0, 1, 3], part.ClusterMap);
        Assert.Equal(3, part.Offsets[2].AdvanceOffset);
        Assert.Null(Run(2).Part(7, 3));
        Assert.Null(Run(2).Part(0, 1));
    }

    [Fact]
    public void The_first_cluster_from_right_to_left_lies_at_the_right_and_one_call_draws_them_all()
    {
        GlyphRunData part = Run(1).Part(1, 6)!;
        TextCluster[] clusters =
        [
            .. ((float[])[1, 2, 4, 3, 5, 20]).Select((width, i) => new TextCluster(i, 1, width) { KeepsShape = true }),
        ];

        GlyphPlacement[] placements = GlyphPlacement.Build([part], clusters, 6, isRightToLeft: true);

        // Seen from the left: unit 5, the glyph of 3 and 4, the two glyphs of 2, then 1 and 0.
        Assert.Equal([5, 3, 2, 1, 0], placements.Select(placement => placement.TextStart));
        Assert.Equal([0f, 20, 28, 32, 34], placements.Select(placement => placement.DestinationX));
        Assert.Equal([20f, 8, 4, 2, 1], placements.Select(placement => placement.Advance));
        GlyphDrawBatch batch = Assert.Single(GlyphDrawBatch.Build([part], placements));
        Assert.Equal(6, batch.GlyphCount);
        // The gap of a wide advance is at its glyph's right.
        Assert.Equal<float>([20, 8, 0, 4, 2, 1], batch.Advances!);
    }

    [Fact]
    public void The_clusters_of_a_text_are_read_alike_from_its_measures_and_from_its_glyphs()
    {
        bool[] starts = [false, true, true, true, true, false, true];

        Assert.Equal(starts, DirectedText.ClusterStarts([Run(1)], 7));
        Assert.Equal(
            [true, true, false, true],
            DirectedText.ClusterStarts([Cluster(1, 1), Cluster(1, 2), Cluster(1, 1), Cluster(1, 1)], 4)
        );
    }
}
