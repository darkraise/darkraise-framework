namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class PartialPaintTests
{
    public PartialPaintTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    [Theory]
    [InlineData(false, true, 0, 0, 0, 0, PaintKind.None)]
    [InlineData(true, true, 0, 0, 0, 0, PaintKind.Whole)]
    [InlineData(true, true, 10, 10, 50, 50, PaintKind.Whole)]
    [InlineData(false, false, 10, 10, 50, 50, PaintKind.Whole)]
    [InlineData(false, true, 0, 0, 800, 600, PaintKind.Whole)]
    [InlineData(false, true, 10, 10, 50, 50, PaintKind.Partial)]
    internal void DecidePaint_picks_none_whole_or_partial(
        bool pendingWhole,
        bool contentValid,
        int left,
        int top,
        int right,
        int bottom,
        PaintKind expected
    )
    {
        Assert.Equal(expected, Window.DecidePaint(pendingWhole, contentValid, new RECT(left, top, right, bottom), 800, 600));
    }

    [Theory]
    [InlineData(true, false, false, true, true, true)]
    [InlineData(false, false, false, true, true, false)]
    [InlineData(true, true, false, true, true, false)]
    [InlineData(true, false, true, true, true, false)]
    [InlineData(true, false, false, false, true, false)]
    [InlineData(true, false, false, true, false, false)]
    public void the_update_region_is_read_only_when_two_rectangles_can_stand_for_it(
        bool separated,
        bool pendingWhole,
        bool drewBlur,
        bool contentValid,
        bool partialRepaint,
        bool expected
    ) => Assert.Equal(expected, Window.MaySplitPaint(separated, pendingWhole, drewBlur, contentValid, partialRepaint));

    [Theory]
    [InlineData(false, true, 2u, true)]
    [InlineData(true, true, 2u, false)]
    [InlineData(false, false, 2u, false)]
    [InlineData(false, true, 3u, false)]
    [InlineData(false, true, 0u, false)]
    public void a_paint_splits_only_a_valid_target_with_no_whole_request_and_two_read_rectangles(
        bool pendingWhole,
        bool contentValid,
        uint rectangles,
        bool expected
    )
    {
        var paint = new RECT(0, 0, 800, 600);
        var region =
            rectangles == 0
                ? default
                : new UpdateRegion
                {
                    HeaderSize = 32,
                    Type = 1,
                    Count = rectangles,
                    Bounds = paint,
                    First = new RECT(0, 0, 100, 100),
                    Second = new RECT(700, 500, 800, 600),
                };
        Assert.Equal(expected, Window.SplitsPaint(pendingWhole, contentValid, region, paint));
    }

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, false)]
    public void a_partial_paint_never_makes_stale_content_valid(bool before, bool renderFailed, bool partial, bool expected) =>
        Assert.Equal(expected, Window.ContentValidAfter(before, renderFailed, partial));

    [Fact]
    public void only_invalidations_apart_from_the_pending_rectangle_ask_for_the_update_region()
    {
        using var window = new Window();
        window.SetLayoutClientSizeForTest(800, 600);
        window.InvalidateRegion(new Rectangle(10, 10, 40, 40));
        Assert.False(window.SeparatedInvalidationsForTest);
        window.InvalidateRegion(new Rectangle(30, 30, 40, 40));
        Assert.False(window.SeparatedInvalidationsForTest);

        window.InvalidateRegion(new Rectangle(700, 500, 40, 40));
        Assert.True(window.SeparatedInvalidationsForTest);
        // The pending rectangle now spans both, yet the hint stays until the paint takes it.
        window.InvalidateRegion(new Rectangle(300, 300, 40, 40));
        Assert.True(window.SeparatedInvalidationsForTest);
        Assert.Equal(new Rectangle(10, 10, 730, 530), window.PendingDirtyForTest);

        window.TakePendingInvalidation();
        Assert.False(window.SeparatedInvalidationsForTest);
        window.InvalidateRegion(new Rectangle(700, 500, 40, 40));
        Assert.False(window.SeparatedInvalidationsForTest);
    }

    [Theory]
    [InlineData(1.5f, 2f, 2f, 4.6667f, 4.6667f, 2, 2, 5, 5)]
    [InlineData(1.0f, 3f, 3f, 7f, 7f, 3, 3, 7, 7)]
    public void the_clip_is_unrounded_and_the_cull_seed_rounds_outwards(
        float scale,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        int seedX,
        int seedY,
        int seedW,
        int seedH
    )
    {
        var rcPaint = new RECT(3, 3, 10, 10);

        var clip = Window.PaintClipDip(rcPaint, scale);

        Assert.Equal(clipX, clip.X, 0.001f);
        Assert.Equal(clipY, clip.Y, 0.001f);
        Assert.Equal(clipW, clip.Width, 0.001f);
        Assert.Equal(clipH, clip.Height, 0.001f);
        Assert.Equal(new Rectangle(seedX, seedY, seedW, seedH), Window.CullSeedOf(rcPaint, scale));
    }

    private static Window TwoLabels()
    {
        var window = WindowTreeFixture.Create();
        var near = new Label { Text = "near" };
        var far = new Label { Text = "far" };
        window.Add(near);
        window.Add(far);
        (near.X, near.Y, near.Width, near.Height) = (20, 20, 80, 20);
        (far.X, far.Y, far.Width, far.Height) = (400, 20, 80, 20);
        window.TakePendingInvalidation();
        return window;
    }

    [Fact]
    public void A3_a_partial_paint_clips_aliased_and_skips_siblings_outside()
    {
        var window = TwoLabels();
        var ctx = new RecordingDrawingContext();

        window.RenderRegionForTest(ctx, 800, 600, new Rectangle(0, 0, 150, 80));

        var clip = Assert.Single(ctx.ClipsF);
        Assert.Equal((0f, 0f, 150f, 80f, true), (clip.X, clip.Y, clip.W, clip.H, clip.Aliased));
        Assert.Contains(ctx.Clears, c => c.Sequence > clip.Sequence);
        Assert.Contains(ctx.Texts, t => t.Text == "near");
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "far");
    }

    [Fact]
    public void A3_a_whole_paint_sets_no_aliased_clip_and_draws_every_sibling()
    {
        var window = TwoLabels();
        var ctx = new RecordingDrawingContext();

        window.RenderRegionForTest(ctx, 800, 600, null);

        Assert.DoesNotContain(ctx.ClipsF, c => c.Aliased);
        Assert.Contains(ctx.Texts, t => t.Text == "near");
        Assert.Contains(ctx.Texts, t => t.Text == "far");
    }

    private static readonly Color Grey = new(128, 128, 128);
    private static readonly Color Red = new(255, 0, 0);

    private static (Window Window, StyleProbe Probe) Gallery(int logicalSize)
    {
        var window = WindowTreeFixture.Create(logicalSize, logicalSize);
        var label = new Label { Text = "Gallery" };
        var button = new Button { Text = "Press" };
        var textBox = new TextBox { Text = "typed" };
        var listBox = new ListBox();
        listBox.Items.Add("one");
        listBox.Items.Add("two");
        listBox.Items.Add("three");
        listBox.RefreshItems();
        var badge = new Badge { Text = "3" };
        var panel = new Panel { BackgroundColor = new Color(40, 90, 160) };
        var shadowed = new StyleProbe(BoxShadow.Md);
        var probe = new StyleProbe { Fill = Grey };
        foreach (var child in new Control[] { label, button, textBox, listBox, badge, panel, shadowed, probe })
            window.Add(child);
        (label.X, label.Y, label.Width, label.Height) = (10, 10, 100, 20);
        (button.X, button.Y, button.Width, button.Height) = (10, 40, 100, 30);
        (textBox.X, textBox.Y, textBox.Width, textBox.Height) = (10, 80, 120, 28);
        (listBox.X, listBox.Y, listBox.Width, listBox.Height) = (140, 10, 110, 90);
        (badge.X, badge.Y, badge.Width, badge.Height) = (10, 120, 30, 20);
        (panel.X, panel.Y, panel.Width, panel.Height) = (60, 120, 100, 60);
        (shadowed.X, shadowed.Y, shadowed.Width, shadowed.Height) = (60, 200, 100, 40);
        (probe.X, probe.Y, probe.Width, probe.Height) = (200, 200, 60, 30);
        _ = probe.CurrentBoxStyle;
        window.TakePendingInvalidation();
        return (window, probe);
    }

    private static D2DOffscreenHarness.Surface WholeRender(float dpi, int logicalSize, Color probeFill) =>
        D2DOffscreenHarness.Render(
            400,
            ctx =>
            {
                var (window, probe) = Gallery(logicalSize);
                probe.Fill = probeFill;
                window.RenderRegionForTest(ctx, logicalSize, logicalSize, null);
            },
            dpi: dpi
        );

    [Theory]
    [InlineData(96f, 400)]
    [InlineData(144f, 266)]
    public void A13_a_partial_paint_matches_a_whole_render(float dpi, int logicalSize)
    {
        Rectangle? dirty = null;
        bool wholePending = true;
        var partial = D2DOffscreenHarness.Render(
            400,
            ctx =>
            {
                var (window, probe) = Gallery(logicalSize);
                window.RenderRegionForTest(ctx, logicalSize, logicalSize, null);
                window.TakePendingInvalidation();

                probe.Fill = Red;

                wholePending = window.PendingWholeWindowForTest;
                var invalidation = probe.LastInvalidationForHostTest;
                Assert.NotNull(invalidation);
                Assert.False(invalidation.Value.WholeWindow);
                dirty = new Rectangle(
                    invalidation.Value.X,
                    invalidation.Value.Y,
                    invalidation.Value.Width,
                    invalidation.Value.Height
                );
                window.RenderRegionForTest(ctx, logicalSize, logicalSize, dirty);
            },
            dpi: dpi
        );

        Assert.False(wholePending);
        Assert.NotNull(dirty);
        var changed = WholeRender(dpi, logicalSize, Red);
        var unchanged = WholeRender(dpi, logicalSize, Grey);
        Assert.Equal(changed.Bgra, partial.Bgra);
        int centre = (int)((200 + 30) * dpi / 96f);
        int middle = (int)((200 + 15) * dpi / 96f);
        Assert.NotEqual(unchanged.At(centre, middle), partial.At(centre, middle));
    }
}
