namespace Darkraise.Win32UI.Tests;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class RangeSliderTests
{
    public RangeSliderTests() => ThemeManager.Initialize();

    private static RangeSlider Arranged(double low = 20, double high = 80, double minGap = 0)
    {
        var slider = new RangeSlider
        {
            Min = 0,
            Max = 100,
            Step = 1,
            Low = low,
            High = high,
            MinGap = minGap,
        };
        slider.ArrangeOverride(new Rectangle(0, 0, 216, 32));
        return slider;
    }

    [Fact]
    public void MinAndMaxOutsideTheDefaultsDoNotThrow()
    {
        var a = new RangeSlider { Min = 200, Max = 300 };
        Assert.InRange(a.Low, 200, 300);
        Assert.InRange(a.High, 200, 300);

        var b = new RangeSlider { Max = -10 };
        Assert.Equal(0, b.Low);
        Assert.Equal(0, b.High);
    }

    [Fact]
    public void SettingHighWhenMaxIsBelowMinKeepsItAtLow()
    {
        var slider = new RangeSlider { Max = -10, High = -10 };

        Assert.Equal(0, slider.Low);
        Assert.Equal(0, slider.High);
    }

    [Fact]
    public void ReleasingAnotherButtonDoesNotEndALeftDrag()
    {
        var slider = Arranged();
        int completed = 0;
        slider.DragCompleted += () => completed++;
        int x = (int)slider.ThumbPositionForTest(high: true);

        slider.OnMouseDown(MouseButton.Left, x, 16);
        slider.OnMouseUp(MouseButton.Right, x, 16);
        slider.OnMouseMove(slider.PositionForValueForTest(90), 16);

        Assert.Equal(0, completed);
        Assert.Equal(90, slider.High);
    }

    [Fact]
    public void AnUnsetHighFollowsMaxSoALowerBoundLargerThanTheDefaultSticks()
    {
        var slider = new RangeSlider
        {
            Max = 1000,
            Low = 250,
            High = 750,
        };

        Assert.Equal(250, slider.Low);
        Assert.Equal(750, slider.High);
    }

    [Fact]
    public void RaisingMinAndMaxKeepsAnUnsetHighAtMax()
    {
        var slider = new RangeSlider { Min = 200, Max = 300 };

        Assert.Equal(200, slider.Low);
        Assert.Equal(300, slider.High);
    }

