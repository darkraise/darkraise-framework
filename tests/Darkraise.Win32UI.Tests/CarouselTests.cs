using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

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
        c.TickForTests(120f); // half of the 240ms default → Easing.Movement is symmetric, so eased 0.5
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

        c.TickForTests(120f); // half of the 240ms default
        Assert.Equal(0.5f, c.Children[1].Opacity, 2);

        c.TickForTests(400f);
        Assert.False(c.IsAnimatingForTests);
        Assert.Equal(1f, c.Children[1].Opacity, 2);
        Assert.False(c.Children[0].Visible);
    }

    // ── CL-18: dot row reserved below the slide viewport ──

    private static Carousel ArrangedCarousel(DotPlacement placement = DotPlacement.Below)
    {
        var c = ThreeSlideCarousel();
        c.DotPlacement = placement;
        c.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(c);
        c.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 100, 50));
        return c;
    }

    // Content area (1,1,98,48). Dot-row reserve = DotSize(6) + 2*SpacingMd(12) = 30, so slides fill
    // (0,0,100,20) and the strip occupies the bottom 30px of the content area (y 19..49), with the
    // 6px-tall glyphs themselves lifted SpacingMd(12) off the control's own bottom edge (y 31..37).
    // Total indicator width = 2*6 + 16 + 2*8 = 44 → dots start at x=28 (active pill 28..44, dots at
    // 52..58, 66..72).

    [Fact]
    public void PerformLayout_ReservesDotRowHeight_SlidesFillRemainder()
    {
        var c = ArrangedCarousel();
        var t = ThemeManager.Current;
        const int dotSize = 6; // containers.md: inactive dot diameter / active pill height
        int reserve = dotSize + 2 * t.SpacingMd;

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

        int viewportBottom = c.Children[0].Y + c.Children[0].Height; // 0 + 20 = 20
        int contentBottom = 1 + 48; // content area (1,1,98,48) — its own bottom edge, not the control's raw Height

        var rounded = ctx.Rects.Where(r => r.Op == "FillRoundedRect").ToList();
        Assert.Equal(3, rounded.Count); // one glyph per dot — no separate scrim pill behind them
        Assert.All(
            rounded,
            r => Assert.True(r.Y >= viewportBottom, $"dot at y={r.Y} overlaps the viewport (bottom {viewportBottom})")
        );
        Assert.All(
            rounded,
            r =>
                Assert.True(
                    r.Y + r.H <= contentBottom - t.SpacingMd,
                    $"dot at y={r.Y} h={r.H} sits flush against the bottom edge (expected SpacingMd({t.SpacingMd}) clearance)"
                )
        );
        Assert.All(rounded, r => Assert.True(r.Color == t.ForegroundSubtle || r.Color == t.Primary.Base));
    }

    [Fact]
    public void DotHitStrip_FullyCoversPaintedDots_AfterBottomGapShift()
    {
        var c = ArrangedCarousel();

        var strip = c.DotHitStripRectForTests;
        var dots = c.DotRectsForTests;

        Assert.NotEmpty(dots);
        Assert.All(
            dots,
            d =>
                Assert.True(
                    d.Y >= strip.Y && d.Y + d.Height <= strip.Y + strip.Height,
                    $"dot y-range [{d.Y},{d.Y + d.Height}] escapes the hit strip [{strip.Y},{strip.Y + strip.Height}]"
                )
        );
    }

    [Fact]
    public void ClickingDot_NavigatesToThatSlide()
    {
        var c = ArrangedCarousel();
        c.OnMouseDown(MouseButton.Left, 69, 34); // third dot centre (glyph y 31..37 after the bottom-gap lift)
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

    // ── T-3.9: opt-in Overlay dot placement ──

    [Fact]
    public void Overlay_SlidesFillFullContentBox_NoReserve()
    {
        var c = ArrangedCarousel(DotPlacement.Overlay);
        // No band is reserved below — the slide fills the whole control height, unlike Below where
        // the dot-row reserve (30) leaves the slide at 50 - 30 = 20.
        Assert.Equal(0, c.Children[0].Y);
        Assert.Equal(50, c.Children[0].Height);
    }

    [Theory]
    [InlineData(DotPlacement.Below)]
    [InlineData(DotPlacement.Overlay)]
    public void DotHitStrip_FullyCoversPaintedDots_InBothPlacements(DotPlacement placement)
    {
        var c = ArrangedCarousel(placement);

        var strip = c.DotHitStripRectForTests;
        var dots = c.DotRectsForTests;

        Assert.NotEmpty(dots);
        Assert.All(
            dots,
            d =>
                Assert.True(
                    d.Y >= strip.Y && d.Y + d.Height <= strip.Y + strip.Height,
                    $"dot y-range [{d.Y},{d.Y + d.Height}] escapes the hit strip [{strip.Y},{strip.Y + strip.Height}]"
                )
        );
    }

    [Fact]
    public void Overlay_PaintsScrimBehindDots_WithOnScrimGlyphs_BelowPaintsNeither()
    {
        var t = ThemeManager.Current;

        var overlay = ArrangedCarousel(DotPlacement.Overlay);
        var octx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(overlay, octx, 100, 50);

        // One rounded scrim plate (the arrows' rest tint) is painted behind the row, before the dots.
        var scrim = octx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color == ThemeTokens.ScrimMediaRest);
        var dots = octx.Rects.Where(r => r.Op == "FillRoundedRect" && r.H == 6).ToList();
        Assert.Equal(3, dots.Count);
        Assert.All(dots, d => Assert.True(d.Sequence > scrim.Sequence, "a dot painted before the scrim plate"));
        Assert.True(scrim.H > 6, "scrim plate should be taller than a 6px dot");
        Assert.True(scrim.X <= dots.Min(d => d.X), "scrim plate should wrap the leftmost dot");

        // Dots use the fixed-white MediaScrimGlyph family, not the theme foreground tokens.
        var onScrimGlyph = new Darkraise.Win32UI.Graphics.Color(255, 255, 255, 230);
        Assert.Contains(dots, d => d.Color == onScrimGlyph); // the settled active pill
        Assert.DoesNotContain(dots, d => d.Color == t.ForegroundSubtle);
        Assert.DoesNotContain(dots, d => d.Color == t.Primary.Base);

        // Below keeps its theme-token dots on the control's own background — no scrim plate at all.
        var below = ArrangedCarousel(DotPlacement.Below);
        var bctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(below, bctx, 100, 50);
        Assert.DoesNotContain(bctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeTokens.ScrimMediaRest);
        Assert.DoesNotContain(bctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == onScrimGlyph);
    }

    // The load-bearing pin: in Overlay the dot strip overlaps a full-bleed slide, so the carousel's
    // claim is the only thing keeping dot clicks from falling through to the slide child beneath.
    [Fact]
    public void Overlay_DotRow_ClaimsHitTest_OverFullBleedSlide()
    {
        var c = ArrangedCarousel(DotPlacement.Overlay);
        var host = new Panel();
        host.IsVisualNode = true;
        host.Add(c);
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 200, 100));

        // The active slide genuinely fills the dot-row band (unlike Below, where it is empty).
        Assert.Equal(50, c.Children[0].Height);

        // Over a painted dot, the carousel wins even though a hit-test-visible slide is underneath.
        Assert.Same(c, Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, 50, 33));
        // Media clear of the dots/arrows still routes to the slide — the claim is scoped, not blanket.
        Assert.IsType<Panel>(Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, 50, 8));
    }

    [Fact]
    public void Overlay_ClickingDot_NavigatesOverMedia()
    {
        var c = ArrangedCarousel(DotPlacement.Overlay);
        c.OnMouseDown(MouseButton.Left, 69, 34); // third dot centre, over the full-bleed slide
        Assert.Equal(2, c.ActiveIndex);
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

    // CL-17 grew up: the pill still never travels between dots, but it now GROWS in place — the
    // outgoing dot narrows pill→circle exactly as the incoming one widens circle→pill, off the same
    // 90ms micro fade that already drives the colour cross-fade. Conservation (out.W + in.W stays
    // DotSize + ActiveDotWidth) is what rules out travel: the row never breathes or re-centres.
    [Fact]
    public void MidTransition_DotWidthTweens_ConservingRowSpan_NeverTravels()
    {
        var c = ArrangedCarousel();
        c.BeginTransitionForTests(1, 1);
        // The Entrance curve (cubic-bezier(0.16,1,0.3,1)) front-loads its motion, so the halfway
        // *time* point already reads ~97% eased — too close to settled to survive integer-pixel
        // rounding. 20ms of the 90ms fade lands mid-curve instead, well inside the (separate) 240ms slide.
        c.TickForTests(20f);

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(c, ctx, 100, 50);

        var dots = ctx.Rects.Where(r => r.Op == "FillRoundedRect" && r.H == 6).OrderBy(r => r.X).ToList();
        Assert.Equal(3, dots.Count);

        var outgoing = dots[0]; // slot 0 — was active, narrowing back to a circle
        var incoming = dots[1]; // slot 1 — target, widening into the pill
        var untouched = dots[2]; // slot 2 — never part of the transition

        const int dotSize = 6; // containers.md: inactive dot diameter / active pill height
        const int activeDotWidth = 16;
        Assert.True(outgoing.W is > dotSize and < activeDotWidth, $"outgoing W={outgoing.W}");
        Assert.True(incoming.W is > dotSize and < activeDotWidth, $"incoming W={incoming.W}");
        // Conservation — what the outgoing dot loses, the incoming dot gains, every tick.
        Assert.Equal(dotSize + activeDotWidth, outgoing.W + incoming.W, 2);
        Assert.Equal(6f, untouched.W);

        // No travel/breathing: the row's overall span matches the settled (fade=1) layout exactly.
        float settledSpan = dots.Max(d => d.X + d.W) - dots.Min(d => d.X);
        var settled = c.DotRectsForTests;
        float expectedSpan = settled.Max(r => r.X + r.Width) - settled.Min(r => r.X);
        Assert.Equal(expectedSpan, settledSpan, 2);
    }

    [Fact]
    public void DotFade_IncomingSlotCrossFadesFromRestToPrimary()
    {
        var c = ArrangedCarousel();
        var t = ThemeManager.Current;

        // The incoming dot's width is also tweening now (T-3.8), so it is not reliably the only
        // 16px rect mid-fade — select by paint order instead: dots paint in slot order 0..count-1,
        // so the incoming dot is the Nth (by Sequence) FillRoundedRect at index c.ActiveIndex.
        RecordingDrawingContext.RecordedRect IncomingDot(RecordingDrawingContext ctx) =>
            ctx.Rects.Where(r => r.Op == "FillRoundedRect" && r.H == 6).OrderBy(r => r.Sequence).ElementAt(c.ActiveIndex);

        c.BeginTransitionForTests(1, 1);
        var startCtx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(c, startCtx, 100, 50);
        var startPill = IncomingDot(startCtx);
        Assert.Equal(t.ForegroundSubtle, startPill.Color); // fade just started — still the rest tint

        c.TickForTests(45f); // half of the 90ms micro fade, independent of the (longer) slide
        var midCtx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(c, midCtx, 100, 50);
        var midPill = IncomingDot(midCtx);
        Assert.NotEqual(t.ForegroundSubtle, midPill.Color);
        Assert.NotEqual(t.Primary.Base, midPill.Color);

        c.TickForTests(1000f); // settle well past both the slide and the dot fade
        var endCtx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(c, endCtx, 100, 50);
        var endPill = IncomingDot(endCtx);
        Assert.Equal(t.Primary.Base, endPill.Color);
    }

    [Fact]
    public void DotFade_CompletesAt90ms_IndependentOfALongerSlide()
    {
        var c = ArrangedCarousel();
        c.TransitionDuration = System.TimeSpan.FromMilliseconds(1000); // much longer than the 90ms dot fade
        var t = ThemeManager.Current;

        c.BeginTransitionForTests(1, 1);
        c.TickForTests(90f); // exactly the dot-fade's own duration

        Assert.True(c.IsAnimatingForTests); // the 1000ms slide is still running

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(c, ctx, 100, 50);
        var pill = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.W == 16);
        Assert.Equal(t.Primary.Base, pill.Color); // the cross-fade already settled, independent of the slide
    }

    [Fact]
    public void ReducedMotion_DotPillJumpsToPrimaryImmediately()
    {
        using var scope = new MotionSettingsScope(false);
        var c = ArrangedCarousel();
        var t = ThemeManager.Current;

        c.BeginTransitionForTests(1, 1); // no tick at all — must already read as fully settled

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(c, ctx, 100, 50);
        // Fixed geometry for the target slot (index 1) at this contentArea is x=42, w=16 — assert the
        // exact rect so this fails against the old travelling-pill geometry, not just any 16px rect.
        var targetPill = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.X == 42 && r.W == 16);
        Assert.Equal(t.Primary.Base, targetPill.Color);

        // The width tween also jumps straight to settled — DotFadeEasedProgress reads 1 immediately
        // under reduced motion, so the outgoing slot (index 0) is already a 6px circle, no half-tween.
        var outgoing = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.X == 28);
        Assert.Equal(6f, outgoing.W);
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
    // (1,1,98,18). Arrows are 28px circles inset 8px horizontally from the viewport's edges,
    // vertically centred within it: left (9,-4)-(37,24), right (63,-4)-(91,24) — taller than the
    // now-shorter viewport, so the circles poke slightly past its top/bottom edges.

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
        c.TickForTests(120f); // half of the default 240ms
        Assert.True(c.IsAnimatingForTests);

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-flight
        c.TickForTests(1f); // TransitionDuration now reads 0 live — one more tick settles fully
        Assert.False(c.IsAnimatingForTests);
        Assert.Equal(0, c.Children[1].X);
    }

    // ── §7 slide tempo rider (Task 5.6, M-30): TransitionDuration's 350ms default was off the §7
    // duration scale; it now lives to the expressive token via the 5.2a nullable-backing idiom. ──

    [Fact]
    public void TransitionDuration_DefaultsToMotionExpressiveToken()
    {
        var c = new Carousel();
        Assert.Equal(System.TimeSpan.FromMilliseconds(240), c.TransitionDuration);
    }

    [Fact]
    public void TransitionDuration_ExplicitSet_Wins()
    {
        var c = new Carousel { TransitionDuration = System.TimeSpan.FromMilliseconds(500) };
        Assert.Equal(System.TimeSpan.FromMilliseconds(500), c.TransitionDuration);
    }

    [Fact]
    public void Slide_UsesMovementEasing_NotSmoothstep()
    {
        var c = ThreeSlideCarousel(100, 50);
        c.BeginTransitionForTests(target: 1, direction: 1);
        c.TickForTests(60f); // a quarter of the 240ms default — smoothstep and Movement diverge here

        float progress = 60f / 240f;
        float expectedEase = Darkraise.Win32UI.Graphics.Easing.Movement(progress);
        int expectedX = (int)(1 * (1f - expectedEase) * 100);

        Assert.Equal(expectedX, c.Children[1].X);
    }
}
