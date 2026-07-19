namespace Darkraise.Tests.Win32UI.Draml;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DramlTierAG2Tests
{
    public DramlTierAG2Tests() => ThemeManager.Initialize();

    // ── AngleSlider ──

    [Fact]
    public void AngleSlider_ScalarProps_Parse()
    {
        var view = DramlView.Parse("""<View><AngleSlider ValueDegrees="90" Step="15" Compact="true" /></View>""");

        var dial = Assert.IsType<AngleSlider>(view.Root);
        Assert.Equal(90f, dial.ValueDegrees);
        Assert.Equal(15f, dial.Step!.Value);
        Assert.True(dial.Compact);
    }

    private sealed class AngleViewModel : Darkraise.DarkraisePropertyChangedBase
    {
        private float _angle;

        public float Angle
        {
            get => _angle;
            set => Set(ref _angle, value);
        }
    }

    [Fact]
    public void AngleSlider_ValueDegrees_BindsTwoWay()
    {
        var vm = new AngleViewModel { Angle = 45f };
        var view = DramlView.Parse("""<View><AngleSlider Name="dial" ValueDegrees="{Bind Angle}" /></View>""", vm);

        var dial = view.Find<AngleSlider>("dial");
        Assert.Equal(45f, dial.ValueDegrees); // initial push-in

        vm.Angle = 120f;
        Assert.Equal(120f, dial.ValueDegrees); // source → target

        dial.ValueDegrees = 200f; // ValueChanged raises the write-back
        Assert.Equal(200f, vm.Angle); // target → source
    }

    // ── Calendar ──

    [Fact]
    public void Calendar_ScalarProps_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Calendar SelectedDate="2026-07-03" SelectionMode="Range" DisplayMode="Year"
                        FirstDayOfWeek="Monday" ShowTodayButton="false" ShowOutOfMonthDays="false" />
            </View>
            """
        );

        var cal = Assert.IsType<Calendar>(view.Root);
        Assert.Equal(new DateTime(2026, 7, 3), cal.SelectedDate!.Value);
        Assert.Equal(CalendarSelectionMode.Range, cal.SelectionMode);
        Assert.Equal(CalendarDisplayMode.Year, cal.DisplayMode);
        Assert.Equal(DayOfWeek.Monday, cal.FirstDayOfWeek);
        Assert.False(cal.ShowTodayButton);
        Assert.False(cal.ShowOutOfMonthDays);
    }

    private sealed class CalendarViewModel : Darkraise.DarkraisePropertyChangedBase
    {
        private DateTime? _selected;

        public DateTime? Selected
        {
            get => _selected;
            set => Set(ref _selected, value);
        }
    }

    [Fact]
    public void Calendar_SelectedDate_BindsTwoWay()
    {
        var vm = new CalendarViewModel { Selected = new DateTime(2026, 7, 3) };
        var view = DramlView.Parse("""<View><Calendar Name="cal" SelectedDate="{Bind Selected}" /></View>""", vm);

        var cal = view.Find<Calendar>("cal");
        Assert.Equal(new DateTime(2026, 7, 3), cal.SelectedDate!.Value);

        vm.Selected = new DateTime(2026, 12, 24);
        Assert.Equal(new DateTime(2026, 12, 24), cal.SelectedDate!.Value);

        cal.SelectedDate = new DateTime(2027, 1, 1); // SelectedDateChanged raises the write-back
        Assert.Equal(new DateTime(2027, 1, 1), vm.Selected!.Value);
    }

    // ── DateInput ──

    [Fact]
    public void DateInput_ScalarProps_Parse()
    {
        var view = DramlView.Parse(
            """<View><DateInput MinDate="2020-01-01" MaxDate="2030-12-31" Value="2026-07-03" HasError="true" /></View>"""
        );

        var di = Assert.IsType<DateInput>(view.Root);
        Assert.Equal(new DateOnly(2026, 7, 3), di.Value!.Value);
        Assert.Equal(new DateOnly(2020, 1, 1), di.MinDate!.Value);
        Assert.Equal(new DateOnly(2030, 12, 31), di.MaxDate!.Value);
        Assert.True(di.HasError);
    }

    // ── TimePicker ──

    [Fact]
    public void TimePicker_ScalarProps_Parse()
    {
        var view = DramlView.Parse("""<View><TimePicker Value="14:30" MinuteStep="15" HasError="true" /></View>""");

        var tp = Assert.IsType<TimePicker>(view.Root);
        Assert.Equal(new TimeOnly(14, 30), tp.Value!.Value);
        Assert.Equal(15, tp.MinuteStep);
        Assert.True(tp.HasError);
    }

    // ── DateRangePicker ──

    [Fact]
    public void DateRangePicker_ScalarProps_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <DateRangePicker Format="dd MMM yyyy" Placeholder="Pick range"
                               MinDate="2020-01-01" MaxDate="2030-12-31"
                               RangeStart="2026-04-06" RangeEnd="2026-07-06" />
            </View>
            """
        );

        var drp = Assert.IsType<DateRangePicker>(view.Root);
        Assert.Equal(new DateTime(2026, 4, 6), drp.RangeStart!.Value);
        Assert.Equal(new DateTime(2026, 7, 6), drp.RangeEnd!.Value);
        Assert.Equal("dd MMM yyyy", drp.Format);
        Assert.Equal("Pick range", drp.Placeholder);
        Assert.Equal(new DateTime(2020, 1, 1), drp.MinDate);
        Assert.Equal(new DateTime(2030, 12, 31), drp.MaxDate);
    }

    // ── CountdownTimer ──

    [Fact]
    public void CountdownTimer_ScalarProps_Parse()
    {
        var view = DramlView.Parse("""<View><CountdownTimer Initial="00:10:00" CountingDown="false" /></View>""");

        var ct = Assert.IsType<CountdownTimer>(view.Root);
        Assert.Equal(TimeSpan.FromMinutes(10), ct.Initial);
        Assert.False(ct.CountingDown);
    }
}
