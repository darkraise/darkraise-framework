using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// Painted headlessly through RecordingDrawingContext; avatars get a real retained bitmap from a standalone offscreen
// target, as AvatarTests do. No window is created.
[Collection("ThemeManager")]
public sealed class CommitGraphDecorationsTests
{
    // 800 px wide with the default columns and no scrollbar: the subject column ends at
    // 800 - 10 - 120 - 74 - 130 - 10 = 456, and the author column starts at 466.
    private const float SubjectRight = 456f;
    private const float AuthorX = 466f;
    private static readonly Color Green = new(46, 160, 67);

    public CommitGraphDecorationsTests() => ThemeManager.Initialize();

    private static CommitGraphRow Row(int index) =>
        new(
            $"{index:x40}",
            $"{index:x8}",
            $"plain subject {index}",
            "Ada Lovelace",
            new DateTimeOffset(2026, 10, 4, 20, 53, 0, TimeSpan.FromHours(7)),
            new GraphRow(0, 0, [], 1),
            [],
            IsHead: false
        );

    private static CommitGraph Arranged(int count = 3)
    {
        var graph = new CommitGraph { Rows = Enumerable.Range(0, count).Select(Row).ToArray() };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        return graph;
    }

    private static float BadgeWidth(string text) => 12f + text.Length * ThemeManager.Current.FontSizeSmall * 0.6f;

    private static byte[] SolidPng(int width, int height)
    {
        var rgb = new byte[width * height * 3];
        Array.Fill(rgb, (byte)128);
        return PngEncoder.EncodeRgb(rgb, width, height);
    }

    [Fact]
    public void A_trailing_badge_ends_the_subject_column_and_the_subject_stops_before_it()
    {
        var graph = Arranged();
        graph.Badge = row => row.Sha == Row(0).Sha ? new CommitGraphBadge("Verified", Green, "Good signature") : null;
        var ctx = new RecordingDrawingContext();

        graph.PaintForTest(ctx);

        var badge = Assert.Single(ctx.Rects, rect => rect.Op == "FillRoundedRectWithBorder" && rect.BorderColor == Green);
        var width = BadgeWidth("Verified");
        Assert.Equal(SubjectRight - width, badge.X, 0.01);
        Assert.Equal(width, badge.W, 0.01);
        Assert.Equal(3f, badge.Y, 0.01);
        Assert.Equal(16f, badge.H, 0.01);
        Assert.Contains(ctx.Texts, text => text.Text == "Verified");
        var subject = Assert.Single(ctx.Texts, text => text.Text == "plain subject 0");
        Assert.True(subject.X + subject.W <= badge.X - 4f + 0.01f, $"subject ends at {subject.X + subject.W}");
    }

    [Fact]
    public void A_badge_that_does_not_fit_the_subject_column_is_not_painted()
    {
        var graph = Arranged();
        graph.AuthorColumnWidth = 500f;
        graph.Badge = _ => new CommitGraphBadge("Good signature from Ada", Green, null);
        var ctx = new RecordingDrawingContext();

        graph.PaintForTest(ctx);

        Assert.DoesNotContain(ctx.Rects, rect => rect.BorderColor == Green);
        Assert.DoesNotContain(ctx.Texts, text => text.Text == "Good signature from Ada");
        Assert.Contains(ctx.Texts, text => text.Text == "plain subject 0");
    }

    [Fact]
    public void Without_an_avatar_the_authors_initial_is_painted()
    {
        var graph = Arranged();
        graph.AvatarSource = _ => null;
        var ctx = new RecordingDrawingContext();

        graph.PaintForTest(ctx);

        Assert.Equal(3, ctx.Texts.Count(text => text.Text == "A"));
        Assert.Empty(ctx.Images);
    }

    [Fact]
    public void An_avatar_replaces_the_initial_cover_fit_and_clipped_to_the_square()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(16);
        var ctx = new RecordingDrawingContext
        {
            RetainedBitmapFactory = (w, h) => manager.CreateRetainedBitmap(scope.RenderTarget, w, h),
        };
        using var avatar = ImageSource.FromBytes(SolidPng(16, 8))!;
        var graph = Arranged();
        graph.AvatarSource = row => row.Sha == Row(0).Sha ? avatar : null;

        graph.PaintForTest(ctx);

