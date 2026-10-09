namespace Darkraise.Win32UI.Tests;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// DateRangePicker (the range sibling of DatePicker): the label, the range-mode Calendar-in-Popover
/// open path, the two-endpoint commit, and teardown. All HWND-free — the popover "open" state is
/// established via <see cref="DateRangePicker.SimulatePopoverOpenForTest"/> (Popover.MarkOpenForTest),
/// never the real WS_POPUP HWND, mirroring the DatePicker suite.
/// </summary>
[Collection("ThemeManager")]
public class DateRangePickerTests
{
    public DateRangePickerTests() => ThemeManager.Initialize();

    private static DateRangePicker Opened(out DateRangePicker picker)
    {
        picker = new DateRangePicker { SimulatePopoverOpenForTest = true };
        picker.ToggleForTest();
        return picker;
    }

    [Fact]
    public void Label_ShowsThePlaceholder_UntilAFullRangeIsSet()
    {
        var picker = new DateRangePicker { Placeholder = "Pick a range" };

        Assert.Equal("Pick a range", picker.LabelForTest.Text);
    }

    [Fact]
    public void SetRange_FormatsBothEndpoints_IntoTheLabel()
    {
        var picker = new DateRangePicker { Format = "MMM d, yyyy" };

        picker.SetRange(new DateTime(2026, 4, 6), new DateTime(2026, 7, 6));

        Assert.Equal("Apr 6, 2026 – Jul 6, 2026", picker.LabelForTest.Text);
    }

    [Fact]
    public void LabelFormatter_OverridesTheDefaultEndpointFormat()
    {
        var picker = new DateRangePicker { LabelFormatter = (s, e) => $"{s:MMM d}–{e:MMM d}" };

        picker.SetRange(new DateTime(2026, 4, 6), new DateTime(2026, 7, 6));

        Assert.Equal("Apr 6–Jul 6", picker.LabelForTest.Text);
    }

    [Fact]
    public void Open_CreatesARangeModeCalendar_SeededWithTheCurrentRange()
    {
        var picker = new DateRangePicker { SimulatePopoverOpenForTest = true };
        picker.SetRange(new DateTime(2026, 4, 6), new DateTime(2026, 7, 6));

        picker.ToggleForTest();

        Assert.True(picker.IsOpen);
        var cal = picker.CalendarForTest!;
        Assert.Equal(CalendarSelectionMode.Range, cal.SelectionMode);
        Assert.Equal(new DateTime(2026, 4, 6), cal.RangeStart);
        Assert.Equal(new DateTime(2026, 7, 6), cal.RangeEnd);
    }

    [Fact]
    public void CommittingBothEndpoints_RaisesRangeChanged_ClosesAndUpdatesTheLabel()
    {
        Opened(out var picker);
        (DateTime? Start, DateTime? End)? raised = null;
        picker.RangeChanged += (s, e) => raised = (s, e);

        var cal = picker.CalendarForTest!;
        cal.RangeStart = new DateTime(2026, 5, 1); // first endpoint — not a full range yet
        Assert.Null(raised);
        cal.RangeEnd = new DateTime(2026, 5, 20); // second endpoint commits

        Assert.Equal((new DateTime(2026, 5, 1), new DateTime(2026, 5, 20)), raised!.Value);
        Assert.Equal(new DateTime(2026, 5, 1), picker.RangeStart);
        Assert.Equal(new DateTime(2026, 5, 20), picker.RangeEnd);
        Assert.False(picker.IsOpen);
        Assert.Equal("May 1, 2026 – May 20, 2026", picker.LabelForTest.Text);
    }

    [Fact]
    public void SeedingTheCalendarOnOpen_DoesNotRaiseRangeChanged()
    {
        var picker = new DateRangePicker { SimulatePopoverOpenForTest = true };
        picker.SetRange(new DateTime(2026, 4, 6), new DateTime(2026, 7, 6));
        bool raised = false;
        picker.RangeChanged += (_, _) => raised = true;

        picker.ToggleForTest(); // seeds the calendar with the range — must not read as a user commit

        Assert.False(raised);
    }

    [Fact]
    public void Toggle_WhenOpen_ClosesThePopover()
    {
        Opened(out var picker);
        Assert.True(picker.IsOpen);

        picker.ToggleForTest();

        Assert.False(picker.IsOpen);
    }

    [Fact]
    public void BoxStyle_UsesTheSunkenInputRecipe()
    {
        var picker = new DateRangePicker();

        var style = picker.CurrentBoxStyle;

        Assert.Equal(ThemeManager.Current.SurfaceSunken, style.Background);
        Assert.Equal(ThemeManager.Current.Border, style.BorderColor);
        Assert.Equal(1f, style.BorderWidth);
    }

    [Fact]
    public void Dispose_TearsDownThePopover_WithoutThrowing()
    {
        Opened(out var picker);
        Assert.NotNull(picker.PopoverForTest);

        picker.Dispose();

        Assert.Null(picker.CalendarForTest);
    }
}
