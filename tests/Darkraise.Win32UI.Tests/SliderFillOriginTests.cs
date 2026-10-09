using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class SliderFillOriginTests
{
    public SliderFillOriginTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext.RecordedRect Fill(Slider slider, Rectangle area)
    {
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, area);
        var accent = ThemeManager.Current.Primary.Base;
        return Assert.Single(
            ctx.Rects,
            r => (r.Op is "FillRoundedRectSides" or "FillRoundedRectTopBottom" or "FillRectangle") && r.Color == accent
        );
    }

    [Fact]
    public void WithoutAnOriginTheFillStillStartsAtMin()
    {
        var slider = new Slider
        {
            Min = -100,
            Max = 100,
            Value = 50,
        };
        var fill = Fill(slider, new Rectangle(0, 0, 220, 32));
        var noFill = Fill(
            new Slider
            {
                Min = -100,
                Max = 100,
                Value = 50,
                FillOrigin = null,
            },
            new Rectangle(0, 0, 220, 32)
        );
        Assert.Equal(noFill.X, fill.X);
        Assert.True(fill.W > 100); // from the left end to three quarters
    }

    [Fact]
    public void AValueAboveTheOriginFillsFromTheOriginRightwards()
    {
        var slider = new Slider
        {
            Min = -100,
            Max = 100,
            Value = 50,
            FillOrigin = 0,
        };
        var fill = Fill(slider, new Rectangle(0, 0, 220, 32));
        var whole = Fill(
            new Slider
            {
                Min = -100,
                Max = 100,
                Value = 100,
            },
            new Rectangle(0, 0, 220, 32)
        );
        float trackLeft = whole.X,
            trackWidth = whole.W;
        Assert.Equal(trackLeft + trackWidth / 2f, fill.X, 2);
        Assert.Equal(trackWidth / 4f, fill.W, 2);
    }

    [Fact]
    public void AValueBelowTheOriginFillsFromTheThumbToTheOrigin()
    {
        var slider = new Slider
        {
            Min = -100,
            Max = 100,
            Value = -50,
            FillOrigin = 0,
        };
        var fill = Fill(slider, new Rectangle(0, 0, 220, 32));
        var whole = Fill(
            new Slider
            {
                Min = -100,
                Max = 100,
                Value = 100,
            },
            new Rectangle(0, 0, 220, 32)
        );
        Assert.Equal(whole.X + whole.W / 4f, fill.X, 2);
        Assert.Equal(whole.W / 4f, fill.W, 2);
    }

    [Fact]
    public void AtTheOriginNothingIsFilled()
    {
        var ctx = new RecordingDrawingContext();
        new Slider
        {
            Min = -100,
            Max = 100,
            Value = 0,
            FillOrigin = 0,
        }.PaintContentForTest(ctx, new Rectangle(0, 0, 220, 32));
        var accent = ThemeManager.Current.Primary.Base;
        Assert.DoesNotContain(
            ctx.Rects,
            r => r.Op is "FillRoundedRectSides" or "FillRectangle" && r.Color == accent && r.W > 0.5f
        );
    }

    [Fact]
    public void VerticalFillsBetweenOriginAndThumb()
    {
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = -100,
            Max = 100,
            Value = 50,
            FillOrigin = 0,
        };
        var fill = Fill(slider, new Rectangle(0, 0, 32, 220));
        var whole = Fill(
            new Slider
            {
                Orientation = Orientation.Vertical,
                Min = -100,
                Max = 100,
                Value = 100,
            },
            new Rectangle(0, 0, 32, 220)
        );
        float trackBottom = whole.Y + whole.H;
        Assert.Equal(trackBottom - whole.H / 2f, fill.Y + fill.H, 2);
        Assert.Equal(whole.H / 4f, fill.H, 2);
    }

    [Fact]
    public void AnOriginOutsideTheRangeIsClampedIntoIt()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            FillOrigin = -40,
        };
        var fill = Fill(slider, new Rectangle(0, 0, 220, 32));
        var fromMin = Fill(
            new Slider
            {
                Min = 0,
                Max = 100,
                Value = 50,
            },
            new Rectangle(0, 0, 220, 32)
        );
        Assert.Equal(fromMin.X, fill.X, 2);
        Assert.Equal(fromMin.W, fill.W, 2);
    }

    [Fact]
    public void StepDotsTakeTheFillColourOnlyBetweenOriginAndThumb()
    {
        var ctx = new RecordingDrawingContext();
        new Slider
        {
            Min = -100,
            Max = 100,
            Step = 50,
            Value = 50,
            FillOrigin = 0,
            ShowStepDots = true,
        }.PaintContentForTest(ctx, new Rectangle(0, 0, 220, 32));
        var dots = ctx.Rects.Where(r => r.Op == "FillEllipse" && r.W < 8).OrderBy(r => r.X).ToList();
        Assert.Equal(3, dots.Count);
        Assert.Equal(ThemeManager.Current.ForegroundMuted, dots[0].Color);
        Assert.Equal(ThemeManager.Current.Primary.Foreground, dots[1].Color);
        Assert.Equal(ThemeManager.Current.Primary.Foreground, dots[2].Color);
    }
}