        var image = Assert.Single(ctx.Images);
        Assert.Equal(AuthorX, image.DestX, 0.01);
        Assert.Equal(4f, image.DestY, 0.01);
        Assert.Equal(14f, image.DestW, 0.01);
        Assert.Equal(14f, image.DestH, 0.01);
        Assert.Equal(4f, image.SrcX, 0.01);
        Assert.Equal(8f, image.SrcW, 0.01);
        var clip = Assert.Single(ctx.RoundedClips);
        Assert.Equal(AuthorX, clip.X, 0.01);
        Assert.Equal(14f, clip.W, 0.01);
        Assert.Equal(2f, clip.Radius, 0.01);
        Assert.Equal(2, ctx.Texts.Count(text => text.Text == "A"));
        Assert.Equal(0, ctx.ClipDepth);
    }

    [Fact]
    public void An_avatar_that_cannot_be_drawn_falls_back_to_the_initial_with_the_clip_released()
    {
        using var avatar = ImageSource.FromBytes(SolidPng(16, 16))!;
        var graph = Arranged();
        graph.AvatarSource = _ => avatar;
        var ctx = new RecordingDrawingContext();

        graph.PaintForTest(ctx);

        Assert.Empty(ctx.Images);
        Assert.Equal(3, ctx.Texts.Count(text => text.Text == "A"));
        Assert.Equal(3, ctx.RoundedClips.Count);
        Assert.Equal(0, ctx.ClipDepth);
    }

    [Fact]
    public void The_hooks_are_asked_again_on_the_paint_after_InvalidateDecorations()
    {
        var graph = Arranged();
        var text = "Unsigned";
        var asked = 0;
        graph.Badge = _ =>
        {
            asked++;
            return new CommitGraphBadge(text, Green, null);
        };
        graph.PaintForTest(new RecordingDrawingContext());

        text = "Verified";
        graph.InvalidateDecorations();
        var ctx = new RecordingDrawingContext();
        graph.PaintForTest(ctx);

        Assert.Equal(6, asked);
        Assert.Equal(3, ctx.Texts.Count(recorded => recorded.Text == "Verified"));
        Assert.DoesNotContain(ctx.Texts, recorded => recorded.Text == "Unsigned");
    }

    [Fact]
    public void Hovering_a_badge_opens_its_tool_tip_and_leaving_the_badge_closes_it()
    {
        var graph = Arranged();
        graph.HwndFreeTooltipForTest = true;
        graph.Badge = row => row.Sha == Row(1).Sha ? new CommitGraphBadge("Verified", Green, "Good signature") : null;
        graph.PaintForTest(new RecordingDrawingContext());
        var width = BadgeWidth("Verified");
        var overBadge = (int)(SubjectRight - width / 2f);

        graph.MouseMoveForTest(overBadge, 33);

        var tip = graph.BadgeTooltipForTest;
        Assert.NotNull(tip);
        Assert.True(tip.IsOpen);
        Assert.Equal("Good signature", tip.Text);
        Assert.Same(graph, tip.Target);
        Assert.Equal(new Rectangle((int)(SubjectRight - width), 25, (int)MathF.Ceiling(width), 16), tip.AnchorRect);

        graph.MouseMoveForTest(100, 33);

        Assert.False(tip.IsOpen);
        Assert.Null(tip.Target);
    }

    [Fact]
    public void Leaving_the_graph_or_replacing_its_rows_closes_an_open_tool_tip()
    {
        var graph = Arranged();
        graph.HwndFreeTooltipForTest = true;
        graph.Badge = _ => new CommitGraphBadge("Verified", Green, "Good signature");
        graph.PaintForTest(new RecordingDrawingContext());
        var overBadge = (int)(SubjectRight - BadgeWidth("Verified") / 2f);

        graph.MouseMoveForTest(overBadge, 11);
        var tip = graph.BadgeTooltipForTest!;
        Assert.True(tip.IsOpen);
        graph.MouseLeaveForTest();
        Assert.False(tip.IsOpen);

        graph.MouseMoveForTest(overBadge, 11);
        Assert.True(tip.IsOpen);
        graph.Rows = [Row(5)];
        Assert.False(tip.IsOpen);
    }

    [Fact]
    public void Replaced_rows_hit_no_badge_from_the_old_rows_before_the_next_paint()
    {
        var graph = Arranged();
        graph.HwndFreeTooltipForTest = true;
        graph.Badge = _ => new CommitGraphBadge("Verified", Green, "Good signature");
        graph.PaintForTest(new RecordingDrawingContext());

        graph.Rows = [Row(5)];
        graph.MouseMoveForTest((int)(SubjectRight - BadgeWidth("Verified") / 2f), 11);

        Assert.Null(graph.BadgeTooltipForTest);
    }

    [Fact]
    public void Hooks_that_throw_paint_the_initial_and_no_badge()
    {
        var graph = Arranged();
        graph.AvatarSource = _ => throw new InvalidOperationException("avatar cache failed");
        graph.Badge = _ => throw new InvalidOperationException("signature lookup failed");
        var ctx = new RecordingDrawingContext();

        graph.PaintForTest(ctx);

        Assert.Equal(3, ctx.Texts.Count(text => text.Text == "A"));
        Assert.Empty(ctx.Images);
        Assert.DoesNotContain(ctx.Rects, rect => rect.Op == "FillRoundedRectWithBorder");
        Assert.Contains(ctx.Texts, text => text.Text == "plain subject 0");
    }

    [Fact]
    public void Scrolling_closes_an_open_tool_tip()
    {
        var graph = Arranged(50);
        graph.HwndFreeTooltipForTest = true;
        graph.Badge = _ => new CommitGraphBadge("Verified", Green, "Good signature");
        graph.PaintForTest(new RecordingDrawingContext());
        // 50 rows overflow, so a scrollbar takes its strip and the subject column ends that much further left.
        var overBadge = (int)(SubjectRight - ScrollbarPainter.StripWidth - BadgeWidth("Verified") / 2f);
        graph.MouseMoveForTest(overBadge, 11);
        var tip = graph.BadgeTooltipForTest!;
        Assert.True(tip.IsOpen);

        Assert.True(graph.MouseWheelForTest(-120));

        Assert.False(tip.IsOpen);
    }

    [Fact]
    public void A_badge_without_a_tool_tip_opens_nothing()
    {
        var graph = Arranged();
        graph.HwndFreeTooltipForTest = true;
        graph.Badge = _ => new CommitGraphBadge("Verified", Green, null);
        graph.PaintForTest(new RecordingDrawingContext());

        graph.MouseMoveForTest((int)(SubjectRight - BadgeWidth("Verified") / 2f), 11);

        Assert.Null(graph.BadgeTooltipForTest);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_repaint_that_removes_the_hovered_badge_or_its_tool_tip_text_closes_the_tool_tip(bool keepBadge)
    {
        var graph = Arranged();
        graph.HwndFreeTooltipForTest = true;
        var badged = true;
        graph.Badge = _ =>
            badged ? new CommitGraphBadge("Verified", Green, "Good signature")
            : keepBadge ? new CommitGraphBadge("Verified", Green, null)
            : null;
        graph.PaintForTest(new RecordingDrawingContext());
        graph.MouseMoveForTest((int)(SubjectRight - BadgeWidth("Verified") / 2f), 11);
        var tip = graph.BadgeTooltipForTest!;
        var openBefore = tip.IsOpen;

        badged = false;
        graph.InvalidateDecorations();
        graph.PaintForTest(new RecordingDrawingContext());

        Assert.True(openBefore);
        Assert.False(tip.IsOpen);
    }

    [Fact]
    public void Padding_moves_the_trailing_badge_hit_test_with_the_painted_badge()
    {
        var graph = new CommitGraph { Rows = Enumerable.Range(0, 3).Select(Row).ToArray(), Padding = new Padding(10) };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        graph.Badge = _ => new CommitGraphBadge("Verified", Green, "Good signature");
        var ctx = new RecordingDrawingContext();
        graph.PaintForTest(ctx);
        var badge = ctx.Rects.Where(rect => rect.Op == "FillRoundedRectWithBorder").OrderBy(rect => rect.Y).First();
        var (x, y) = (badge.X + badge.W / 2f, badge.Y + badge.H / 2f);

        Assert.Equal(0, graph.TrailingBadgeRowAt(0, x, y));
        Assert.Equal(-1, graph.TrailingBadgeRowAt(0, x, y - 10f));
    }

    [Fact]
    public void Rows_badges_and_avatars_scale_with_ListRowHeight()
    {
        ThemeManager.Initialize(preset: ThemePreset.Flat, density: Density.Compact);
        try
        {
            var rows = Enumerable.Range(0, 3).Select(Row).ToArray();
            rows[1] = rows[1] with { Refs = [new RefBadge("main", RefBadgeKind.LocalBranch, 0)] };
            var graph = new CommitGraph { Rows = rows, SelectedIndex = 1 };
            graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
            var ctx = new RecordingDrawingContext();

            graph.PaintForTest(ctx);

            var t = ThemeManager.Current;
            Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Y == 25f && r.H == 25f && r.Color == t.SelectionFill);
            var badge = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Y >= 25f && r.Y < 50f);
            Assert.Equal(19f, badge.H, 0.01);
            Assert.Equal(28f, badge.Y, 0.01);
            var avatar = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Y >= 25f && r.Y < 50f);
            Assert.Equal(17f, avatar.W, 0.01);
            Assert.Equal(17f, avatar.H, 0.01);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void MeasureColumns_widens_the_columns_to_their_text()
    {
        ThemeManager.Initialize(preset: ThemePreset.Flat, density: Density.Compact);
        try
        {
            // RecordingDrawingContext measures 0.6 em per character; the columns paint at FontSizeSmall (13 px).
            var em = ThemeManager.Current.FontSizeSmall * 0.6f;
            float author = MathF.Max(130f, 17f + 6f + "Margaret Hamilton".Length * em + 10f);
            float sha = MathF.Max(74f, 8 * em);
            float date = MathF.Max(120f, "28 Dec 2026 23:58".Length * em);

            Assert.Equal(800f - 10f - date - sha - author - 10f, SubjectEnd(measure: true), 0.5);
            Assert.Equal(800f - 10f - 120f - 74f - 130f - 10f, SubjectEnd(measure: false), 0.5);
        }
        finally
        {
            ThemeManager.Initialize();
        }

        static float SubjectEnd(bool measure)
        {
            var graph = new CommitGraph { Rows = [Row(0)], MeasureColumns = measure };
            graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
            var ctx = new RecordingDrawingContext();
            graph.PaintForTest(ctx);
            var subject = Assert.Single(ctx.Texts, text => text.Text == "plain subject 0");
            return subject.X + subject.W;
        }
    }

    [Fact]
    public void MeasureColumns_paints_an_author_as_long_as_the_sample_untrimmed()
    {
        ThemeManager.Initialize(preset: ThemePreset.Flat, density: Density.Compact);
        try
        {
            var graph = new CommitGraph { Rows = [Row(0) with { Author = "Margaret Hamilton" }], MeasureColumns = true };
            graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
            var ctx = new RecordingDrawingContext();

            graph.PaintForTest(ctx);

            var name = Assert.Single(ctx.Texts, text => text.Text == "Margaret Hamilton");
            Assert.True(name.W >= name.Text.Length * name.FontSize * 0.6f, $"{name.W} px for the name");
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void Solid_chips_blend_their_lane_colour_and_keep_their_text_readable(AppTheme theme)
    {
        ThemeManager.Initialize(theme);
        var t = ThemeManager.Current;
        (RefBadgeKind Kind, float Ratio)[] kinds =
        [
            (RefBadgeKind.CurrentBranch, 0.55f),
            (RefBadgeKind.Head, 0.55f),
            (RefBadgeKind.LocalBranch, 0.35f),
            (RefBadgeKind.Worktree, 0.35f),
            (RefBadgeKind.RemoteBranch, 0.22f),
            (RefBadgeKind.Tag, 0.22f),
            (RefBadgeKind.Stash, 0.22f),
        ];
        Assert.Equal(ChipFill.Tinted, new CommitGraph().ChipFill);

        for (var lane = 0; lane < t.ChartColors.Length; lane++)
            foreach (var (kind, ratio) in kinds)
            {
                var graph = new CommitGraph
                {
                    Rows = [Row(0) with { Refs = [new RefBadge("ref", kind, lane)] }],
                    ChipFill = ChipFill.Solid,
                };
                graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
                var ctx = new RecordingDrawingContext();

                graph.PaintForTest(ctx);

                var fill = Color.Lerp(t.SurfaceBase, t.ChartColors[lane], ratio);
                var chip = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == fill);
                Assert.Equal(255, chip.Color.A);
                var text = Assert.Single(ctx.Texts, x => x.Text == "ref");
                Assert.Equal(CommitGraph.SolidChipColors(t.ChartColors[lane], kind, t), (fill, text.Color));
                var contrast = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(text.Color), ColorHelper.GetLuminance(fill));
                Assert.True(contrast >= 4.5, $"{kind} on lane {lane}: {contrast:F2}");
            }
    }

    public static TheoryData<bool, string, bool> HasBodyCases =>
        new()
        {
            { true, "short subject", true },
            { false, "short subject", false },
            { true, new string('x', 200), false },
        };

    [Theory]
    [MemberData(nameof(HasBodyCases))]
    public void The_has_body_icon_follows_a_whole_subject(bool hasBody, string subject, bool shown)
    {
        var graph = new CommitGraph { Rows = [Row(0) with { Subject = subject, HasBody = hasBody }] };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        var ctx = new RecordingDrawingContext();

        graph.PaintForTest(ctx);

        var muted = ThemeManager.Current.ForegroundMuted;
        Assert.Equal(shown ? 1 : 0, ctx.Rects.Count(r => r.Op == "StrokePath" && r.Color == muted));
    }

    // 300 px hold the SHA and the date but not the author, 200 px the date alone.
    [Theory]
    [InlineData(300, 3)]
    [InlineData(200, 2)]
    public void The_subject_takes_the_room_of_the_columns_a_narrow_list_drops(int width, int texts)
    {
        var graph = new CommitGraph { Rows = [Row(0) with { Refs = [] }] };
        graph.ArrangeOverride(new Rectangle(0, 0, width, 220));
        var ctx = new RecordingDrawingContext();

        graph.PaintForTest(ctx);

        var subject = Assert.Single(ctx.Texts, x => x.Text == "plain subject 0");
        Assert.Equal(texts, ctx.Texts.Count);
        Assert.True(subject.W >= 30f, $"the subject has {subject.W} px");
        Assert.All(
            ctx.Texts.Where(x => x != subject),
            x => Assert.True(subject.X + subject.W <= x.X, $"the subject runs into {x.Text}")
        );
    }

    [Fact]
    public void An_icon_badge_paints_its_icon_without_text_or_frame()
    {
        var graph = Arranged();
        graph.Badge = row =>
            row.Sha == Row(0).Sha ? new CommitGraphBadge("Verified", Green, "Good signature", IconKind.ShieldCheck) : null;
        var ctx = new RecordingDrawingContext();

        graph.PaintForTest(ctx);

        Assert.DoesNotContain(ctx.Texts, x => x.Text == "Verified");
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.BorderColor == Green);
        Assert.Single(ctx.Rects, r => r.Op == "StrokePath" && r.Color == Green);
        var subject = Assert.Single(ctx.Texts, x => x.Text == "plain subject 0");
        Assert.True(subject.X + subject.W <= SubjectRight - 14f, "the subject stops before the icon");
    }

    [Fact]
    public void An_icon_badge_answers_the_pointer_over_its_icon_only()
    {
        var graph = Arranged();
        graph.Badge = row =>
            row.Sha == Row(0).Sha ? new CommitGraphBadge("Verified", Green, "Good signature", IconKind.ShieldCheck) : null;
        graph.PaintForTest(new RecordingDrawingContext());
        var size = CommitGraphGeometry.TrailingIconSizeFor(graph.RowHeight);
        var middle = graph.RowHeight / 2f;

        Assert.Equal(0, graph.TrailingBadgeRowAt(0, SubjectRight - size / 2f, middle));
        Assert.Equal(-1, graph.TrailingBadgeRowAt(0, SubjectRight - size - 2f, middle));
    }

    [Fact]
    public void MinSubjectEms_keeps_that_much_subject_beside_a_row_full_of_refs()
    {
        // Short chips pack the column tightly, so without the reserve less than one chip of room is left.
        var refs = Enumerable.Range(0, 30).Select(i => new RefBadge($"r{i:00}", RefBadgeKind.LocalBranch, 0)).ToArray();
        var graph = new CommitGraph { Rows = [Row(0) with { Refs = refs }], MinSubjectEms = 6 };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        var ctx = new RecordingDrawingContext();

        graph.PaintForTest(ctx);

        var subject = Assert.Single(ctx.Texts, x => x.Text == "plain subject 0");
        Assert.True(subject.W >= 6 * subject.FontSize, $"{subject.W} px of subject");
    }
}
