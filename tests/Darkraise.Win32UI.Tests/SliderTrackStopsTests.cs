using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class SliderTrackStopsTests
{
    private static readonly Rectangle Area = new(0, 0, 220, 32);

    private static readonly GradientStop[] Temperature =
    [
        new(0f, new Color(0x3B, 0x82, 0xF6)),
        new(0.5f, new Color(0xE5, 0xE5, 0xE5)),
        new(1f, new Color(0xF5, 0x9E, 0x0B)),
    ];

    public SliderTrackStopsTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Paint(Slider slider, Rectangle area)
    {
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, area);
        return ctx;
    }

    [Fact]
    public void WithStops_TheTrackIsOneGradientThroughThem_AndThereIsNoRailOrAccentFill()
    {
        var accent = ThemeManager.Current.Primary.Base;
        var slider = new Slider
        {
            Min = -100,
            Max = 100,
            Value = 40,
            FillOrigin = 0,
            TrackStops = Temperature,
        };

        var ctx = Paint(slider, Area);

        var track = Assert.Single(ctx.Gradients);
        Assert.Equal(Temperature, track.Gradient.Stops.ToArray());
        Assert.Equal((0f, 0.5f), track.Gradient.Start);
        Assert.Equal((1f, 0.5f), track.Gradient.End);
        Assert.Equal(4f, track.H);
        Assert.DoesNotContain(
            ctx.Rects,
            r => r.Op is "FillRoundedRectSides" or "FillRoundedRectTopBottom" or "FillRectangle" && r.Color == accent
        );
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.H == 4f);
    }

    [Fact]
    public void WithoutStops_NoGradientIsPainted_AndTheAccentFillStays()
    {
        var accent = ThemeManager.Current.Primary.Base;

        var ctx = Paint(new Slider { Value = 40 }, Area);

        Assert.Empty(ctx.Gradients);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectSides" && r.Color == accent);
    }

    [Fact]
    public void AVerticalTrackRunsItsGradientFromMinAtTheBottomToMaxAtTheTop()
    {
        var slider = new Slider { Orientation = Orientation.Vertical, TrackStops = Temperature };

        var ctx = Paint(slider, new Rectangle(0, 0, 32, 220));

        var track = Assert.Single(ctx.Gradients);
        Assert.Equal((0.5f, 1f), track.Gradient.Start);
        Assert.Equal((0.5f, 0f), track.Gradient.End);
        Assert.Equal(4f, track.W);
    }

    [Theory]
    [InlineData(Orientation.Horizontal)]
    [InlineData(Orientation.Vertical)]
    public void AStopsTrackIsRingedByAOnePixelBorderSubtleHairline_JustOutsideIt(Orientation orientation)
    {
        var slider = new Slider { Orientation = orientation, TrackStops = Temperature };
        var area = orientation == Orientation.Horizontal ? Area : new Rectangle(0, 0, 32, 220);

        var ctx = Paint(slider, area);

        var track = Assert.Single(ctx.Gradients);
        var ring = Assert.Single(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == ThemeManager.Current.BorderSubtle);
        Assert.Equal(1f, ring.Thickness);
        Assert.Equal(track.X - 1f, ring.X);
        Assert.Equal(track.Y - 1f, ring.Y);
        Assert.Equal(track.W + 2f, ring.W);
        Assert.Equal(track.H + 2f, ring.H);
        Assert.Equal(3f, ring.Radius); // the 4 px track's 2 px pill radius, one pixel further out
        Assert.True(ring.Sequence > track.Sequence, "the ring is drawn over the gradient's edge");
    }

    [Fact]
    public void APlainTrackHasNoHairline()
    {
        var ctx = Paint(new Slider { Value = 40 }, Area);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == ThemeManager.Current.BorderSubtle);
    }

    [Fact]
    public void TheOriginNotchMarksTheOrigin_OnePixelWideAndTenTall()
    {
        var slider = new Slider
        {
            Min = -100,
            Max = 100,
            Value = 40,
            FillOrigin = -50,
            ShowOriginNotch = true,
            TrackStops = Temperature,
        };

        var ctx = Paint(slider, Area);

        var track = Assert.Single(ctx.Gradients);
        var notch = Assert.Single(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.BorderHover);
        Assert.Equal(1f, notch.W);
        Assert.Equal(10f, notch.H);
        Assert.Equal(MathF.Round(track.X + track.W * 0.25f), notch.X);
        Assert.Equal(11f, notch.Y); // (32 - 10) / 2
    }

    [Fact]
    public void TheNotchAlsoMarksAPlainTrack()
    {
        var slider = new Slider
        {
            Min = -100,
            Max = 100,
            Value = 40,
            FillOrigin = 0,
            ShowOriginNotch = true,
        };

        var ctx = Paint(slider, Area);

        Assert.Single(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.BorderHover);
    }

    [Fact]
    public void AVerticalNotchIsTenWideAndOnePixelTall()
    {
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = -100,
            Max = 100,
            FillOrigin = -50,
            ShowOriginNotch = true,
            TrackStops = Temperature,
        };

        var ctx = Paint(slider, new Rectangle(0, 0, 32, 220));

        var track = Assert.Single(ctx.Gradients);
        var notch = Assert.Single(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.BorderHover);
        Assert.Equal(10f, notch.W);
        Assert.Equal(1f, notch.H);
        Assert.Equal(11f, notch.X);
        // -50 is a quarter of the way up from Min, so three quarters of the way down from the track's top.
        Assert.Equal(MathF.Round(track.Y + track.H * 0.75f), notch.Y);
    }

    [Fact]
    public void ThereIsNoNotch_WithoutTheFlag_OrWithoutAnOrigin()
    {
        var hover = ThemeManager.Current.BorderHover;

        var off = Paint(
            new Slider
            {
                Min = -100,
                Max = 100,
                FillOrigin = 0,
                TrackStops = Temperature,
            },
            Area
        );
        var noOrigin = Paint(
            new Slider
            {
                Min = -100,
                Max = 100,
                ShowOriginNotch = true,
                TrackStops = Temperature,
            },
            Area
        );

        Assert.DoesNotContain(off.Rects, r => r.Op == "FillRectangle" && r.Color == hover);
        Assert.DoesNotContain(noOrigin.Rects, r => r.Op == "FillRectangle" && r.Color == hover);
    }
}
