namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CircularProgressBarTests
{
    public CircularProgressBarTests() => ThemeManager.Initialize();

    [Fact]
    public void Value_ClampsToRange()
    {
        var c = new CircularProgressBar { Min = 0, Max = 100 };
        c.Value = 150;
        Assert.Equal(100, c.Value);
        c.Value = -20;
        Assert.Equal(0, c.Value);
    }

    [Fact]
    public void Measure_UsesSizePresetDiameter_WhenNoExplicitSize()
    {
        var md = new CircularProgressBar { Size = CircularProgressBar.CircularProgressSize.Md };
        Assert.Equal(48, md.MeasureOverride(new Size(1000, 1000)).Width);

        var lg = new CircularProgressBar { Size = CircularProgressBar.CircularProgressSize.Lg };
        Assert.Equal(64, lg.MeasureOverride(new Size(1000, 1000)).Height);
    }

    [Fact]
    public void Measure_HonorsExplicitSize()
    {
        var c = new CircularProgressBar { Width = 120, Height = 120 };
        var s = c.MeasureOverride(new Size(1000, 1000));
        Assert.Equal(120, s.Width);
        Assert.Equal(120, s.Height);
    }

    private static List<RecordingDrawingContext.RecordedRect> Strokes(CircularProgressBar c, int box = 64)
    {
        var ctx = new RecordingDrawingContext();
        c.PaintContentForTest(ctx, new Rectangle(0, 0, box, box));
        return ctx.Rects.Where(r => r.Op == "StrokePath").ToList();
    }

    [Fact]
    public void Determinate_PaintsTrackAndProgressArcs_DistinguishedByColor()
    {
        var c = new CircularProgressBar
        {
            Width = 64,
            Height = 64,
            Value = 50,
            Variant = SemanticVariant.Success,
        };

        var strokes = Strokes(c);

        // SF-19: the track is Surface3 (status.md: "a ring floats on the card, so it needs the
        // visible step") — Surface2 vanished inside popovers/menus in dark mode.
        Assert.Contains(strokes, s => s.Color.Equals(ThemeManager.Current.Surface3)); // track
        Assert.Contains(strokes, s => s.Color.Equals(ThemeManager.Current.Success.Base)); // progress
    }

    [Fact]
    public void Determinate_DefaultVariant_UsesPrimaryForProgress()
    {
        var c = new CircularProgressBar
        {
            Width = 64,
            Height = 64,
            Value = 50,
        };
        Assert.Contains(Strokes(c), s => s.Color.Equals(ThemeManager.Current.Primary.Base));
    }

    [Fact]
    public void ProgressSweep_GrowsWithValue_FromZeroToTotal()
    {
        var c = new CircularProgressBar { Min = 0, Max = 100 };

        c.Value = 0;
        Assert.Equal(0f, c.ProgressSweepDegreesForTest, 2);
        c.Value = 50;
        Assert.Equal(180f, c.ProgressSweepDegreesForTest, 1);
        c.Value = 100;
        Assert.Equal(c.TotalSweepDegreesForTest, c.ProgressSweepDegreesForTest, 2);
    }

    [Fact]
    public void TotalSweep_Is360ForRing_270ForGauge()
    {
        Assert.Equal(
            360f,
            new CircularProgressBar { Shape = CircularProgressBar.CircularProgressShape.Ring }.TotalSweepDegreesForTest,
            2
        );
        Assert.Equal(
            270f,
            new CircularProgressBar { Shape = CircularProgressBar.CircularProgressShape.Gauge }.TotalSweepDegreesForTest,
            2
        );
    }

    private static RecordingDrawingContext PaintToCtx(CircularProgressBar c, int box = 64)
    {
        var ctx = new RecordingDrawingContext();
        c.PaintContentForTest(ctx, new Rectangle(0, 0, box, box));
        return ctx;
    }

    [Fact]
    public void Label_ShowsAutoPercent_ByDefault()
    {
        var c = new CircularProgressBar
        {
            Width = 64,
            Height = 64,
            Value = 75,
        };
        Assert.Contains(PaintToCtx(c).Texts, t => t.Text == "75%");
    }

    [Fact]
    public void Label_ShowsCustomText_WhenLabelSet()
    {
        var c = new CircularProgressBar
        {
            Width = 64,
            Height = 64,
            Min = 0,
            Max = 5,
            Value = 3,
            Label = "3/5",
        };
        var texts = PaintToCtx(c).Texts;
        Assert.Contains(texts, t => t.Text == "3/5");
        Assert.DoesNotContain(texts, t => t.Text.Contains('%'));
    }

    [Fact]
    public void Label_Hidden_WhenShowLabelFalse()
    {
        var c = new CircularProgressBar
        {
            Width = 64,
            Height = 64,
            Value = 62,
            ShowLabel = false,
        };
        Assert.Empty(PaintToCtx(c).Texts);
    }

    [Fact]
    public void Label_ShowsCheckmark_AtMax_InsteadOfPercent()
    {
        var c = new CircularProgressBar
        {
            Width = 64,
            Height = 64,
            Value = 100,
            CheckmarkOnComplete = true,
        };
        var ctx = PaintToCtx(c);
        Assert.DoesNotContain(ctx.Texts, t => t.Text.Contains("100"));
        Assert.True(ctx.Rects.Count(r => r.Op == "DrawLine") >= 2, "check glyph should draw two line segments");
    }

    [Fact]
    public void Indeterminate_IsFrameTickable_AndSpinAdvances()
    {
        var c = new CircularProgressBar { IsIndeterminate = true };
        Assert.IsAssignableFrom<IFrameTickable>(c);

        Assert.Equal(0f, c.SpinDegreesForTest, 2);
        for (int i = 0; i < 10; i++)
            ((IFrameTickable)c).OnFrameTick(16f);
        Assert.True(c.SpinDegreesForTest > 0f, "spin should advance after ticks");
    }

    [Fact]
    public void ValueTween_EasesTowardTarget_ThenSettles()
    {
        var c = new CircularProgressBar
        {
            Min = 0,
            Max = 100,
            Value = 0,
        };
        c.AnimateToForTest(100);

        ((IFrameTickable)c).OnFrameTick(16f);
        Assert.True(c.DrawnFractionForTest > 0f && c.DrawnFractionForTest < 1f, "should ease, not snap");

        for (int i = 0; i < 60; i++)
            ((IFrameTickable)c).OnFrameTick(16f);
        Assert.Equal(1f, c.DrawnFractionForTest, 3);
    }

    // ── Reduced motion (Task 5.3, M-27): the determinate value tween (TweenMs) snaps; the
    // indeterminate spin (SpinPeriodMs) is the sanctioned progress-indicator exception and never does ──

    [Fact]
    public void ValueTween_SnapsInOneTick_WhenAnimationsAreDisabled()
    {
        using var scope = new MotionSettingsScope(false);
        var c = new CircularProgressBar
        {
            Min = 0,
            Max = 100,
            Value = 0,
        };
        c.AnimateToForTest(100);

        ((IFrameTickable)c).OnFrameTick(16f);
        Assert.Equal(1f, c.DrawnFractionForTest, 3);
    }

    [Fact]
    public void IndeterminateSpin_StillAdvances_WhenAnimationsAreDisabled()
    {
        using var scope = new MotionSettingsScope(false);
        var c = new CircularProgressBar { IsIndeterminate = true };

        Assert.Equal(0f, c.SpinDegreesForTest, 2);
        for (int i = 0; i < 10; i++)
            ((IFrameTickable)c).OnFrameTick(16f);
        Assert.True(c.SpinDegreesForTest > 0f, "the indeterminate spin never freezes under reduced motion");
    }

    [Fact]
    public void Builder_SetsProperties()
    {
        var c = Darkraise
            .Win32UI.Builder.View.CircularProgressBar()
            .Range(0, 200)
            .Value(120)
            .Variant(SemanticVariant.Warning)
            .Shape(CircularProgressBar.CircularProgressShape.Gauge)
            .Size(CircularProgressBar.CircularProgressSize.Lg)
            .Build();

        Assert.Equal(120, c.Value);
        Assert.Equal(200, c.Max);
        Assert.Equal(SemanticVariant.Warning, c.Variant);
        Assert.Equal(CircularProgressBar.CircularProgressShape.Gauge, c.Shape);
        Assert.Equal(CircularProgressBar.CircularProgressSize.Lg, c.Size);
    }
}
