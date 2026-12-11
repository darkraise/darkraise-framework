namespace Darkraise.Win32UI.Tests;

using System.Reflection;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// Acceptance tests for the EP-03 rendering pipeline design (A1-A9, A11-A13, A15), written from the spec's acceptance text.
// Expected values are literal numbers worked out from the spec: the overscan of a node with no shadow or focus ring is
// 32 logical pixels on every side, and window client coordinates add up X/Y along the parent chain.

internal static class Ep03Support
{
    internal static readonly Color Red = new(250, 1, 2);
    internal static readonly Color Green = new(3, 250, 4);
    internal static readonly Color Blue = new(5, 6, 250);
    internal static readonly Color Amber = new(251, 252, 7);
    internal static readonly Color Teal = new(8, 253, 254);
    internal static readonly Color Pink = new(255, 9, 253);
    internal static readonly Color Slate = new(40, 41, 42);

    /// <summary>A box-model leaf with a plain fill and optional shadow, whose paint hooks are switchable.</summary>
    internal sealed class Probe : Control
    {
        private Color _fill;
        private BoxShadow? _shadow;
        private readonly bool _allowsCulling;
        private readonly bool _whole;

        internal Color? DecorationColor { get; init; }

        internal bool DrawsBlur { get; init; }

        public Probe(Color fill, BoxShadow? shadow = null, bool allowsCulling = true, bool wholeWindow = false)
        {
            UsesBoxModel = true;
            _fill = fill;
            _shadow = shadow;
            _allowsCulling = allowsCulling;
            _whole = wholeWindow;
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

        protected override bool InvalidatesWholeWindow => _whole;

        internal override bool AllowsPaintCulling => _allowsCulling;

        internal override bool PaintsOverlayDecoration => DecorationColor is not null;

        protected override BoxStyle ComputeBoxStyle() =>
            new() { Background = _fill, Shadows = _shadow is { } s ? new[] { s } : ReadOnlyMemory<BoxShadow>.Empty };

        protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
        {
            if (DecorationColor is { } c)
                ctx.FillRectangle(0, 0, Width, Height, c);
            if (DrawsBlur)
                ctx.FillRoundedRectBackdropBlur(0, 0, Width, Height, default, 8f, Slate);
        }
    }

    /// <summary>A box-model leaf that paints nothing.</summary>
    internal sealed class Blank : Control
    {
        public Blank() => UsesBoxModel = false;
    }

    internal class Group : ContainerControl
    {
        private readonly bool _clip;

        public Group(bool clip = true)
        {
            UsesBoxModel = true;
            _clip = clip;
        }

        protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = _clip };
    }

    internal sealed class WholeGroup : Group
    {
        protected override bool InvalidatesWholeWindow => true;
    }

    internal sealed class TransformGroup : Group
    {
        internal override ChildRenderTransform? GetChildRenderTransform() => new(1f, 1f, 0f, 0f);
    }

    internal sealed class Ticker : Control, IFrameTickable
    {
        public int Ticks;

        public Ticker() => UsesBoxModel = true;

        public void OnFrameTick(float deltaMs) => Ticks++;

        protected override BoxStyle ComputeBoxStyle() => new() { Background = Teal };
    }

    internal sealed class QuietTicker : Control, IQuietFrameTickable
    {
        public int Ticks;

        public QuietTicker() => UsesBoxModel = true;

        public bool LastTickChangedVisuals => false;

        public void OnFrameTick(float deltaMs) => Ticks++;

        protected override BoxStyle ComputeBoxStyle() => new() { Background = Pink };
    }

    internal static T Place<T>(T control, int x, int y, int width, int height)
        where T : Control
    {
        control.X = x;
        control.Y = y;
        control.Width = width;
        control.Height = height;
        _ = control.CurrentBoxStyle;
        return control;
    }

    internal static bool Draws(RecordingDrawingContext r, Color color) =>
        r.Rects.Any(x => x.Color.Equals(color) || x.BorderColor.Equals(color))
        || r.Shadows.Any(s => s.Shadow.Color.Equals(color))
        || r.Texts.Any(t => t.Color.Equals(color));

    internal static RecordingDrawingContext RenderPartial(Window window, int width, int height, Rectangle? dirty)
    {
        var rec = new RecordingDrawingContext();
        window.RenderRegionForTest(rec, width, height, dirty);
        return rec;
    }

    internal static string Signature(RecordingDrawingContext r) =>
        string.Join(
            "\n",
            r.Rects.Select(x => "R " + (x with { Sequence = 0 })),
            r.Shadows.Select(x => "S " + (x with { Sequence = 0 })),
            r.Texts.Select(x => "T " + (x with { Sequence = 0 })),
            r.Gradients.Select(x => "G " + (x with { Sequence = 0 })),
            r.Images.Select(x => "I " + (x with { Sequence = 0 })),
            r.Clips.Select(x => "C " + (x with { Sequence = 0 })),
            r.ClipsF.Select(x => "F " + (x with { Sequence = 0 })),
            r.RoundedClips.Select(x => "Q " + (x with { Sequence = 0 })),
            r.OpacityPushes.Select(x => "O " + x)
        );

    internal static int CallCount(RecordingDrawingContext r) =>
        r.Rects.Count + r.Shadows.Count + r.Texts.Count + r.Gradients.Count + r.Images.Count;
}

[Collection("ThemeManager")]
public sealed class Ep03RenderingPipelineAcceptanceTests : IDisposable
{
    public Ep03RenderingPipelineAcceptanceTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    public void Dispose() => ThemeManager.Initialize();

    private static readonly BoxShadow WideShadow = new(0, 0, 40, 0, Ep03Support.Amber);

    // ------------------------------------------------------------------ A1

    private static (Window Window, Ep03Support.Probe Probe) NestedProbe(int layoutW = 800, int layoutH = 600)
    {
        var window = WindowTreeFixture.Create(layoutW, layoutH);
        var panel = new Ep03Support.Group();
        window.Add(panel);
        var probe = new Ep03Support.Probe(Ep03Support.Red);
        panel.Add(probe);
        Ep03Support.Place(panel, 20, 15, 500, 400);
        Ep03Support.Place(probe, 60, 70, 50, 30);
        window.TakePendingInvalidation();
        return (window, probe);
    }

    // The probe sits at window (80, 85), 50 x 30; 32 px of overscan each side gives (48, 53) 114 x 94.
    private static readonly Rectangle ExpectedNested = new(48, 53, 114, 94);

