namespace Darkraise.Tests.Win32UI;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 7.5b acceptance tests for TimePicker rebased on the segment engine (decision 7):
/// Value round-trips, trigger-only pointer open, Alt+Down/F4 keyboard open, typing-while-open
/// live-scroll, Enter-commits, and the DR-24 focus-restore pin on every close path. ALL HWND-free —
/// popover "open" state is established via <c>Popover.MarkOpenForTest</c> (through
/// <see cref="TimePicker.SimulatePopoverOpenForTest"/>), never the real <c>IsOpen = true</c> path,
/// which creates an actual WS_POPUP HWND and crashes this suite's parallel run.
///
/// SANCTIONED BREAK (7.5b decision 7): <c>Subclasses_textbox_so_typing_is_preserved</c> is replaced
/// by <see cref="Typing_ThroughEngine_ComposesValue"/> — TimePicker no longer subclasses TextBox.
/// <c>Value_is_null_for_unparseable_text</c> (which set <c>.Text</c>, now gone) is replaced by
/// <see cref="Value_IsNull_WhenSegmentsIncomplete"/>.
/// </summary>
[Collection("ThemeManager")]
public class TimePickerTests
{
    public TimePickerTests() => ThemeManager.Initialize();

    private static (Window Window, InputRouter Router) WireWindow()
    {
        var window = new Window { Width = 400, Height = 100 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    private static TimePicker NewWired(Window window)
    {
        var tp = new TimePicker();
        tp.OwnerWindow = window;
        tp.FieldForTest.OwnerWindow = window;
        return tp;
    }

    // ── (k) kept-API round-trips ──

    [Fact]
    public void Value_RoundTrips()
    {
        var tp = new TimePicker { Value = new TimeOnly(14, 30) };
        Assert.Equal(new TimeOnly(14, 30), tp.Value);
    }

    [Fact]
    public void Value_SetNull_ClearsSegments()
    {
        var tp = new TimePicker { Value = new TimeOnly(14, 30) };
        tp.Value = null;
        Assert.Null(tp.Value);
        Assert.Null(tp.FieldForTest.SegmentValueForTest(0));
    }

    [Fact]
    public void Value_IsNull_WhenSegmentsIncomplete()
    {
        var tp = new TimePicker();
        tp.FieldForTest.SetActiveIndexForTest(0);
        tp.FieldForTest.OnChar('1'); // a lone hour digit — not yet complete
        Assert.Null(tp.Value);
    }

    [Fact]
    public void Typing_ThroughEngine_ComposesValue()
    {
        // SANCTIONED BREAK replacement for Subclasses_textbox_so_typing_is_preserved: typing still
        // works, through the engine's segments — not a native EDIT.
        var tp = new TimePicker();
        tp.FieldForTest.SetActiveIndexForTest(0);
        foreach (char c in "1430")
            tp.FieldForTest.OnChar(c);

        Assert.Equal(new TimeOnly(14, 30), tp.Value);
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
    public void HasError_SettableOverride_IndependentOfSegments()
    {
        var tp = new TimePicker();
        Assert.False(tp.HasError);
        tp.HasError = true;
        Assert.True(tp.HasError);
        tp.HasError = false;
        Assert.False(tp.HasError);
    }

    // ── (i) trigger-only pointer open — text clicks place segment focus, never open ──

    [Fact]
    public void FieldClick_NeverOpensDropdown()
    {
        var (window, _) = WireWindow();
        var tp = NewWired(window);
        tp.FieldForTest.OnMouseDown(MouseButton.Left, 10, 10);

        Assert.False(tp.IsOpen);
        Assert.Null(tp.PopoverForTest); // the field click never even touches the popover
    }

    [Fact]
    public void TriggerClick_OpensDropdown()
    {
        var (window, _) = WireWindow();
        var tp = NewWired(window);
        tp.SimulatePopoverOpenForTest = true;

        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);

        Assert.True(tp.IsOpen);
    }

    [Fact]
    public void TriggerClick_FocusesField()
    {
        var (window, router) = WireWindow();
        var tp = NewWired(window);
        tp.SimulatePopoverOpenForTest = true;

        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);

        Assert.Same(tp.FieldForTest, router.FocusedControl);
    }

    [Fact]
    public void TriggerClick_WhileOpen_TogglesClosed()
    {
        var (window, _) = WireWindow();
        var tp = NewWired(window);
        tp.SimulatePopoverOpenForTest = true;
        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.True(tp.IsOpen);

        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);

        Assert.False(tp.IsOpen);
    }

