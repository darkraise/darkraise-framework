namespace Darkraise.Tests.Win32UI;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class TimePickerTests
{
    public TimePickerTests() => ThemeManager.Initialize();

    [Fact]
    public void Value_round_trips_through_text()
    {
        var tp = new TimePicker { Value = new TimeOnly(14, 30) };
        Assert.Equal("14:30", tp.Text);
        Assert.Equal(new TimeOnly(14, 30), tp.Value);
    }

    [Fact]
    public void Value_is_null_for_unparseable_text()
    {
        var tp = new TimePicker { Text = "not a time" };
        Assert.Null(tp.Value);
    }

    [Theory]
    [InlineData(0, 1)] // clamps up to 1
    [InlineData(1, 1)]
    [InlineData(15, 15)]
    [InlineData(99, 30)] // clamps down to 30
    public void MinuteStep_clamps(int set, int expected)
    {
        var tp = new TimePicker { MinuteStep = set };
        Assert.Equal(expected, tp.MinuteStep);
    }

    [Fact]
    public void MinuteValues_step_1_has_all_sixty()
    {
        var v = TimePicker.MinuteValues(1);
        Assert.Equal(60, v.Count);
        Assert.Equal(0, v[0]);
        Assert.Equal(59, v[^1]);
    }

    [Fact]
    public void MinuteValues_step_15_has_quarter_hours()
    {
        Assert.Equal(new List<int> { 0, 15, 30, 45 }, TimePicker.MinuteValues(15));
    }

    [Theory]
    [InlineData(20, 1)] // 20 is closer to 15 (index 1) than 30
    [InlineData(23, 2)] // 23 is closer to 30 (index 2) than 15
    [InlineData(0, 0)]
    [InlineData(59, 3)] // closest quarter is 45 (index 3)
    public void NearestMinuteIndex_picks_closest(int minute, int expectedIndex)
    {
        var values = TimePicker.MinuteValues(15); // [0,15,30,45]
        Assert.Equal(expectedIndex, TimePicker.NearestMinuteIndex(values, minute));
    }

    [Fact]
    public void Subclasses_textbox_so_typing_is_preserved() => Assert.IsAssignableFrom<TextBox>(new TimePicker());
}
