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
}