    // ── (i) Alt+Down/F4 open; bare Up/Down never do ──

    [Fact]
    public void AltDown_WhenClosed_OpensDropdown()
    {
        var (window, _) = WireWindow();
        var tp = NewWired(window);
        tp.SimulatePopoverOpenForTest = true;

        Assert.True(tp.OnKeyDown(VirtualKeys.AltDown));
        Assert.True(tp.IsOpen);
    }

    [Fact]
    public void F4_WhenClosed_OpensDropdown()
    {
        var (window, _) = WireWindow();
        var tp = NewWired(window);
        tp.SimulatePopoverOpenForTest = true;

        Assert.True(tp.OnKeyDown(VirtualKeys.F4));
        Assert.True(tp.IsOpen);
    }

    [Fact]
    public void AltDown_WhenAlreadyOpen_StaysOpen_NoCrash()
    {
        var (window, _) = WireWindow();
        var tp = NewWired(window);
        tp.SimulatePopoverOpenForTest = true;
        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.True(tp.IsOpen);

        Assert.True(tp.OnKeyDown(VirtualKeys.AltDown));
        Assert.True(tp.IsOpen);
    }

    [Fact]
    public void BareDown_NeverOpensDropdown_TimePickerDeclines()
    {
        // The field consumes bare Down first (steps the active segment) — this only reaches
        // TimePicker.OnKeyDown in the defensive case where it doesn't (e.g. no segments); either
        // way TimePicker itself must never treat bare Down as an open trigger.
        var tp = new TimePicker();
        Assert.False(tp.OnKeyDown(VirtualKeys.Down));
        Assert.False(tp.IsOpen);
    }

    [Fact]
    public void BareDown_OnField_StepsSegment_NotDropdown()
    {
        var (window, _) = WireWindow();
        var tp = NewWired(window);
        tp.FieldForTest.SetActiveIndexForTest(0);

        Assert.True(tp.FieldForTest.OnKeyDown(VirtualKeys.Down)); // engine steps the hour segment
        Assert.False(tp.IsOpen);
        Assert.Equal(23, tp.FieldForTest.SegmentValueForTest(0)); // wraps from empty to the top of range
    }

    // ── (i) typing while open live-scrolls the columns once the value composes ──

    [Fact]
    public void TypingWhileOpen_LiveScrollsColumns_OnceValueComposes()
    {
        var (window, _) = WireWindow();
        var tp = NewWired(window);
        tp.SimulatePopoverOpenForTest = true;
        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5); // opens, syncs+populates the columns

        tp.FieldForTest.SetActiveIndexForTest(0);
        foreach (char c in "1430")
            tp.FieldForTest.OnChar(c);