    [Fact]
    public void GrowingMaxRaisesValueChangedWhenItMovesAnUnsetHigh()
    {
        int changed = 0;
        var slider = new RangeSlider();
        slider.ValueChanged += () => changed++;

        slider.Max = 1000;

        Assert.Equal(1000, slider.High);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void AnExplicitHighStaysPutWhenMaxGrows()
    {
        var slider = new RangeSlider { High = 50 };

        slider.Max = 1000;

        Assert.Equal(50, slider.High);
    }

    [Fact]
    public void AnExplicitHighEqualToTheDefaultStaysPutWhenMaxGrows()
    {
        var slider = new RangeSlider { High = 100 };

        slider.Max = 1000;

        Assert.Equal(100, slider.High);
    }

    [Fact]
    public void TheFactorySetsBothEndsOfABandAboveTheDefaultMax()
    {
        var slider = View.RangeSlider(0, 1000, 250, 750);

        Assert.Equal(250, slider.Low);
        Assert.Equal(750, slider.High);
    }

    [Fact]
    public void BindPushesTheModelBandOntoASliderWithAWiderRange()
    {
        var model = new RangeModel { Low = 250, High = 750 };
        var slider = new RangeSlider { Max = 1000 }.Bind(model, m => m.Low, m => m.High);

        Assert.Equal(250, slider.Low);
        Assert.Equal(750, slider.High);
    }

    [Fact]
    public void VerticalMeasureDoesNotDependOnTheValues()
    {
        var slider = new RangeSlider { Orientation = Orientation.Vertical, ShowValueTooltip = true };
        int before = slider.MeasureOverride(new Size(500, 500)).Width;

        slider.Low = 5;
        slider.High = 5;
        Assert.Equal(before, slider.MeasureOverride(new Size(500, 500)).Width);

        slider.Max = 100000;
        Assert.True(slider.MeasureOverride(new Size(500, 500)).Width > before);
    }

    [Fact]
    public void DefaultsSpanTheWholeRange()
    {
        var slider = new RangeSlider();

        Assert.Equal(0, slider.Low);
        Assert.Equal(100, slider.High);
    }

    [Fact]
    public void SettingLowAboveHighClampsLowAndNeverPushesHigh()
    {
        var slider = Arranged(minGap: 10);

        slider.Low = 95;

        Assert.Equal(70, slider.Low);
        Assert.Equal(80, slider.High);
    }

    [Fact]
    public void SettingHighBelowLowClampsHigh()
    {
        var slider = Arranged();

        slider.High = 5;

        Assert.Equal(20, slider.High);
        Assert.Equal(20, slider.Low);
    }

    [Fact]
    public void ValuesSnapToStep()
    {
        var slider = new RangeSlider
        {
            Min = 0,
            Max = 100,
            Step = 5,
        };

        slider.Low = 12;

        Assert.Equal(10, slider.Low);
    }

    [Fact]
    public void ValueChangedFiresOnlyOnChange()
    {
        int changed = 0;
        var slider = Arranged();
        slider.ValueChanged += () => changed++;

        slider.Low = 30;
        slider.Low = 30;

        Assert.Equal(1, changed);
    }

    [Fact]
    public void PressNearTheHighThumbDragsTheHighThumb()
    {
        var slider = Arranged();
        int x = (int)slider.ThumbPositionForTest(high: true);

        slider.OnMouseDown(MouseButton.Left, x + 2, 16);
        slider.OnMouseMove(slider.PositionForValueForTest(90), 16);
        slider.OnMouseUp(MouseButton.Left, slider.PositionForValueForTest(90), 16);

        Assert.Equal(20, slider.Low);
        Assert.Equal(90, slider.High);
    }

    [Fact]
    public void TrackPressWithoutAWindowMovesTheNearerThumbAtOnce()
    {
        var slider = Arranged();

        slider.OnMouseDown(MouseButton.Left, slider.PositionForValueForTest(30), 16);

        Assert.Equal(30, slider.Low);
        Assert.Equal(80, slider.High);
    }

    [Fact]
    public void CoincidentThumbsPickByThePressSide()
    {
        var slider = Arranged(low: 50, high: 50);

        slider.OnMouseDown(MouseButton.Left, slider.PositionForValueForTest(60), 16);
        slider.OnMouseUp(MouseButton.Left, slider.PositionForValueForTest(60), 16);
        Assert.Equal(60, slider.High);
        Assert.Equal(50, slider.Low);

        slider.OnMouseDown(MouseButton.Left, slider.PositionForValueForTest(40), 16);
        slider.OnMouseUp(MouseButton.Left, slider.PositionForValueForTest(40), 16);
        Assert.Equal(40, slider.Low);
    }

    [Fact]
    public void DraggedThumbStopsAtItsNeighbourPlusMinGap()
    {
        var slider = Arranged(minGap: 10);
        int x = (int)slider.ThumbPositionForTest(high: false);

        slider.OnMouseDown(MouseButton.Left, x, 16);
        slider.OnMouseMove(slider.PositionForValueForTest(99), 16);

        Assert.Equal(70, slider.Low);
        Assert.Equal(80, slider.High);
    }

    [Fact]
    public void EscapeRestoresOnlyTheDraggedThumb()
    {
        int cancelled = 0;
        var slider = Arranged();
        slider.DragCancelled += () => cancelled++;
        int x = (int)slider.ThumbPositionForTest(high: false);

        slider.OnMouseDown(MouseButton.Left, x, 16);
        slider.OnMouseMove(slider.PositionForValueForTest(50), 16);
        Assert.True(slider.OnKeyDown(VirtualKeys.Escape));

        Assert.Equal(20, slider.Low);
        Assert.Equal(80, slider.High);
        Assert.Equal(1, cancelled);
    }

    [Fact]
    public void ArrowsMoveTheFocusedThumbByOneStep()
    {
        var slider = Arranged();

        slider.OnKeyDown(VirtualKeys.Right);
        slider.OnKeyDown(VirtualKeys.Up);
        slider.OnKeyDown(VirtualKeys.Left);

        Assert.Equal(21, slider.Low);
    }

    [Fact]
    public void PageKeysMoveTenSteps()
    {
        var slider = Arranged();

        slider.OnKeyDown(VirtualKeys.Prior);

        Assert.Equal(30, slider.Low);
    }

    [Fact]
    public void HomeAndEndStopAtEachThumbsOwnLimits()
    {
        var slider = Arranged(minGap: 5);

        slider.OnKeyDown(VirtualKeys.End);
        Assert.Equal(75, slider.Low);
        slider.OnKeyDown(VirtualKeys.Home);
        Assert.Equal(0, slider.Low);

        slider.OnKeyDown(VirtualKeys.Tab);
        slider.OnKeyDown(VirtualKeys.Home);
        Assert.Equal(5, slider.High);
        slider.OnKeyDown(VirtualKeys.End);
        Assert.Equal(100, slider.High);
    }

    [Fact]
    public void TabMovesFromTheLowThumbToTheHighThumbOnly()
    {
        var slider = Arranged();

        Assert.True(slider.WantsTabKey);
        Assert.False(slider.WantsShiftTabKey);
        slider.OnKeyDown(VirtualKeys.Tab);
        Assert.False(slider.WantsTabKey);
        Assert.True(slider.WantsShiftTabKey);
    }

    [Fact]
    public void TooltipsMergeWhenTheThumbsAreClose()
    {
        var near = Arranged(low: 48, high: 52);
        near.ShowValueTooltip = true;
        var far = Arranged(low: 10, high: 90);
        far.ShowValueTooltip = true;

        Assert.True(near.TooltipsMergedForTest);
        Assert.False(far.TooltipsMergedForTest);
    }

    [Fact]
    public void MergedTextJoinsTheEndsWithAnEnDash()
    {
        var slider = Arranged(low: 48, high: 52);

        Assert.Equal("48 – 52", slider.MergedTooltipTextForTest);
    }

    [Fact]
    public void VerticalPutsLowAtTheBottom()
    {
        var slider = new RangeSlider
        {
            Orientation = Orientation.Vertical,
            Low = 0,
            High = 100,
        };
        slider.ArrangeOverride(new Rectangle(0, 0, 32, 216));

        Assert.True(slider.ThumbPositionForTest(high: false) > slider.ThumbPositionForTest(high: true));
    }

    [Fact]
    public void DisabledIgnoresInput()
    {
        var slider = Arranged();
        slider.Enabled = false;

        slider.OnMouseDown(MouseButton.Left, slider.PositionForValueForTest(30), 16);
        slider.OnKeyDown(VirtualKeys.Right);

        Assert.Equal(20, slider.Low);
    }

    [Fact]
    public void BindKeepsBothEndsInSync()
    {
        var model = new RangeModel { Low = 10, High = 60 };
        var slider = new RangeSlider().Bind(model, m => m.Low, m => m.High);

        Assert.Equal(10, slider.Low);
        Assert.Equal(60, slider.High);
        slider.High = 70;
        Assert.Equal(70, model.High);
        model.Low = 15;
        Assert.Equal(15, slider.Low);
    }

    private sealed class RangeModel : INotifyPropertyChanged
    {
        private double _low;
        private double _high;

        public event PropertyChangedEventHandler? PropertyChanged;

        public double Low
        {
            get => _low;
            set => Set(ref _low, value);
        }

        public double High
        {
            get => _high;
            set => Set(ref _high, value);
        }

        private void Set(ref double field, double value, [CallerMemberName] string? name = null)
        {
            if (field == value)
                return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
