using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class CarouselTests
{
    public CarouselTests() => ThemeManager.Initialize();

    private static Carousel ThreeSlideCarousel(int w = 100, int h = 50)
    {
        var c = new Carousel { Width = w, Height = h };
        c.Add(new Panel());
        c.Add(new Panel());
        c.Add(new Panel());
        return c;
    }

    // ── Radius respects the theme manager ──

    [Fact]
    public void Radius_DefaultsToThemeLgToken()
    {
        var c = new Carousel();
        var r = c.CurrentBoxStyle.Radius;
        Assert.True(r.HasRounding);
        Assert.Equal(ThemeManager.Current.RadiusLg, (int)r.TopLeft);
    }

    [Fact]
    public void Rounded_None_RemovesRounding()
    {
        var c = new Carousel { Rounded = Carousel.CarouselRounded.None };
        Assert.False(c.CurrentBoxStyle.Radius.HasRounding);
    }

    [Fact]
    public void Rounded_Sm_UsesThemeSmToken()
    {
        var c = new Carousel { Rounded = Carousel.CarouselRounded.Sm };
        Assert.Equal(ThemeManager.Current.RadiusSm, (int)c.CurrentBoxStyle.Radius.TopLeft);
    }

    [Fact]
    public void Radius_TracksThemeRadiusAxis()
    {
        // ComputeBoxStyle resolves the corner radius from live theme tokens, so flipping
        // the global radius axis reshapes the carousel (a fresh instance per axis avoids
        // the per-instance box-style cache, which a live app refreshes via OnThemeChanged).
        try
        {
            ThemeManager.SetRadius(Radius.Sharp);
            Assert.Equal(ThemeManager.Current.RadiusLg, (int)new Carousel().CurrentBoxStyle.Radius.TopLeft);

            ThemeManager.SetRadius(Radius.Pill);
            Assert.Equal(ThemeManager.Current.RadiusLg, (int)new Carousel().CurrentBoxStyle.Radius.TopLeft);
        }
        finally
        {
            ThemeManager.SetRadius(Radius.Rounded); // restore default for sibling tests
        }
    }

    [Fact]
    public void StillClipsChildren()
    {
        Assert.True(new Carousel().CurrentBoxStyle.ClipChildren);
    }

    // ── Navigation (no live window → snaps) ──

    [Fact]
    public void Next_WrapsAndShowsOnlyActiveSlide()
    {
        var c = ThreeSlideCarousel();
        c.ActiveIndex = 2;
        c.Next(); // 2 -> 0 (wrap)
        Assert.Equal(0, c.ActiveIndex);
        Assert.True(c.Children[0].Visible);
        Assert.False(c.Children[1].Visible);
        Assert.False(c.Children[2].Visible);
    }

    [Fact]
    public void Prev_WrapsBackward()
    {
        var c = ThreeSlideCarousel();
        c.ActiveIndex = 0;
        c.Prev(); // 0 -> 2
        Assert.Equal(2, c.ActiveIndex);
        Assert.True(c.Children[2].Visible);
        Assert.False(c.Children[0].Visible);
    }

    // ── Slide transition ──

    [Fact]
    public void Slide_PlacesIncomingOffscreenAtStart()
    {
        var c = ThreeSlideCarousel(100, 50);
        c.BeginTransitionForTests(target: 1, direction: 1); // forward
        Assert.True(c.IsAnimatingForTests);
        Assert.True(c.Children[0].Visible);
        Assert.True(c.Children[1].Visible);
        Assert.Equal(100, c.Children[1].X); // incoming starts one viewport to the right
        Assert.Equal(0, c.Children[0].X); // outgoing starts at rest
    }

    [Fact]
    public void Slide_MidProgress_OffsetsBothSlides()
    {
        var c = ThreeSlideCarousel(100, 50);
        c.BeginTransitionForTests(target: 1, direction: 1);
        c.TickForTests(175f); // half of 350ms → eased 0.5
        Assert.True(c.IsAnimatingForTests);
        Assert.Equal(50, c.Children[1].X); // incoming: dir*(1-0.5)*100
        Assert.Equal(-50, c.Children[0].X); // outgoing: -dir*0.5*100
    }

    [Fact]
    public void Slide_SettlesAndHidesOutgoing()
    {
        var c = ThreeSlideCarousel(100, 50);
        c.BeginTransitionForTests(target: 1, direction: 1);
        c.TickForTests(400f); // past duration
        Assert.False(c.IsAnimatingForTests);
        Assert.Equal(-1, c.PreviousIndexForTests);
        Assert.True(c.Children[1].Visible);
        Assert.Equal(0, c.Children[1].X);
        Assert.False(c.Children[0].Visible);
        Assert.Equal(0, c.Children[0].X);
    }

    [Fact]
    public void Slide_BackwardDirection_EntersFromLeft()
    {
        var c = ThreeSlideCarousel(100, 50);
        c.ActiveIndex = 1;
        c.BeginTransitionForTests(target: 0, direction: -1); // backward
        Assert.Equal(-100, c.Children[0].X); // incoming enters from the left
        Assert.Equal(0, c.Children[1].X);
    }

    // ── Fade transition ──

    [Fact]
    public void Fade_AnimatesOpacityAndSettles()
    {
        var c = new Carousel
        {
            Width = 100,
            Height = 50,
            Transition = Carousel.CarouselTransition.Fade,
        };
        c.Add(new Panel());
        c.Add(new Panel());

        c.BeginTransitionForTests(target: 1, direction: 1);
        Assert.Equal(0f, c.Children[1].Opacity, 2); // incoming starts transparent
        Assert.Equal(1f, c.Children[0].Opacity, 2);
        // No horizontal travel for a fade.
        Assert.Equal(0, c.Children[1].X);

        c.TickForTests(175f);
        Assert.Equal(0.5f, c.Children[1].Opacity, 2);

        c.TickForTests(400f);
        Assert.False(c.IsAnimatingForTests);
        Assert.Equal(1f, c.Children[1].Opacity, 2);
        Assert.False(c.Children[0].Visible);
    }

    // ── CL-18: dot row reserved below the slide viewport ──

    private static Carousel ArrangedCarousel()
    {
        var c = ThreeSlideCarousel();
        c.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(c);
        c.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 100, 50));
        return c;
    }

    // Content area (1,1,98,48). Dot-row reserve = DotSize(6) + SpacingMd(12) = 18, so slides fill
    // (0,0,100,32) and the strip occupies the bottom 18px of the content area (y 31..49), flush
    // with the control's own bottom edge (y 43..49 for the 6px-tall glyphs themselves).
    // Total indicator width = 2*6 + 16 + 2*8 = 44 → dots start at x=28 (active pill 28..44, dots at
    // 52..58, 66..72).

    [Fact]
    public void PerformLayout_ReservesDotRowHeight_SlidesFillRemainder()
    {
        var c = ArrangedCarousel();
        var t = ThemeManager.Current;
        const int dotSize = 6; // containers.md: inactive dot diameter / active pill height
        int reserve = dotSize + t.SpacingMd;

        Assert.Equal(0, c.Children[0].Y);
        Assert.Equal(50 - reserve, c.Children[0].Height);
    }

    [Fact]
    public void SingleSlide_NoDotRow_ViewportFillsFullHeight()
    {
        var c = new Carousel { Width = 100, Height = 50 };
        c.Add(new Panel());
        c.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(c);
        c.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 100, 50));

        Assert.Equal(50, c.Children[0].Height); // nothing to reserve for — no dot row with one slide
    }

    [Fact]
    public void Dots_SitBelowSlideViewport_WithTokenColors_NoScrimPill()
    {
        var c = ArrangedCarousel();
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(c, ctx, 100, 50);
        var t = ThemeManager.Current;

        int viewportBottom = c.Children[0].Y + c.Children[0].Height; // 0 + 32 = 32

        var rounded = ctx.Rects.Where(r => r.Op == "FillRoundedRect").ToList();
        Assert.Equal(3, rounded.Count); // one glyph per dot — no separate scrim pill behind them
        Assert.All(
            rounded,
            r => Assert.True(r.Y >= viewportBottom, $"dot at y={r.Y} overlaps the viewport (bottom {viewportBottom})")
        );
        Assert.All(rounded, r => Assert.True(r.Color == t.ForegroundSubtle || r.Color == t.Primary.Base));
    }

    [Fact]
    public void ClickingDot_NavigatesToThatSlide()
    {
        var c = ArrangedCarousel();
        c.OnMouseDown(MouseButton.Left, 69, 46); // third dot centre
        Assert.Equal(2, c.ActiveIndex);
        Assert.True(c.Children[2].Visible);
        Assert.False(c.Children[0].Visible);
    }

    [Fact]
    public void ClickingOutsideDots_DoesNotNavigate()
    {
        var c = ArrangedCarousel();
        c.OnMouseDown(MouseButton.Left, 50, 12); // between the arrows, above the strip
        Assert.Equal(0, c.ActiveIndex);
    }

    [Fact]
    public void IndicatorStrip_ClaimsHitTest_SlideBodyDoesNot()
    {
        var c = ArrangedCarousel();
        var host = new Panel();
        host.IsVisualNode = true;
        host.Add(c);
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 200, 100));

        Assert.Same(c, Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, 50, 33)); // over the strip
        Assert.IsType<Panel>(Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, 50, 5)); // slide body, clear of all overlays wins elsewhere
    }

    [Fact]
    public void ActiveIndicator_RendersAsWidePill()
    {
        var c = ArrangedCarousel();
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(c, ctx, 100, 50);

        var dots = ctx.Rects.Where(r => r.Op == "FillRoundedRect" && r.H == 6).ToList();
        Assert.Equal(3, dots.Count);
        Assert.Single(dots, d => d.W == 16 && d.Color == ThemeManager.Current.Primary.Base);
        Assert.Equal(2, dots.Count(d => d.W == 6));
    }

    [Fact]
    public void MidTransition_PillWidthMigratesBetweenDots()
    {
        var c = ArrangedCarousel();
        c.BeginTransitionForTests(1, 1);
        c.TickForTests(175); // half of the 350ms default → eased progress 0.5

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(c, ctx, 100, 50);

        var dots = ctx.Rects.Where(r => r.Op == "FillRoundedRect" && r.H == 6).ToList();
        Assert.Equal(3, dots.Count);
        Assert.Equal(2, dots.Count(d => d.W == 11)); // outgoing shrinks while incoming grows
        Assert.Single(dots, d => d.W == 6);
    }

    [Fact]
    public void HoveredDot_BrightensAndShowsHandCursor()
    {
        var c = ArrangedCarousel();
        c.OnMouseMove(70, 33); // third (inactive) dot — forgiving strip covers the whole reserve
        Assert.Equal(CursorType.Hand, c.Cursor);

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(c, ctx, 100, 50);
        Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.H == 6 && r.Color == ThemeManager.Current.ForegroundMuted);

        c.OnMouseMove(50, 10); // slide body
        Assert.Equal(CursorType.Arrow, c.Cursor);
    }

    // ── Loop option ──

    [Fact]
    public void Loop_DefaultsTrue()
    {
        Assert.True(new Carousel().Loop);
    }

    [Fact]
    public void LoopDisabled_NextStopsAtLastSlide()
    {
        var c = ThreeSlideCarousel();
        c.Loop = false;
        c.Next();
        c.Next();
        Assert.Equal(2, c.ActiveIndex);
        c.Next(); // clamped — no wrap to 0
        Assert.Equal(2, c.ActiveIndex);
    }

    [Fact]
    public void LoopDisabled_PrevStopsAtFirstSlide()
    {
        var c = ThreeSlideCarousel();
        c.Loop = false;
        c.Prev(); // clamped — no wrap to the last slide
        Assert.Equal(0, c.ActiveIndex);
    }

    [Fact]
    public void LoopEnabled_StillWraps()
    {
        var c = ThreeSlideCarousel();
        c.Prev();
        Assert.Equal(2, c.ActiveIndex);
    }

    [Fact]
    public void ActiveIndexChanged_FiresOnNavigation_NotOnClampedNoOp()
    {
        var c = ThreeSlideCarousel();
        c.Loop = false;
        var seen = new List<int>();
        c.ActiveIndexChanged += seen.Add;

        c.Next();
        c.Next();
        c.Next(); // clamped, must not fire
        c.ActiveIndex = 2; // same value, must not fire

        Assert.Equal(new[] { 1, 2 }, seen);
    }

    // ── Edge arrow buttons ──

    // Content area (1,1,98,48); the viewport (content area minus the dot-row reserve) is
    // (1,1,98,30). Arrows are 28px circles inset 8px from the viewport's edges, vertically centred
    // within it: left (9,2)-(37,30), right (63,2)-(91,30).

    [Fact]
    public void RightArrow_Click_NavigatesForward()
    {
        var c = ArrangedCarousel();
        c.OnMouseDown(MouseButton.Left, 77, 15); // right arrow, clear of the dot strip
        Assert.Equal(1, c.ActiveIndex);
    }

    [Fact]
    public void LeftArrow_Click_NavigatesBackward_RespectsLoop()
    {
        var c = ArrangedCarousel();
        c.Loop = false;
        c.OnMouseDown(MouseButton.Left, 23, 15); // left arrow at first slide — clamped
        Assert.Equal(0, c.ActiveIndex);

        c.Loop = true;
        c.OnMouseDown(MouseButton.Left, 23, 15); // wraps backward
        Assert.Equal(2, c.ActiveIndex);
    }

    [Fact]
    public void ArrowRects_ClaimHitTest()
    {
        var c = ArrangedCarousel();
        var host = new Panel();
        host.IsVisualNode = true;
        host.Add(c);
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 200, 100));

        Assert.Same(c, Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, 23, 15)); // left arrow
        Assert.Same(c, Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, 77, 15)); // right arrow
        Assert.IsType<Panel>(Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, 50, 5)); // slide body, clear of all overlays
    }

    [Fact]
    public void Arrows_RenderAsCircles_HiddenWhenDisabledByProperty()
    {
        var c = ArrangedCarousel();
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(c, ctx, 100, 50);
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "FillEllipse" && r.W == 28 && r.H == 28));

        c.ShowArrows = false;
        var ctx2 = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(c, ctx2, 100, 50);
        Assert.DoesNotContain(ctx2.Rects, r => r.Op == "FillEllipse");
    }

    [Fact]
    public void HoveredArrow_ShowsHandCursor_DisabledEndDoesNot()
    {
        var c = ArrangedCarousel();
        c.OnMouseMove(77, 15);
        Assert.Equal(CursorType.Hand, c.Cursor);

        c.Loop = false;
        c.OnMouseMove(23, 15); // left arrow disabled at the first slide
        Assert.Equal(CursorType.Arrow, c.Cursor);
    }

    // ── Reduced motion (Task 5.3, M-27): TransitionDuration's read point clamps via MotionSettings ──

    [Fact]
    public void TickForTests_SlidingMidFlight_SettlesOneTickAfterAnimationsAreDisabled()
    {
        var c = ThreeSlideCarousel(100, 50);
        c.BeginTransitionForTests(target: 1, direction: 1);
        c.TickForTests(175f); // half of the default 350ms
        Assert.True(c.IsAnimatingForTests);

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-flight
        c.TickForTests(1f); // TransitionDuration now reads 0 live — one more tick settles fully
        Assert.False(c.IsAnimatingForTests);
        Assert.Equal(0, c.Children[1].X);
    }
}