    [Fact]
    public void a1_invalidate_dirties_box_plus_overscan_in_window_coordinates_and_not_the_whole_window()
    {
        var (window, probe) = NestedProbe();
        int before = window.InvalidateVisualCountForTest;

        probe.Invalidate();

        Assert.Equal(ExpectedNested, window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
        Assert.Equal(before, window.InvalidateVisualCountForTest);
        Assert.Equal(new Control.InvalidationForHostTest(48, 53, 114, 94, false), probe.LastInvalidationForHostTest);
    }

    [Fact]
    public void a1_invalidate_box_style_dirties_box_plus_overscan_and_not_the_whole_window()
    {
        var (window, probe) = NestedProbe();

        probe.Fill = Ep03Support.Green;

        Assert.Equal(ExpectedNested, window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void a1_enabled_change_dirties_box_plus_overscan_and_not_the_whole_window()
    {
        var (window, probe) = NestedProbe();

        probe.Enabled = false;

        Assert.Equal(ExpectedNested, window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void a1_rectangles_of_two_invalidations_union_in_the_pending_dirty_rectangle()
    {
        var (window, probe) = NestedProbe();
        var other = new Ep03Support.Probe(Ep03Support.Blue);
        ((ContainerControl)probe.Parent!).Add(other);
        // Adding a child lays the panel out again, which moves the probe: place both after the add.
        Ep03Support.Place(probe, 60, 70, 50, 30);
        Ep03Support.Place(other, 300, 200, 40, 40);
        window.TakePendingInvalidation();

        probe.Invalidate();
        other.Invalidate();

        // other is at window (320, 215) 40 x 40 -> (288, 183) to (392, 287); probe's is (48, 53) to (162, 147).
        Assert.Equal(new Rectangle(48, 53, 344, 234), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void a1_rectangle_is_cut_to_the_padding_box_of_a_clipping_ancestor()
    {
        var window = WindowTreeFixture.Create();
        var panel = new Ep03Support.Group();
        window.Add(panel);
        var probe = new Ep03Support.Probe(Ep03Support.Red);
        panel.Add(probe);
        Ep03Support.Place(panel, 100, 100, 100, 100);
        Ep03Support.Place(probe, 10, 10, 50, 50);
        window.TakePendingInvalidation();

        probe.Invalidate();

        // Box (110, 110) 50 x 50, inflated to (78, 78)-(192, 192), cut to the panel's (100, 100)-(200, 200).
        Assert.Equal(new Rectangle(100, 100, 92, 92), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void a1_rectangle_is_cut_to_the_client_size_the_layout_supplies()
    {
        var window = WindowTreeFixture.Create(400, 300);
        var probe = new Ep03Support.Probe(Ep03Support.Red);
        window.Add(probe);
        Ep03Support.Place(probe, 380, 280, 50, 50);
        window.TakePendingInvalidation();

        probe.Invalidate();

        // Inflated (348, 248)-(462, 362), cut to the 400 x 300 client area.
        Assert.Equal(new Rectangle(348, 248, 52, 52), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);

        window.TakePendingInvalidation();
        var corner = new Ep03Support.Probe(Ep03Support.Blue);
        window.Add(corner);
        Ep03Support.Place(corner, 5, 5, 20, 20);
        window.TakePendingInvalidation();

        corner.Invalidate();

        // Inflated (-27, -27)-(57, 57), cut to start at the origin.
        Assert.Equal(new Rectangle(0, 0, 57, 57), window.PendingDirtyForTest);
    }

    [Fact]
    public void a1_rectangle_cut_to_nothing_dirties_nothing()
    {
        var window = WindowTreeFixture.Create(400, 300);
        var outside = new Ep03Support.Probe(Ep03Support.Red);
        var panel = new Ep03Support.Group();
        var insidePanelOutsideItsBox = new Ep03Support.Probe(Ep03Support.Green);
        window.Add(outside);
        window.Add(panel);
        panel.Add(insidePanelOutsideItsBox);
        Ep03Support.Place(outside, 900, 700, 50, 50);
        Ep03Support.Place(panel, 100, 100, 100, 100);
        Ep03Support.Place(insidePanelOutsideItsBox, 500, 500, 40, 40);
        window.TakePendingInvalidation();

        outside.Invalidate();
        Assert.Equal((null, false), window.TakePendingInvalidation());

        insidePanelOutsideItsBox.Invalidate();
        Assert.Equal((null, false), window.TakePendingInvalidation());

        panel.Visible = false;
        window.TakePendingInvalidation();
        var shown = new Ep03Support.Probe(Ep03Support.Blue);
        panel.Add(shown);
        Ep03Support.Place(shown, 10, 10, 20, 20);
        window.TakePendingInvalidation();

        shown.Invalidate();
        Assert.Equal((null, false), window.TakePendingInvalidation());
    }

    [Fact]
    public void a1_rectangle_unions_the_last_box_with_the_current_box()
    {
        var (window, probe) = NestedProbe();
        probe.Invalidate();
        window.TakePendingInvalidation();

        // A mover that repositions without any whole-window request, as a scroll viewer does.
        probe.SetPositionOnly(300, 200);
        probe.Invalidate();

        // Last box at window (80, 85) -> (48, 53) to (162, 147); current at (320, 215) -> (288, 183) to (402, 277).
        Assert.Equal(new Rectangle(48, 53, 354, 224), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void a1_rectangle_keeps_the_last_overscan_when_the_shadow_that_made_it_goes_away()
    {
        var window = WindowTreeFixture.Create();
        var probe = new Ep03Support.Probe(Ep03Support.Red, WideShadow);
        window.Add(probe);
        Ep03Support.Place(probe, 100, 100, 50, 30);
        window.TakePendingInvalidation();

        probe.Invalidate();
        // A 40 px blur reaches 40 px, more than the 32 px minimum: (60, 60) 130 x 110.
        Assert.Equal(new Rectangle(60, 60, 130, 110), window.PendingDirtyForTest);
        window.TakePendingInvalidation();

        probe.Shadow = null;

        Assert.Equal(new Rectangle(60, 60, 130, 110), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }

    // ------------------------------------------------------------------ A2

    private static (Window Window, Ep03Support.Group Group, Ep03Support.Probe Probe) Scene()
    {
        var window = WindowTreeFixture.Create();
        var group = new Ep03Support.Group();
        window.Add(group);
        var probe = new Ep03Support.Probe(Ep03Support.Red);
        group.Add(probe);
        Ep03Support.Place(group, 50, 50, 300, 200);
        Ep03Support.Place(probe, 10, 10, 40, 40);
        window.TakePendingInvalidation();
        return (window, group, probe);
    }

    [Fact]
    public void a2_scene_baseline_an_invalidation_is_partial()
    {
        var (window, _, probe) = Scene();

        probe.Invalidate();

        Assert.False(window.PendingWholeWindowForTest);
        Assert.NotNull(window.PendingDirtyForTest);
    }

    public static TheoryData<string> WholeWindowActions =>
        ["x", "y", "width", "height", "visible-without-layout", "visible", "insert", "remove", "detach"];

    [Theory]
    [MemberData(nameof(WholeWindowActions))]
    public void a2_geometry_visibility_and_tree_changes_request_a_whole_window_repaint(string action)
    {
        var (window, group, probe) = Scene();
        var spare = new Ep03Support.Probe(Ep03Support.Blue);
        group.Add(spare);
        Ep03Support.Place(spare, 100, 10, 30, 30);
        window.TakePendingInvalidation();

        switch (action)
        {
            case "x":
                probe.X = 22;
                break;
            case "y":
                probe.Y = 23;
                break;
            case "width":
                probe.Width = 41;
                break;
            case "height":
                probe.Height = 43;
                break;
            case "visible-without-layout":
                probe.SetVisibleWithoutLayout(false);
                break;
            case "visible":
                probe.Visible = false;
                break;
            case "insert":
                group.Insert(0, new Ep03Support.Probe(Ep03Support.Pink));
                break;
            case "remove":
                group.Remove(spare);
                break;
            case "detach":
                group.Detach(spare);
                break;
        }

        Assert.True(window.PendingWholeWindowForTest, action);
    }

    [Fact]
    public void a2_invalidation_in_effect_space_requests_a_whole_window_repaint()
    {
        var window = WindowTreeFixture.Create();
        var animate = new Animate { IsActive = false };
        var inner = new Ep03Support.Group();
        var probe = new Ep03Support.Probe(Ep03Support.Red);
        window.Add(animate);
        animate.Add(inner);
        inner.Add(probe);
        Ep03Support.Place(animate, 50, 50, 300, 200);
        Ep03Support.Place(inner, 10, 10, 200, 100);
        Ep03Support.Place(probe, 10, 10, 40, 40);
        window.TakePendingInvalidation();

        probe.Invalidate();

        Assert.True(window.PendingWholeWindowForTest);
        Assert.Equal(new Control.InvalidationForHostTest(0, 0, 0, 0, true), probe.LastInvalidationForHostTest);
    }

    [Fact]
    public void a2_invalidation_under_a_child_render_transform_requests_a_whole_window_repaint()
    {
        var window = WindowTreeFixture.Create();
        var host = new Ep03Support.TransformGroup();
        var probe = new Ep03Support.Probe(Ep03Support.Red);
        window.Add(host);
        host.Add(probe);
        Ep03Support.Place(host, 50, 50, 300, 200);
        Ep03Support.Place(probe, 10, 10, 40, 40);
        window.TakePendingInvalidation();

        probe.Invalidate();

        Assert.True(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void a2_invalidation_under_an_ancestor_that_invalidates_the_whole_window_requests_a_whole_window_repaint()
    {
        var window = WindowTreeFixture.Create();
        var host = new Ep03Support.WholeGroup();
        var probe = new Ep03Support.Probe(Ep03Support.Red);
        window.Add(host);
        host.Add(probe);
        Ep03Support.Place(host, 50, 50, 300, 200);
        Ep03Support.Place(probe, 10, 10, 40, 40);
        window.TakePendingInvalidation();

        probe.Invalidate();

        Assert.True(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void a2_invalidation_of_a_node_that_invalidates_the_whole_window_requests_a_whole_window_repaint()
    {
        var window = WindowTreeFixture.Create();
        var probe = new Ep03Support.Probe(Ep03Support.Red, wholeWindow: true);
        window.Add(probe);
        Ep03Support.Place(probe, 50, 50, 40, 40);
        window.TakePendingInvalidation();

        probe.Invalidate();

        Assert.True(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void a2_invalidation_after_a_whole_paint_that_drew_a_backdrop_blur_requests_a_whole_window_repaint()
    {
        var window = WindowTreeFixture.Create();
        var blurry = new Ep03Support.Probe(Ep03Support.Red) { DrawsBlur = true };
        var other = new Ep03Support.Probe(Ep03Support.Green);
        window.Add(blurry);
        window.Add(other);
        Ep03Support.Place(blurry, 400, 300, 100, 100);
        Ep03Support.Place(other, 50, 50, 40, 40);
        window.TakePendingInvalidation();

        var rec = Ep03Support.RenderPartial(window, 800, 600, null);
        Assert.Equal(1, rec.BackdropBlurCount);
        window.TakePendingInvalidation();

        other.Invalidate();

        Assert.True(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void a2_invalidation_after_a_whole_paint_without_a_blur_stays_partial()
    {
        var window = WindowTreeFixture.Create();
        var other = new Ep03Support.Probe(Ep03Support.Green);
        window.Add(other);
        Ep03Support.Place(other, 50, 50, 40, 40);
        window.TakePendingInvalidation();
        Ep03Support.RenderPartial(window, 800, 600, null);
        window.TakePendingInvalidation();

        other.Invalidate();

        Assert.False(window.PendingWholeWindowForTest);
        Assert.NotNull(window.PendingDirtyForTest);
    }

    [Fact]
    public void a2_a_partial_paint_that_meets_a_blur_requests_a_whole_window_repaint_at_once()
    {
        var window = WindowTreeFixture.Create();
        var blurry = new Ep03Support.Probe(Ep03Support.Red) { DrawsBlur = true };
        window.Add(blurry);
        Ep03Support.Place(blurry, 100, 100, 100, 100);
        window.TakePendingInvalidation();

        Ep03Support.RenderPartial(window, 800, 600, new Rectangle(90, 90, 150, 150));

        Assert.True(window.PendingWholeWindowForTest);
    }

    // ------------------------------------------------------------------ A3 (neg)

    private static readonly Color DecorationInk = new(11, 22, 233);
    private static readonly Rectangle Dirty = new(100, 100, 200, 150);

    private static Window CullScene(
        out Ep03Support.Probe inside,
        out Ep03Support.Probe outside,
        out Ep03Support.Probe decorated,
        out ListBox list,
        bool listInside
    )
    {
        var window = WindowTreeFixture.Create();
        inside = new Ep03Support.Probe(Ep03Support.Red);
        outside = new Ep03Support.Probe(Ep03Support.Green, new BoxShadow(0, 0, 6, 0, Ep03Support.Amber));
        decorated = new Ep03Support.Probe(Ep03Support.Blue) { DecorationColor = DecorationInk };
        list = new ListBox();
        window.Add(inside);
        window.Add(outside);
        window.Add(decorated);
        window.Add(list);
        Ep03Support.Place(inside, 120, 120, 40, 40);
        // Each sibling is more than 32 px beyond the dirty rectangle's (100, 100)-(300, 250) edges.
        Ep03Support.Place(outside, 500, 400, 50, 50);
        Ep03Support.Place(decorated, 450, 300, 40, 40);
        if (listInside)
            Ep03Support.Place(list, 150, 160, 120, 80);
        else
            Ep03Support.Place(list, 600, 100, 120, 80);
        window.TakePendingInvalidation();
        return window;
    }

    [Fact]
    public void a3_partial_paint_clips_to_the_dirty_rectangle_aliased_and_skips_siblings_outside_it()
    {
        var window = CullScene(out _, out _, out _, out _, listInside: false);

        var rec = Ep03Support.RenderPartial(window, 800, 600, Dirty);

        Assert.NotEmpty(rec.ClipsF);
        var clip = rec.ClipsF[0];
        Assert.Equal((100f, 100f, 200f, 150f, true), (clip.X, clip.Y, clip.W, clip.H, clip.Aliased));
        Assert.True(Ep03Support.Draws(rec, Ep03Support.Red), "the node inside the rectangle paints");
        Assert.False(Ep03Support.Draws(rec, Ep03Support.Green), "sibling beyond box plus overscan: fill");
        Assert.False(Ep03Support.Draws(rec, Ep03Support.Amber), "sibling beyond box plus overscan: shadow");
        Assert.False(Ep03Support.Draws(rec, Ep03Support.Blue), "decorated sibling: fill");
        Assert.False(Ep03Support.Draws(rec, DecorationInk), "decorated sibling: decoration");
        Assert.DoesNotContain(rec.Rects, r => r.X >= 400);
        Assert.DoesNotContain(rec.Texts, t => t.X >= 400);
        Assert.DoesNotContain(rec.Shadows, s => s.X >= 400);
        Assert.DoesNotContain(rec.Gradients, g => g.X >= 400);
        Assert.DoesNotContain(rec.Images, i => i.DestX >= 400);
    }

    [Fact]
    public void a3_the_same_siblings_do_paint_when_the_dirty_rectangle_reaches_them()
    {
        var window = CullScene(out _, out _, out _, out _, listInside: false);

        var rec = Ep03Support.RenderPartial(window, 800, 600, new Rectangle(0, 0, 800, 600));

        Assert.True(Ep03Support.Draws(rec, Ep03Support.Green));
        Assert.True(Ep03Support.Draws(rec, Ep03Support.Blue));
        Assert.True(Ep03Support.Draws(rec, DecorationInk));
        Assert.Contains(rec.Rects, r => r.X >= 600);
    }

    [Fact]
    public void a3_a_list_box_outside_the_dirty_rectangle_records_no_draw_call_and_inside_it_does()
    {
        var outsideWindow = CullScene(out _, out _, out _, out _, listInside: false);
        var rec = Ep03Support.RenderPartial(outsideWindow, 800, 600, Dirty);
        Assert.DoesNotContain(rec.Rects, r => r.X >= 590);
        Assert.DoesNotContain(rec.Texts, t => t.X >= 590);

        var insideWindow = CullScene(out _, out _, out _, out _, listInside: true);
        var control = Ep03Support.RenderPartial(insideWindow, 800, 600, Dirty);
        Assert.Contains(control.Rects, r => r.X >= 140 && r.X < 280 && r.Y >= 150 && r.W >= 100);
    }

    // ------------------------------------------------------------------ A4

    [Fact]
    public void a4_scrolled_scroll_viewer_records_the_draw_calls_of_only_the_cards_that_meet_the_viewport()
    {
        const int cards = 50;
        const int cardHeight = 100;
        const int offset = 1230;

        (Window Window, ScrollViewer Viewer) Build(Func<int, bool> shown)
        {
            var window = WindowTreeFixture.Create();
            var viewer = new ScrollViewer();
            window.Add(viewer);
            for (int i = 0; i < cards; i++)
            {
                Control card = shown(i)
                    ? new Ep03Support.Probe(new Color((byte)(10 + i), (byte)(200 - i), 77))
                    : new Ep03Support.Blank();
                viewer.Add(card);
                card.Height = cardHeight;
            }
            Ep03Support.Place(viewer, 0, 0, 400, 300);
            viewer.PerformLayout();
            foreach (var child in viewer.Children)
                _ = child.CurrentBoxStyle;
            viewer.ScrollTo(offset);
            window.TakePendingInvalidation();
            return (window, viewer);
        }

        // Card i spans [100 i, 100 i + 100) in content; the viewport is [1230, 1530); 32 px of overscan.
        // Card 11 ends at 1200 and reaches 1232 > 1230; card 10 reaches 1132; card 15 starts at 1500 and
        // reaches 1468 < 1530; card 16 reaches 1568.
        static bool MeetsViewport(int i) => i is >= 11 and <= 15;

        var (all, allViewer) = Build(_ => true);
        var (some, someViewer) = Build(MeetsViewport);
        Assert.Equal(offset, allViewer.ScrollY);
        Assert.Equal(offset, someViewer.ScrollY);

        var full = Ep03Support.RenderPartial(all, 800, 600, null);
        var reference = Ep03Support.RenderPartial(some, 800, 600, null);

        Assert.Equal(Ep03Support.Signature(reference), Ep03Support.Signature(full));
        Assert.True(Ep03Support.CallCount(full) > 0);
        Assert.True(all.PaintCounters.CulledNodes >= cards - 5);
    }

    // ------------------------------------------------------------------ A5

    private static readonly Rectangle Region = new(100, 100, 200, 150);

    [Fact]
    public void a5_a_partly_visible_node_is_painted()
    {
        var window = WindowTreeFixture.Create();
        var node = new Ep03Support.Probe(Ep03Support.Red);
        window.Add(node);
        Ep03Support.Place(node, 60, 60, 80, 80);
        window.TakePendingInvalidation();

        var rec = Ep03Support.RenderPartial(window, 800, 600, Region);

        Assert.True(Ep03Support.Draws(rec, Ep03Support.Red));
    }

    [Fact]
    public void a5_a_node_reached_only_through_its_overscan_is_painted()
    {
        var window = WindowTreeFixture.Create();
        var right = new Ep03Support.Probe(Ep03Support.Red);
        var below = new Ep03Support.Probe(Ep03Support.Green);
        var far = new Ep03Support.Probe(Ep03Support.Blue);
        window.Add(right);
        window.Add(below);
        window.Add(far);
        // Both boxes touch the rectangle's (300, 250) corner edges without overlapping, 32 px of overscan reaches in.
        Ep03Support.Place(right, 300, 120, 40, 40);
        Ep03Support.Place(below, 120, 250, 40, 40);
        // This one is 33 px past the right edge: its overscan stops 1 px short.
        Ep03Support.Place(far, 333, 120, 40, 40);
        window.TakePendingInvalidation();

        var rec = Ep03Support.RenderPartial(window, 800, 600, Region);

        Assert.True(Ep03Support.Draws(rec, Ep03Support.Red));
        Assert.True(Ep03Support.Draws(rec, Ep03Support.Green));
        Assert.False(Ep03Support.Draws(rec, Ep03Support.Blue));
    }

    [Fact]
    public void a5_a_child_that_overflows_a_non_clipping_parent_is_painted_where_only_the_overflow_meets_the_rectangle()
    {
        var window = WindowTreeFixture.Create();
        var parent = new Ep03Support.Group(clip: false);
        var child = new Ep03Support.Probe(Ep03Support.Red);
        window.Add(parent);
        parent.Add(child);
        Ep03Support.Place(parent, 10, 10, 30, 30);
        // The parent's box and 32 px of overscan end at x 72, y 72; the child lands at window (130, 130).
        Ep03Support.Place(child, 120, 120, 40, 40);
        window.TakePendingInvalidation();

        var rec = Ep03Support.RenderPartial(window, 800, 600, Region);

        Assert.True(Ep03Support.Draws(rec, Ep03Support.Red));
    }

    [Fact]
    public void a5_the_same_child_under_a_clipping_parent_that_misses_the_rectangle_is_not_painted()
    {
        var window = WindowTreeFixture.Create();
        var parent = new Ep03Support.Group(clip: true);
        var child = new Ep03Support.Probe(Ep03Support.Red);
        window.Add(parent);
        parent.Add(child);
        Ep03Support.Place(parent, 10, 10, 30, 30);
        Ep03Support.Place(child, 120, 120, 40, 40);
        window.TakePendingInvalidation();

        var rec = Ep03Support.RenderPartial(window, 800, 600, Region);

        Assert.False(Ep03Support.Draws(rec, Ep03Support.Red));
    }

    [Fact]
    public void a5_nodes_in_effect_space_are_painted_even_where_their_untransformed_boxes_miss_the_rectangle()
    {
        var window = WindowTreeFixture.Create();
        var animate = new Animate { IsActive = false };
        var inner = new Ep03Support.Probe(Ep03Support.Red);
        window.Add(animate);
        animate.Add(inner);
        Ep03Support.Place(animate, 10, 10, 60, 60);
        Ep03Support.Place(inner, 0, 0, 40, 40);
        window.TakePendingInvalidation();

        var rec = Ep03Support.RenderPartial(window, 800, 600, new Rectangle(400, 300, 100, 100));

        Assert.True(Ep03Support.Draws(rec, Ep03Support.Red));
    }

    [Fact]
    public void a5_opted_out_controls_scrolled_out_of_a_viewport_are_painted_on_a_whole_window_paint()
    {
        var window = WindowTreeFixture.Create();
        var viewer = new ScrollViewer();
        window.Add(viewer);
        var filler = new Ep03Support.Blank { Height = 300 };
        var optedOut = new Ep03Support.Probe(Ep03Support.Red, allowsCulling: false) { Height = 50 };
        var normal = new Ep03Support.Probe(Ep03Support.Green) { Height = 50 };
        viewer.Add(filler);
        viewer.Add(optedOut);
        viewer.Add(normal);
        Ep03Support.Place(viewer, 0, 0, 300, 200);
        viewer.PerformLayout();
        _ = optedOut.CurrentBoxStyle;
        _ = normal.CurrentBoxStyle;
        window.TakePendingInvalidation();
        Assert.True(optedOut.Y >= 200, $"setup: opted-out control is below the viewport at {optedOut.Y}");

        var rec = Ep03Support.RenderPartial(window, 800, 600, null);

        Assert.True(Ep03Support.Draws(rec, Ep03Support.Red));
        Assert.False(Ep03Support.Draws(rec, Ep03Support.Green));
    }

    [Fact]
    public void a5_an_opted_out_control_that_misses_the_dirty_rectangle_is_still_skipped()
    {
        var window = WindowTreeFixture.Create();
        var optedOut = new Ep03Support.Probe(Ep03Support.Red, allowsCulling: false);
        window.Add(optedOut);
        Ep03Support.Place(optedOut, 600, 400, 50, 50);
        window.TakePendingInvalidation();

        var rec = Ep03Support.RenderPartial(window, 800, 600, Region);

        Assert.False(Ep03Support.Draws(rec, Ep03Support.Red));
    }
}

[Collection(PartialRepaintSwitchesCollection.Name)]
public sealed class Ep03RenderingPipelineSwitchAcceptanceTests : IDisposable
{
    private readonly bool _enabled = PartialRepaint.Enabled;
    private readonly bool _culling = PartialRepaint.CullingEnabled;

    public Ep03RenderingPipelineSwitchAcceptanceTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    public void Dispose()
    {
        PartialRepaint.Enabled = _enabled;
        PartialRepaint.CullingEnabled = _culling;
        ThemeManager.Initialize();
    }

    [Fact]
    public void a2_when_partial_repaint_is_switched_off_an_invalidation_requests_a_whole_window_repaint()
    {
        var window = WindowTreeFixture.Create();
        var probe = new Ep03Support.Probe(Ep03Support.Red);
        window.Add(probe);
        Ep03Support.Place(probe, 50, 50, 40, 40);
        window.TakePendingInvalidation();

        PartialRepaint.Enabled = false;
        probe.Invalidate();
        Assert.True(window.PendingWholeWindowForTest);

        window.TakePendingInvalidation();
        probe.Fill = Ep03Support.Blue;
        Assert.True(window.PendingWholeWindowForTest);

        window.TakePendingInvalidation();
        PartialRepaint.Enabled = true;
        probe.Invalidate();
        Assert.False(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void a5_everything_is_painted_when_culling_is_switched_off()
    {
        var window = WindowTreeFixture.Create();
        var near = new Ep03Support.Probe(Ep03Support.Red);
        var far = new Ep03Support.Probe(Ep03Support.Green);
        var nested = new Ep03Support.Group();
        var inside = new Ep03Support.Probe(Ep03Support.Blue);
        window.Add(near);
        window.Add(far);
        window.Add(nested);
        nested.Add(inside);
        Ep03Support.Place(near, 120, 120, 40, 40);
        Ep03Support.Place(far, 600, 450, 50, 50);
        Ep03Support.Place(nested, 400, 400, 30, 30);
        Ep03Support.Place(inside, 200, 100, 40, 40);
        window.TakePendingInvalidation();
        var region = new Rectangle(100, 100, 200, 150);

        PartialRepaint.CullingEnabled = true;
        var culled = Ep03Support.RenderPartial(window, 800, 600, region);
        Assert.True(Ep03Support.Draws(culled, Ep03Support.Red));
        Assert.False(Ep03Support.Draws(culled, Ep03Support.Green));

        PartialRepaint.CullingEnabled = false;
        var everything = Ep03Support.RenderPartial(window, 800, 600, region);

        Assert.True(Ep03Support.Draws(everything, Ep03Support.Red));
        Assert.True(Ep03Support.Draws(everything, Ep03Support.Green));
        Assert.True(Ep03Support.Draws(everything, Ep03Support.Blue));
    }
}

[Collection("ThemeManager")]
public sealed class Ep03RenderingPipelineWindowAndSchedulerAcceptanceTests : IDisposable
{
    public Ep03RenderingPipelineWindowAndSchedulerAcceptanceTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    public void Dispose() => ThemeManager.Initialize();

    // ------------------------------------------------------------------ A6

    [Fact]
    public void a6_perform_layout_marks_the_whole_window_dirty_without_a_window_handle()
    {
        var window = new Window();
        Assert.Equal(IntPtr.Zero, window.Handle);
        window.TakePendingInvalidation();

        window.PerformLayout();

        Assert.True(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void a6_a_theme_change_marks_the_whole_window_dirty_without_a_window_handle()
    {
        var window = new Window();
        Assert.Equal(IntPtr.Zero, window.Handle);
        window.TakePendingInvalidation();

        window.OnThemeChanged();

        Assert.True(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void a6_a_zoom_change_marks_the_whole_window_dirty_without_a_window_handle()
    {
        var window = new Window();
        Assert.Equal(IntPtr.Zero, window.Handle);
        window.TakePendingInvalidation();

        window.RequestZoom(1.5f);

        Assert.Equal(1.5f, window.AppliedZoom);
        Assert.True(window.PendingWholeWindowForTest);
    }

    // ------------------------------------------------------------------ A7

    [Fact]
    public void a7_the_scheduler_asks_for_a_16_ms_timer_or_15_ms_when_16_lands_near_31_ms()
    {
        var window = WindowTreeFixture.Create();
        var scheduler = new FrameScheduler(window);
        var ticker = new Ep03Support.Ticker();
        window.Add(ticker);

        scheduler.RegisterContinuous(ticker);

        var started = Assert.Single(scheduler.TimerEventsForTest);
        Assert.True(started.Started);
        // 16 ms by the spec; 15 ms is the spec's own fallback when the first task measured 16 ms landing near 31 ms.
        Assert.Contains(started.IntervalMs, new[] { 16, 15 });
        Assert.Equal(FrameScheduler.FrameIntervalMs, started.IntervalMs);
    }

    [Fact]
    public void a7_the_framework_declares_no_time_begin_period_or_time_end_period_import()
    {
        var assemblies = new List<Assembly> { typeof(Window).Assembly };
        foreach (
            var name in typeof(Window)
                .Assembly.GetReferencedAssemblies()
                .Where(n => n.Name!.StartsWith("Darkraise", StringComparison.Ordinal))
        )
            assemblies.Add(Assembly.Load(name));

        var offenders = new List<string>();
        const BindingFlags All =
            BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance
            | BindingFlags.DeclaredOnly;
        foreach (var assembly in assemblies)
        {
            foreach (var type in SafeTypes(assembly))
            {
                foreach (var method in type.GetMethods(All))
                {
                    var entry = method.GetCustomAttribute<DllImportAttribute>()?.EntryPoint;
                    if (IsTimePeriod(method.Name) || IsTimePeriod(entry))
                        offenders.Add($"{type.FullName}.{method.Name}");
                }
            }
        }

        Assert.Empty(offenders);

        static bool IsTimePeriod(string? name) =>
            name is not null
            && (
                name.Contains("timeBeginPeriod", StringComparison.OrdinalIgnoreCase)
                || name.Contains("timeEndPeriod", StringComparison.OrdinalIgnoreCase)
            );

        static IEnumerable<Type> SafeTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                return e.Types.Where(t => t is not null)!;
            }
        }
    }

    // ------------------------------------------------------------------ A8 / A9 / A15

    private static (Window Window, FrameScheduler Scheduler, Ep03Support.Ticker Ticker) TickerScene()
    {
        var window = WindowTreeFixture.Create(withScheduler: true);
        var group = new Ep03Support.Group();
        window.Add(group);
        var ticker = new Ep03Support.Ticker();
        group.Add(ticker);
        Ep03Support.Place(group, 40, 30, 300, 200);
        Ep03Support.Place(ticker, 20, 25, 60, 20);
        var scheduler = window.FrameScheduler!;
        scheduler.RegisterContinuous(ticker);
        window.TakePendingInvalidation();
        return (window, scheduler, ticker);
    }

    [Fact]
    public void a8_a_step_with_a_ticked_parented_continuous_control_invalidates_its_dirty_rectangle_only()
    {
        var (window, scheduler, ticker) = TickerScene();
        int before = window.InvalidateVisualCountForTest;

        scheduler.Step(15f);

        Assert.Equal(1, ticker.Ticks);
        // The ticker sits at window (60, 55), 60 x 20: inflated by 32 it is (28, 23)-(152, 107), cut to the clipping
        // group's box, which starts at (40, 30).
        Assert.Equal(new Rectangle(40, 30, 112, 77), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
        Assert.Equal(before, window.InvalidateVisualCountForTest);
        Assert.Equal(new Control.InvalidationForHostTest(40, 30, 112, 77, false), ticker.LastInvalidationForHostTest);
    }

    [Fact]
    public void a9_a_step_in_which_only_quiet_ticks_ran_invalidates_nothing()
    {
        var window = WindowTreeFixture.Create(withScheduler: true);
        var quiet = new Ep03Support.QuietTicker();
        window.Add(quiet);
        Ep03Support.Place(quiet, 60, 55, 60, 20);
        var scheduler = window.FrameScheduler!;
        scheduler.RegisterContinuous(quiet);
        window.TakePendingInvalidation();
        int before = window.InvalidateVisualCountForTest;
        var recorded = quiet.LastInvalidationForHostTest;

        scheduler.Step(15f);
        scheduler.Step(15f);

        Assert.Equal(2, quiet.Ticks);
        Assert.Equal((null, false), window.TakePendingInvalidation());
        Assert.Equal(before, window.InvalidateVisualCountForTest);
        Assert.Equal(recorded, quiet.LastInvalidationForHostTest);
    }

    [Fact]
    public void a9_a_quiet_tick_does_not_hide_a_loud_one_beside_it()
    {
        var window = WindowTreeFixture.Create(withScheduler: true);
        var quiet = new Ep03Support.QuietTicker();
        var loud = new Ep03Support.Ticker();
        window.Add(quiet);
        window.Add(loud);
        Ep03Support.Place(quiet, 500, 400, 60, 20);
        Ep03Support.Place(loud, 60, 55, 60, 20);
        var scheduler = window.FrameScheduler!;
        scheduler.RegisterContinuous(quiet);
        scheduler.RegisterContinuous(loud);
        window.TakePendingInvalidation();
        var recorded = quiet.LastInvalidationForHostTest;

        scheduler.Step(15f);

        Assert.Equal(new Rectangle(28, 23, 124, 84), window.PendingDirtyForTest);
        Assert.Equal(recorded, quiet.LastInvalidationForHostTest);
    }

    private const int WmEnable = 0x000A;

    [Fact]
    public void a15_a_step_in_a_window_disabled_under_a_modal_invalidates_nothing_and_re_enabling_marks_it_whole_window_dirty()
    {
        var (window, scheduler, ticker) = TickerScene();

        window.HandleMessageForTest(WmEnable, IntPtr.Zero, IntPtr.Zero);
        Assert.True(window.IsDisabledDimmed);
        window.TakePendingInvalidation();
        int before = window.InvalidateVisualCountForTest;

        scheduler.Step(15f);
        scheduler.Step(15f);

        Assert.Equal(2, ticker.Ticks);
        Assert.Equal((null, false), window.TakePendingInvalidation());
        Assert.Equal(before, window.InvalidateVisualCountForTest);

        window.HandleMessageForTest(WmEnable, 1, IntPtr.Zero);

        Assert.False(window.IsDisabledDimmed);
        Assert.True(window.PendingWholeWindowForTest);
    }

    // ------------------------------------------------------------------ A11

    [Fact]
    public void a11_the_timer_seam_shows_the_timer_stopped_once_the_last_registration_is_gone()
    {
        var window = WindowTreeFixture.Create();
        var scheduler = new FrameScheduler(window);
        var first = new Ep03Support.Ticker();
        var second = new Ep03Support.Ticker();
        window.Add(first);
        window.Add(second);

        scheduler.RegisterContinuous(first);
        scheduler.RegisterContinuous(second);
        Assert.True(scheduler.IsTimerRunningForTest);

        scheduler.UnregisterContinuous(first);
        Assert.True(scheduler.IsTimerRunningForTest);
        Assert.DoesNotContain(scheduler.TimerEventsForTest, e => !e.Started);

        scheduler.UnregisterContinuous(second);

        Assert.False(scheduler.IsTimerRunningForTest);
        Assert.Equal(2, scheduler.TimerEventsForTest.Count);
        Assert.True(scheduler.TimerEventsForTest[0].Started);
        Assert.False(scheduler.TimerEventsForTest[1].Started);
    }

    [Fact]
    public void a11_a_transition_registration_that_has_nothing_to_animate_stops_the_timer_after_a_step()
    {
        var window = WindowTreeFixture.Create();
        var scheduler = new FrameScheduler(window);
        var probe = new Ep03Support.Probe(Ep03Support.Red);
        window.Add(probe);

        scheduler.Register(probe);
        Assert.True(scheduler.IsTimerRunningForTest);

        scheduler.Step(15f);

        Assert.False(scheduler.IsTimerRunningForTest);
        Assert.False(scheduler.TimerEventsForTest[^1].Started);
    }

    [Fact]
    public void a11_a_timer_restarts_on_a_new_registration_after_it_stopped()
    {
        var window = WindowTreeFixture.Create();
        var scheduler = new FrameScheduler(window);
        var ticker = new Ep03Support.Ticker();
        window.Add(ticker);

        scheduler.RegisterContinuous(ticker);
        scheduler.UnregisterContinuous(ticker);
        scheduler.RegisterContinuous(ticker);

        Assert.True(scheduler.IsTimerRunningForTest);
        Assert.Equal(new[] { true, false, true }, scheduler.TimerEventsForTest.Select(e => e.Started).ToArray());
    }

    // ------------------------------------------------------------------ A12

    private const string Family = "Segoe UI";

    private static (float, float) Measure(Direct2DDrawingContext ctx, string text) => ctx.MeasureText(text, Family, 12f, 0);

    private static void Fill(Direct2DDrawingContext ctx, string entry)
    {
        Measure(ctx, entry);
        for (int i = 1; i <= 2047; i++)
            Measure(ctx, "filler-" + i);
    }

    [Fact]
    public void a12_reading_the_entry_then_adding_2047_new_ones_keeps_it_and_evicts_the_first_filler()
    {
        D2DOffscreenHarness.Render(
            8,
            ctx =>
            {
                Fill(ctx, "entry");
                Assert.Equal(2048, ctx.MeasureCacheCountForTest);
                int hits = ctx.MeasureCacheHitsForTest;

                Measure(ctx, "entry");
                Assert.Equal(hits + 1, ctx.MeasureCacheHitsForTest);
                hits = ctx.MeasureCacheHitsForTest;

                for (int i = 1; i <= 2047; i++)
                    Measure(ctx, "fresh-" + i);
                Assert.Equal(hits, ctx.MeasureCacheHitsForTest);
                Assert.Equal(2048, ctx.MeasureCacheCountForTest);

                Measure(ctx, "entry");
                Assert.Equal(hits + 1, ctx.MeasureCacheHitsForTest);

                Measure(ctx, "filler-1");
                Assert.Equal(hits + 1, ctx.MeasureCacheHitsForTest);
            }
        );
    }

    [Fact]
    public void a12_a_2048th_new_entry_evicts_the_entry()
    {
        D2DOffscreenHarness.Render(
            8,
            ctx =>
            {
                Fill(ctx, "entry");
                Measure(ctx, "entry");
                for (int i = 1; i <= 2047; i++)
                    Measure(ctx, "fresh-" + i);
                int hits = ctx.MeasureCacheHitsForTest;

                Measure(ctx, "fresh-2048");
                Assert.Equal(2048, ctx.MeasureCacheCountForTest);
                Assert.Equal(hits, ctx.MeasureCacheHitsForTest);

                Measure(ctx, "entry");
                Assert.Equal(hits, ctx.MeasureCacheHitsForTest);
            }
        );
    }

    [Fact]
    public void a12_the_cache_never_holds_more_than_2048_entries()
    {
        D2DOffscreenHarness.Render(
            8,
            ctx =>
            {
                for (int i = 0; i < 4200; i++)
                    Measure(ctx, "many-" + i);
                Assert.Equal(2048, ctx.MeasureCacheCountForTest);
            }
        );
    }

    // ------------------------------------------------------------------ A13

    private sealed class Gallery
    {
        public required Window Window { get; init; }
        public required Ep03Support.Probe Card { get; init; }
        public required ProgressBar Progress { get; init; }
        public required CheckBox Check { get; init; }
        public required Button Button { get; init; }
    }

    private static Gallery BuildGallery()
    {
        var window = WindowTreeFixture.Create(200, 200);
        var card = new Ep03Support.Probe(new Color(30, 90, 160), new BoxShadow(0, 4, 12, 0, new Color(0, 0, 0, 150)));
        var progress = new ProgressBar { Value = 40 };
        var check = new CheckBox { Text = "Option" };
        var button = new Button { Text = "Run" };
        var label = new Label { Text = "Gallery" };
        var badge = new Badge { Text = "3" };
        var slider = new Slider();
        var panel = new Panel();
        window.Add(card);
        window.Add(progress);
        window.Add(check);
        window.Add(button);
        window.Add(label);
        window.Add(badge);
        window.Add(slider);
        window.Add(panel);
        Ep03Support.Place(card, 14, 14, 70, 40);
        Ep03Support.Place(progress, 100, 20, 80, 8);
        Ep03Support.Place(check, 100, 40, 90, 22);
        Ep03Support.Place(button, 14, 90, 70, 28);
        Ep03Support.Place(label, 100, 90, 80, 20);
        Ep03Support.Place(badge, 150, 120, 30, 20);
        Ep03Support.Place(slider, 14, 140, 120, 24);
        Ep03Support.Place(panel, 100, 160, 90, 30);
        window.TakePendingInvalidation();
        return new Gallery
        {
            Window = window,
            Card = card,
            Progress = progress,
            Check = check,
            Button = button,
        };
    }

    public static TheoryData<float, string> PixelCases
    {
        get
        {
            var data = new TheoryData<float, string>();
            foreach (var scale in new[] { 1.0f, 1.5f })
            foreach (var change in new[] { "fill", "shadow-removed", "progress", "checked", "disabled" })
                data.Add(scale, change);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(PixelCases))]
    public void a13_a_partial_paint_on_the_retained_bitmap_equals_a_whole_render_of_the_changed_tree(float scale, string change)
    {
        int pixels = (int)(200 * scale);
        var gallery = BuildGallery();
        var window = gallery.Window;

        using var retained = D2DOffscreenHarness.CreateStandaloneRenderTarget(pixels);
        retained.RenderTarget.SetDpi(96f * scale, 96f * scale);
        var first = retained.Capture(ctx => window.RenderRegionForTest(ctx, 200, 200, null));

        switch (change)
        {
            case "fill":
                gallery.Card.Fill = new Color(200, 60, 40);
                break;
            case "shadow-removed":
                gallery.Card.Shadow = null;
                break;
            case "progress":
                gallery.Progress.Value = 85;
                break;
            case "checked":
                gallery.Check.IsChecked = true;
                break;
            case "disabled":
                gallery.Button.Enabled = false;
                break;
        }

        var (dirty, whole) = window.TakePendingInvalidation();
        Assert.False(whole, "the change must take the partial path for this test to mean anything");
        Assert.NotNull(dirty);

        var partial = retained.Capture(ctx => window.RenderRegionForTest(ctx, 200, 200, dirty));

        using var reference = D2DOffscreenHarness.CreateStandaloneRenderTarget(pixels);
        reference.RenderTarget.SetDpi(96f * scale, 96f * scale);
        var expected = reference.Capture(ctx => window.RenderRegionForTest(ctx, 200, 200, null));

        Assert.NotEqual(first.Bgra, expected.Bgra);
        Assert.True(
            partial.Bgra.AsSpan().SequenceEqual(expected.Bgra),
            $"first differing pixel: {FirstDifference(partial, expected)}; dirty {dirty}"
        );
    }

    private static string FirstDifference(D2DOffscreenHarness.Surface a, D2DOffscreenHarness.Surface b)
    {
        for (int y = 0; y < a.Size; y++)
        for (int x = 0; x < a.Size; x++)
            if (a.At(x, y) != b.At(x, y))
                return $"({x}, {y}) partial {a.At(x, y)} vs whole {b.At(x, y)}";
        return "none";
    }
}
