namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>A box-model control whose fill and shadow are plain properties, each invalidating its box style.</summary>
internal sealed class StyleProbe : Control
{
    private Color _fill = Color.White;
    private BoxShadow? _shadow;

    public StyleProbe(BoxShadow? shadow = null)
    {
        UsesBoxModel = true;
        _shadow = shadow;
    }

    public Color Fill
    {
        get => _fill;
        set
        {
            _fill = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    public BoxShadow? Shadow
    {
        get => _shadow;
        set
        {
            _shadow = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    public bool FailNextBuild { get; set; }

    protected override BoxStyle ComputeBoxStyle()
    {
        if (FailNextBuild)
        {
            FailNextBuild = false;
            throw new InvalidOperationException("The style build failed for a test.");
        }
        return new() { Background = _fill, Shadows = _shadow is { } shadow ? new[] { shadow } : ReadOnlyMemory<BoxShadow>.Empty };
    }
}

[Collection("ThemeManager")]
public class PartialInvalidationTests
{
    private static readonly BoxShadow DropShadow = new(0, 12, 24, 8, Color.Black);

    public PartialInvalidationTests() => ThemeManager.Initialize();

    internal static (Window Window, StyleProbe Probe) ProbeInPanel(BoxShadow? shadow = null)
    {
        var window = WindowTreeFixture.Create();
        var panel = new Panel();
        window.Add(panel);
        var probe = new StyleProbe(shadow);
        panel.Add(probe);
        (panel.X, panel.Y, panel.Width, panel.Height) = (10, 10, 400, 300);
        (probe.X, probe.Y, probe.Width, probe.Height) = (100, 50, 80, 20);
        window.TakePendingInvalidation();
        return (window, probe);
    }

    [Fact]
    public void A1_invalidate_dirties_the_box_plus_overscan_in_window_coordinates()
    {
        var (window, probe) = ProbeInPanel();

        probe.Invalidate();

        Assert.Equal(new Rectangle(78, 28, 144, 84), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
        Assert.Equal(new Control.InvalidationForHostTest(78, 28, 144, 84, false), probe.LastInvalidationForHostTest);
    }

    [Fact]
    public void A_rectangle_invalidation_dirties_only_that_rectangle_in_window_coordinates()
    {
        var (window, probe) = ProbeInPanel();

        probe.Invalidate(new RectangleF(5, 4, 20, 10));

        Assert.Equal(new Rectangle(115, 64, 20, 10), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void A_rectangle_is_rounded_outward_and_clipped_to_the_control()
    {
        var (window, probe) = ProbeInPanel();

        probe.Invalidate(new RectangleF(70.2f, -5, 30, 12.5f));

        Assert.Equal(new Rectangle(180, 60, 10, 8), window.PendingDirtyForTest);
        window.TakePendingInvalidation();
        probe.Invalidate(RectangleF.Empty);
        probe.Invalidate(new RectangleF(200, 100, 10, 10));
        Assert.Null(window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void An_offscreen_render_of_a_shown_tree_keeps_the_paint_record()
    {
        var (window, probe) = ProbeInPanel();
        window.MarkShownForTest();
        VisualTreeRenderer.Render(window, new RecordingDrawingContext(), 800, 600);
        var box = probe.LastPaintedBox;
        var overscan = probe.LastPaintedOverscan;
        Assert.NotNull(box);
        probe.SetPositionOnly(140, 90);
        probe.Shadow = DropShadow;

        using (var renderer = new OffscreenRenderer(800, 600))
            renderer.Render(window);
        Assert.NotNull(ControlRasterizer.Render(probe.Parent!, 400));

        Assert.Equal(box, probe.LastPaintedBox);
        Assert.Equal(overscan, probe.LastPaintedOverscan);

        var popover = new Popover();
        var content = new Panel();
        var inner = new StyleProbe();
        content.Add(inner);
        popover.Content = content;
        popover.OpenForRenderTest(200, 120);
        popover.MarkShownForTest();
        (inner.X, inner.Y, inner.Width, inner.Height) = (10, 10, 60, 20);
        VisualTreeRenderer.Render(content, new RecordingDrawingContext(), content.Width, content.Height);
        var innerBox = inner.LastPaintedBox;
        var innerOverscan = inner.LastPaintedOverscan;
        Assert.NotNull(innerBox);
        inner.SetPositionOnly(30, 40);
        inner.Shadow = DropShadow;

        Assert.NotNull(popover.RenderToBitmap(out _, out _));

        Assert.Equal(innerBox, inner.LastPaintedBox);
        Assert.Equal(innerOverscan, inner.LastPaintedOverscan);
    }

    [Fact]
    public void A_detached_tree_still_records_through_offscreen_and_host_test_renders()
    {
        var panel = new Panel
        {
            Width = 200,
            Height = 100,
            IsVisualNode = true,
        };
        var probe = new StyleProbe();
        panel.Add(probe);
        (probe.X, probe.Y, probe.Width, probe.Height) = (20, 10, 80, 20);

        using (var renderer = new OffscreenRenderer(200, 100))
            renderer.Render(panel);
        Assert.Equal(new Rectangle(20, 10, 80, 20), probe.LastPaintedBox);

        probe.SetPositionOnly(40, 30);
        panel.RenderForHostTest(new RecordingDrawingContext(), 200, 100);
        Assert.Equal(new Rectangle(40, 30, 80, 20), probe.LastPaintedBox);
    }

    [Fact]
    public void A_parentless_control_attached_to_a_shown_window_is_shown()
    {
        var window = WindowTreeFixture.Create();
        var hosted = new Panel { OwnerWindow = window };

        Assert.False(OffscreenRenderScope.IsShownTree(hosted));
        window.MarkShownForTest();
        Assert.True(OffscreenRenderScope.IsShownTree(hosted));
    }

    [Fact]
    public void A_capture_of_a_detached_tree_inside_a_shown_trees_capture_records()
    {
        var window = WindowTreeFixture.Create();
        window.MarkShownForTest();
        var detached = new Panel
        {
            Width = 200,
            Height = 100,
            IsVisualNode = true,
        };
        var probe = new StyleProbe();
        detached.Add(probe);
        (probe.X, probe.Y, probe.Width, probe.Height) = (20, 10, 80, 20);

        using (OffscreenRenderScope.Open(window))
        {
            using (OffscreenRenderScope.Open(detached))
            {
                Assert.False(OffscreenRenderScope.IsGating);
                detached.RenderForHostTest(new RecordingDrawingContext(), 200, 100);
            }
            Assert.True(OffscreenRenderScope.IsGating);
        }

        Assert.Equal(new Rectangle(20, 10, 80, 20), probe.LastPaintedBox);
    }

    [Fact]
    public void The_shown_predicate()
    {
        var window = WindowTreeFixture.Create();
        var child = new Panel();
        window.Add(child);

        Assert.False(OffscreenRenderScope.IsShownTree(window));
        window.MarkShownForTest();
        Assert.True(OffscreenRenderScope.IsShownTree(window));
        Assert.True(OffscreenRenderScope.IsShownTree(child));
        Assert.False(OffscreenRenderScope.IsShownTree(new Panel()));

        using (OffscreenRenderScope.Open(new Panel()))
            Assert.False(OffscreenRenderScope.IsGating);
        using (OffscreenRenderScope.Open(child))
        {
            Assert.True(OffscreenRenderScope.IsGating);
            using (OffscreenRenderScope.Suspend())
            {
                Assert.False(OffscreenRenderScope.IsGating);
                using (OffscreenRenderScope.Open(window))
                    Assert.True(OffscreenRenderScope.IsGating);
                Assert.False(OffscreenRenderScope.IsGating);
            }
            Assert.True(OffscreenRenderScope.IsGating);
        }
        Assert.False(OffscreenRenderScope.IsGating);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lifting_scope_disposed_out_of_order_gives_back_only_what_it_lifted(bool suspend)
    {
        var window = WindowTreeFixture.Create();
        window.MarkShownForTest();

        var outer = OffscreenRenderScope.Open(window);
        var lift = suspend ? OffscreenRenderScope.Suspend() : OffscreenRenderScope.Open(new Panel());
        var inner = OffscreenRenderScope.Open(window);
        lift.Dispose();
        inner.Dispose();
        Assert.True(OffscreenRenderScope.IsGating);
        outer.Dispose();
        Assert.False(OffscreenRenderScope.IsGating);

        using (OffscreenRenderScope.Open(window))
            Assert.True(OffscreenRenderScope.IsGating);
    }

    [Fact]
    public void The_first_style_change_before_any_build_invalidates_and_applies()
    {
        var (window, probe) = ProbeInPanel();

        probe.Fill = new Color(255, 0, 0);

        Assert.Equal(new Rectangle(78, 28, 144, 84), window.PendingDirtyForTest);
        Assert.Equal(new Color(255, 0, 0), probe.CurrentBoxStyle.Background);
    }

    [Fact]
    public void A_first_style_change_whose_build_throws_builds_again_on_the_next_read()
    {
        var (_, probe) = ProbeInPanel();
        probe.FailNextBuild = true;

        Assert.Throws<InvalidOperationException>(() => probe.Fill = new Color(255, 0, 0));

        Assert.Equal(new Color(255, 0, 0), probe.CurrentBoxStyle.Background);
    }

    [Theory]
    [InlineData("fill")]
    [InlineData("enabled")]
    public void A1_box_style_and_enabled_changes_take_the_partial_path(string change)
    {
        var (window, probe) = ProbeInPanel();

        if (change == "fill")
            probe.Fill = new Color(255, 0, 0);
        else
            probe.Enabled = false;

        Assert.Equal(new Rectangle(78, 28, 144, 84), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void A1_the_dirty_rectangle_keeps_the_last_dirtied_extent()
    {
        var (window, probe) = ProbeInPanel();
        probe.Shadow = DropShadow;
        window.TakePendingInvalidation();

        probe.Shadow = null;

        Assert.Equal(new Rectangle(78, 28, 144, 96), window.PendingDirtyForTest);
        window.TakePendingInvalidation();
        probe.Invalidate();
        Assert.Equal(new Rectangle(78, 28, 144, 84), window.PendingDirtyForTest);
    }

    [Fact]
    public void A1_the_dirty_rectangle_keeps_the_last_painted_extent()
    {
        var (window, probe) = ProbeInPanel(DropShadow);
        VisualTreeRenderer.Render(window, new RecordingDrawingContext(), 800, 600);
        window.TakePendingInvalidation();

        probe.Shadow = null;

        Assert.Equal(new Rectangle(78, 28, 144, 96), window.PendingDirtyForTest);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("B")]
    [InlineData("C")]
    public void A1_clipping_ancestors_cut_the_rectangle(string row)
    {
        var window = WindowTreeFixture.Create();
        var viewer = new ScrollViewer
        {
            X = 0,
            Y = 0,
            Width = 200,
            Height = 100,
        };
        window.Add(viewer);
        var rows = new List<StyleProbe>();
        for (int i = 0; i < 12; i++)
        {
            var r = new StyleProbe { Width = 200, Height = 40 };
            rows.Add(r);
            viewer.Add(r);
        }
        var hidden = new Panel
        {
            X = 300,
            Y = 300,
            Width = 100,
            Height = 100,
            Visible = false,
        };
        window.Add(hidden);
        var rowC = new StyleProbe { Width = 50, Height = 50 };
        hidden.Add(rowC);
        viewer.PerformLayout();
        viewer.ScrollTo(280);
        Assert.Equal(-280, rows[0].Y);
        Assert.Equal(80, rows[9].Y);
        window.TakePendingInvalidation();

        var target = row switch
        {
            "A" => rows[0],
            "B" => rows[9],
            _ => rowC,
        };
        target.Invalidate();

        Assert.Equal(row == "B" ? new Rectangle(0, 48, 200, 52) : null, window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }
}

[Collection(PartialRepaintSwitchesCollection.Name)]
public class PartialInvalidationSwitchTests
{
    [Fact]
    public void A1_the_switch_off_makes_every_invalidation_whole_window()
    {
        var (window, probe) = PartialInvalidationTests.ProbeInPanel();
        bool previous = PartialRepaint.Enabled;
        PartialRepaint.Enabled = false;
        try
        {
            probe.Invalidate();

            Assert.True(window.PendingWholeWindowForTest);
            Assert.Null(window.PendingDirtyForTest);
            Assert.True(probe.LastInvalidationForHostTest?.WholeWindow);
        }
        finally
        {
            PartialRepaint.Enabled = previous;
        }
    }

    [Fact]
    public void The_switch_off_makes_a_rectangle_invalidation_whole_window()
    {
        var (window, probe) = PartialInvalidationTests.ProbeInPanel();
        bool previous = PartialRepaint.Enabled;
        PartialRepaint.Enabled = false;
        try
        {
            probe.Invalidate(new RectangleF(5, 4, 20, 10));

            Assert.True(window.PendingWholeWindowForTest);
            Assert.Null(window.PendingDirtyForTest);
        }
        finally
        {
            PartialRepaint.Enabled = previous;
        }
    }
}