        Assert.Equal(14, tp.HourListForTest!.SelectedIndex);
        Assert.Equal(30, tp.MinuteListForTest!.SelectedIndex); // index == value at MinuteStep 1
    }

    [Fact]
    public void TypingWhileOpen_MinuteStep15_LiveScrollsToNearestColumnRow()
    {
        var (window, _) = WireWindow();
        var tp = NewWired(window);
        tp.MinuteStep = 15;
        tp.SimulatePopoverOpenForTest = true;
        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);

        tp.FieldForTest.SetActiveIndexForTest(0);
        foreach (char c in "0920")
            tp.FieldForTest.OnChar(c); // 09:20 — nearest quarter-hour row is 15 (index 1)

        Assert.Equal(9, tp.HourListForTest!.SelectedIndex);
        Assert.Equal(1, tp.MinuteListForTest!.SelectedIndex);
    }

    // ── (i) Enter commits the highlighted pair and closes ──

    [Fact]
    public void Enter_WhileOpen_CommitsHighlightedPair_AndCloses()
    {
        var (window, _) = WireWindow();
        var tp = new TimePicker { Value = new TimeOnly(9, 0) };
        tp.OwnerWindow = window;
        tp.FieldForTest.OwnerWindow = window;
        tp.SimulatePopoverOpenForTest = true;
        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5); // opens, syncs columns from 09:00

        tp.HourListForTest!.SelectedIndex = 14;
        tp.MinuteListForTest!.SelectedIndex = 30; // index == value at MinuteStep 1

        Assert.True(tp.OnKeyDown(VirtualKeys.Return));

        Assert.False(tp.IsOpen);
        Assert.Equal(new TimeOnly(14, 30), tp.Value);
    }

    [Fact]
    public void Enter_WhileClosed_IsNotConsumedByTimePicker()
    {
        var tp = new TimePicker();
        Assert.False(tp.OnKeyDown(VirtualKeys.Return));
    }

    // ── (i) DR-24 pin: focus returns to the FIELD on EVERY close path ──

    [Fact]
    public void Close_ViaEnterCommit_RestoresFocusToField_DR24()
    {
        var (window, router) = WireWindow();
        var tp = NewWired(window);
        tp.SimulatePopoverOpenForTest = true;
        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.True(tp.IsOpen);

        // Simulate the capture-swallow scenario DR-24 fixes: the pre-fix code's own SetFocus(null)
        // left focus exactly here — null — on close.
        router.SetFocus(null);
        Assert.Null(router.FocusedControl);

        Assert.True(tp.OnKeyDown(VirtualKeys.Return));

        Assert.False(tp.IsOpen);
        Assert.Same(tp.FieldForTest, router.FocusedControl);
    }

    [Fact]
    public void Close_ViaEsc_RestoresFocusToField_DR24()
    {
        var (window, router) = WireWindow();
        var tp = NewWired(window);
        tp.SimulatePopoverOpenForTest = true;
        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.True(tp.IsOpen);

        router.SetFocus(null);

        Assert.True(router.HandleKeyDown(0x1B)); // VK_ESCAPE — the owner-scoped overlay-dismiss stack

        Assert.False(tp.IsOpen);
        Assert.Same(tp.FieldForTest, router.FocusedControl);
    }

    [Fact]
    public void Close_ViaClickAway_RestoresFocusToField_DR24()
    {
        var (window, router) = WireWindow();
        var tp = NewWired(window);
        tp.SimulatePopoverOpenForTest = true;
        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.True(tp.IsOpen);

        router.SetFocus(null);

        // Click-away closes via the popup's own outside-click WM_LBUTTONDOWN detection — not
        // reachable without a real HWND; LogicalCloseForTest exercises the same LogicalClose()/
        // Closed path that real path funnels through (the EscapeDismissalTests MarkOpenForTest
        // convention).
        tp.PopoverForTest!.LogicalCloseForTest();

        Assert.False(tp.IsOpen);
        Assert.Same(tp.FieldForTest, router.FocusedControl);
    }

    [Fact]
    public void Close_ViaTriggerReclick_RestoresFocusToField_DR24()
    {
        var (window, router) = WireWindow();
        var tp = NewWired(window);
        tp.SimulatePopoverOpenForTest = true;
        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.True(tp.IsOpen);

        router.SetFocus(null);

        tp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5); // click again — toggles closed

        Assert.False(tp.IsOpen);
        Assert.Same(tp.FieldForTest, router.FocusedControl);
    }
}
