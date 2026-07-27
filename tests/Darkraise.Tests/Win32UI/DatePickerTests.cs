namespace Darkraise.Tests.Win32UI;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 7.5b acceptance tests for DatePicker rebased on the segment engine + a calendar trigger
/// strip (decision 8): kept-API round-trips, trigger-only pointer open, Alt+Down/F4 opening AND
/// moving focus into the grid, the grid's focus-trap Tab cycle, Esc-returns-to-field, Enter-in-grid
/// commits, arrow-key grid browsing that does NOT self-close, typing-live-updates-the-displayed-
/// month, picking always clearing invalid, and the DR-24-style focus-restore pin on every close
/// path. ALL HWND-free — popover "open" state is established via <c>Popover.MarkOpenForTest</c>
/// (through <see cref="DatePicker.SimulatePopoverOpenForTest"/>), never the real <c>IsOpen = true</c>
/// path, which creates an actual WS_POPUP HWND and crashes this suite's parallel run.
///
/// SANCTIONED BREAKS (7.5b decision 8), replacing 7.5a-predecessor tests that assumed free text:
/// - <c>SelectedDate_RendersWithDefaultFormat</c> (exact-string paint "2026-06-15") →
///   <see cref="ComputeBoxStyle_Rest_UsesSurfaceBase_NotSunken"/> plus the segment-level
///   <see cref="SelectedDate_ComposesFromSegments"/> round-trip (segments are separate paint runs,
///   not one string — nothing to assert as a single "2026-06-15" text node any more).
/// - <c>NoSelection_RendersPlaceholder</c> ("Select date" prose) → the placeholder is always the
///   pattern letters now (DateInput's rule); see <see cref="EmptyField_ShowsPatternLetters"/>.
/// - <c>Culture_FormatsDisplayedDate</c> (Format="dd MMMM yyyy", exact string "15 Juni 2026" — a
///   textual month name, which the masked engine cannot render as literal text) →
///   <see cref="Format_NumericPattern_FeedsSegmentOrder"/> (numeric pattern/segment-order check,
///   mirroring DateInput's own culture test).
/// - <c>Well_FillsSurfaceSunken_NotSurface1</c> (asserted the TextBox/NumberInput sunken well) →
///   <see cref="ComputeBoxStyle_Rest_UsesSurfaceBase_NotSunken"/> (DateInput's anatomy: "the field is
///   always one hairline, never a fill contrast").
/// </summary>
[Collection("ThemeManager")]
public class DatePickerTests
{
    public DatePickerTests() => ThemeManager.Initialize();

    private static (Window Window, InputRouter Router) WireWindow()
    {
        var window = new Window { Width = 400, Height = 100 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    private static DatePicker NewWired(Window window)
    {
        var dp = new DatePicker();
        dp.OwnerWindow = window;
        dp.FieldForTest.OwnerWindow = window;
        return dp;
    }

    // ── (k) kept-API round-trips ──

    [Fact]
    public void SelectedDate_ComposesFromSegments()
    {
        var dp = new DatePicker { SelectedDate = new DateTime(2026, 6, 15) };
        Assert.Equal(new DateTime(2026, 6, 15), dp.SelectedDate);
    }

    [Fact]
    public void SelectedDate_SetNull_ClearsSegments()
    {
        var dp = new DatePicker { SelectedDate = new DateTime(2026, 3, 27) };
        dp.SelectedDate = null;
        Assert.Null(dp.SelectedDate);
        Assert.Null(dp.FieldForTest.SegmentValueForTest(0));
    }

    [Fact]
    public void MinMaxDate_PassThroughToField()
    {
        var dp = new DatePicker { MinDate = new DateTime(2026, 1, 1), MaxDate = new DateTime(2026, 12, 31) };
        Assert.Equal(new DateOnly(2026, 1, 1), dp.FieldForTest.MinDate);
        Assert.Equal(new DateOnly(2026, 12, 31), dp.FieldForTest.MaxDate);
    }

    [Fact]
    public void Format_DefaultsToIsoDate()
    {
        var dp = new DatePicker();
        Assert.Equal("yyyy-MM-dd", dp.Format);
    }

    [Fact]
    public void Format_NumericPattern_FeedsSegmentOrder()
    {
        var dp = new DatePicker { Format = "dd.MM.yyyy" };
        Assert.Equal(DateTimePartKind.Day, dp.FieldForTest.SegmentKindForTest(0));
        Assert.Equal(DateTimePartKind.Month, dp.FieldForTest.SegmentKindForTest(1));
        Assert.Equal(DateTimePartKind.Year, dp.FieldForTest.SegmentKindForTest(2));
        Assert.Equal(".", dp.FieldForTest.SeparatorForTest(1));
    }

    [Fact]
    public void DisplayFormat_ShortDate_FeedsPatternDirectly()
    {
        var dp = new DatePicker { DisplayFormat = DateTimeFormat.ShortDate };
        Assert.Equal("MM/dd/yyyy", dp.Format);
        Assert.Equal(DateTimePartKind.Month, dp.FieldForTest.SegmentKindForTest(0));
    }

    [Fact]
    public void DateChanged_FiresOnlyOnCommittedComposeTransition()
    {
        var dp = new DatePicker();
        int fireCount = 0;
        DateTime? lastRaised = null;
        dp.DateChanged += d =>
        {
            fireCount++;
            lastRaised = d;
        };

        dp.SelectedDate = new DateTime(2026, 1, 2);
        Assert.Equal(1, fireCount);
        Assert.Equal(new DateTime(2026, 1, 2), lastRaised);

        dp.SelectedDate = new DateTime(2026, 1, 2); // same value — no re-fire
        Assert.Equal(1, fireCount);
    }

    [Fact]
    public void IsOpen_ReflectsPopoverState()
    {
        var dp = new DatePicker();
        Assert.False(dp.IsOpen);
    }

    // ── (l) sanctioned-break replacements ──

    [Fact]
    public void EmptyField_ShowsPatternLetters()
    {
        // Replaces NoSelection_RendersPlaceholder — placeholder is always the pattern now, never
        // prose ("Select date").
        var dp = new DatePicker();
        Assert.Equal("yyyy", dp.FieldForTest.DisplayTextForTest(0));
        Assert.Equal("mm", dp.FieldForTest.DisplayTextForTest(1));
        Assert.Equal("dd", dp.FieldForTest.DisplayTextForTest(2));
    }

    [Fact]
    public void ComputeBoxStyle_Rest_UsesSurfaceBase_NotSunken()
    {
        // Replaces Well_FillsSurfaceSunken_NotSurface1 — date-time.md's DatePicker anatomy is
        // "exactly DateInput's anatomy": SurfaceBase, never the TextBox/NumberInput sunken well.
        var dp = new DatePicker();
        Assert.Equal(ThemeManager.Current.SurfaceBase, dp.CurrentBoxStyle.Background);
    }

    [Fact]
    public void ComputeBoxStyle_Invalid_DestructiveBorder()
    {
        var dp = new DatePicker
        {
            MinDate = new DateTime(2026, 3, 1),
            MaxDate = new DateTime(2026, 3, 31),
            SelectedDate = new DateTime(2026, 6, 15), // outside range — marks invalid
        };
        Assert.Equal(ThemeManager.Current.Destructive.Base, dp.CurrentBoxStyle.BorderColor);
    }

    // ── (j) trigger-only pointer open — text clicks place segment focus, popover stays shut ──

    [Fact]
    public void FieldClick_PlacesSegmentFocus_PopoverStaysShut()
    {
        var (window, _) = WireWindow();
        var dp = NewWired(window);
        dp.FieldForTest.SetActiveIndexForTest(2); // move segment focus away first so the click must place it back

        dp.FieldForTest.OnMouseDown(MouseButton.Left, 10, 10); // click resolves to the leftmost segment

        Assert.Equal(0, dp.FieldForTest.ActiveIndexForTest); // the click actually placed segment focus (not vacuous)
        Assert.False(dp.IsOpen);
        Assert.Null(dp.PopoverForTest); // the field click never even touches the popover
    }

    [Fact]
    public void TriggerClick_OpensPopover()
    {
        var (window, _) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;

        dp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);

        Assert.True(dp.IsOpen);
    }

    [Fact]
    public void TriggerClick_FocusesField_NotGrid()
    {
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;

        dp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);

        Assert.Same(dp.FieldForTest, router.FocusedControl);
    }

    [Fact]
    public void TriggerClick_WhileOpen_TogglesClosed()
    {
        var (window, _) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.True(dp.IsOpen);

        dp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);

        Assert.False(dp.IsOpen);
    }

    // ── (j) Alt+Down/F4 open AND move focus into the grid; bare Up/Down never open ──

    [Fact]
    public void AltDown_WhenClosed_OpensPopover_AndMovesFocusIntoGrid()
    {
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;

        Assert.True(dp.OnKeyDown(VirtualKeys.AltDown));

        Assert.True(dp.IsOpen);
        Assert.Same(dp.GridFocusProxyForTest, router.FocusedControl);
    }

    [Fact]
    public void F4_WhenClosed_OpensPopover_AndMovesFocusIntoGrid()
    {
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;

        Assert.True(dp.OnKeyDown(VirtualKeys.F4));

        Assert.True(dp.IsOpen);
        Assert.Same(dp.GridFocusProxyForTest, router.FocusedControl);
    }

    [Fact]
    public void AltDown_EmptyField_GridDefaultsToToday()
    {
        var (window, _) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;

        dp.OnKeyDown(VirtualKeys.AltDown);

        Assert.Equal(DateTime.Today, dp.CalendarForTest!.SelectedDate);
    }

    [Fact]
    public void AltDown_WithValue_GridSelectsCurrentValue_NotToday()
    {
        var (window, _) = WireWindow();
        var dp = NewWired(window);
        dp.SelectedDate = new DateTime(2026, 3, 28);
        dp.SimulatePopoverOpenForTest = true;

        dp.OnKeyDown(VirtualKeys.AltDown);

        Assert.Equal(new DateTime(2026, 3, 28), dp.CalendarForTest!.SelectedDate);
    }

    [Fact]
    public void AltDown_EmptyField_DoesNotCommitToday_NorFireDateChanged()
    {
        // date-time.md's committed-transition contract: opening an EMPTY picker highlights today in
        // the grid as a positioning-only preview — it must NOT write today into the field nor raise
        // DateChanged (a consumer only hears about a date the user actually chose).
        var (window, _) = WireWindow();
        var dp = NewWired(window);
        int fireCount = 0;
        dp.DateChanged += _ => fireCount++;
        dp.SimulatePopoverOpenForTest = true;

        dp.OnKeyDown(VirtualKeys.AltDown);

        Assert.Null(dp.SelectedDate); // field stays empty — today was only a grid preview
        Assert.Equal(0, fireCount); // opening must not notify consumers
        Assert.Equal(DateTime.Today, dp.CalendarForTest!.SelectedDate); // grid is still positioned on today
    }

    [Fact]
    public void Esc_AfterEmptyOpen_LeavesFieldEmpty()
    {
        // Spec: Esc "closes and returns focus to the field" — with nothing committed, the field must
        // still be empty afterwards (the today preview is discarded, not left behind).
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.OnKeyDown(VirtualKeys.AltDown); // empty open — today is a grid preview only

        Assert.True(router.HandleKeyDown(0x1B)); // VK_ESCAPE

        Assert.False(dp.IsOpen);
        Assert.Null(dp.SelectedDate); // Esc leaves the field empty
        Assert.Same(dp.FieldForTest, router.FocusedControl);
    }

    [Fact]
    public void BareDown_NeverOpensPopover_DatePickerDeclines()
    {
        var dp = new DatePicker();
        Assert.False(dp.OnKeyDown(VirtualKeys.Down));
        Assert.False(dp.IsOpen);
    }

    [Fact]
    public void BareDown_OnField_StepsSegment_NotPopover()
    {
        var (window, _) = WireWindow();
        var dp = NewWired(window);
        dp.FieldForTest.SetActiveIndexForTest(0);

        Assert.True(dp.FieldForTest.OnKeyDown(VirtualKeys.Down));
        Assert.False(dp.IsOpen);
    }

    // ── (j) focus trap — Tab cycles within the popover, never escapes ──

    [Fact]
    public void GridFocusScope_TrapsTab_NeverEscapes()
    {
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.OnKeyDown(VirtualKeys.AltDown);
        Assert.Same(dp.GridFocusProxyForTest, router.FocusedControl);

        Assert.True(router.HandleTabKey(ctrl: false, shift: false));
        Assert.Same(dp.GridFocusProxyForTest, router.FocusedControl);
    }

    [Fact]
    public void GridFocusScope_TrapsShiftTab_NeverEscapes()
    {
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.OnKeyDown(VirtualKeys.AltDown);

        Assert.True(router.HandleTabKey(ctrl: false, shift: true));
        Assert.Same(dp.GridFocusProxyForTest, router.FocusedControl);
    }

    // ── (j) Esc closes and returns focus to the field ──

    [Fact]
    public void Close_ViaEsc_PopsGridScope_RestoresFocusToField()
    {
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.OnKeyDown(VirtualKeys.AltDown);
        Assert.Same(dp.GridFocusProxyForTest, router.FocusedControl);

        Assert.True(router.HandleKeyDown(0x1B)); // VK_ESCAPE — the owner-scoped overlay-dismiss stack

        Assert.False(dp.IsOpen);
        Assert.Same(dp.FieldForTest, router.FocusedControl);
    }

    // ── (j) Enter in the grid commits and closes ──

    [Fact]
    public void Enter_InGrid_CommitsAndCloses()
    {
        var (window, _) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.OnKeyDown(VirtualKeys.AltDown); // opens, focus in grid, SelectedDate defaults to today
        var expected = dp.CalendarForTest!.SelectedDate!.Value.Date;

        Assert.True(dp.GridFocusProxyForTest.OnKeyDown(VirtualKeys.Return));

        Assert.False(dp.IsOpen);
        Assert.Equal(expected, dp.SelectedDate);
    }

    // ── (j) arrow-key grid browsing moves GRID FOCUS only (7.6): no close, no commit ──

    [Fact]
    public void ArrowNav_InGrid_MovesGridFocus_DoesNotCloseOrCommit()
    {
        var (window, _) = WireWindow();
        var dp = NewWired(window);
        dp.SelectedDate = new DateTime(2026, 3, 15);
        dp.SimulatePopoverOpenForTest = true;
        dp.OnKeyDown(VirtualKeys.AltDown); // grid focused, focus on the 15th

        Assert.True(dp.GridFocusProxyForTest.OnKeyDown(VirtualKeys.Right)); // → 16th

        Assert.True(dp.IsOpen); // must NOT have closed on mere navigation
        Assert.Equal(new DateTime(2026, 3, 16), dp.CalendarForTest!.FocusedDate); // focus moved
        Assert.Equal(new DateTime(2026, 3, 15), dp.SelectedDate); // selection only via Enter/click now
    }

    // ── (j) typing while open live-updates the grid's displayed month, once the value composes ──

    [Fact]
    public void TypingWhileOpen_UpdatesDisplayedMonth_OnceValueComposes()
    {
        var (window, _) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5); // mouse open — field keeps focus

        dp.FieldForTest.SetActiveIndexForTest(0); // default pattern yyyy-MM-dd
        foreach (char c in "20260715")
            dp.FieldForTest.OnChar(c);

        Assert.Equal(new DateTime(2026, 7, 1), dp.CalendarForTest!.DisplayDate);
    }

    // ── (j) picking from the popover always clears invalid ──

    [Fact]
    public void Pick_FromPopover_ClearsInvalid()
    {
        var (window, _) = WireWindow();
        var dp = new DatePicker
        {
            MinDate = new DateTime(2026, 3, 1),
            MaxDate = new DateTime(2026, 3, 31),
            SelectedDate = new DateTime(2026, 6, 15), // outside range — marks invalid
        };
        dp.OwnerWindow = window;
        dp.FieldForTest.OwnerWindow = window;
        Assert.True(dp.FieldForTest.HasError);

        dp.SimulatePopoverOpenForTest = true;
        dp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5); // opens (mouse path)
        dp.CalendarForTest!.SelectedDate = new DateTime(2026, 3, 10); // a day pick

        Assert.False(dp.FieldForTest.HasError);
        Assert.Equal(new DateTime(2026, 3, 10), dp.SelectedDate);
        Assert.False(dp.IsOpen); // a mouse pick from the default (non-Alt+Down) state commits + closes
    }

    // ── (j) DR-24-style pin: focus returns to the FIELD on EVERY close path ──

    [Fact]
    public void Close_ViaMousePick_RestoresFocusToField_DR24()
    {
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.True(dp.IsOpen);

        router.SetFocus(null); // simulate focus having dropped away while the popover was open

        dp.CalendarForTest!.SelectedDate = new DateTime(2026, 3, 10);

        Assert.False(dp.IsOpen);
        Assert.Same(dp.FieldForTest, router.FocusedControl);
    }

    [Fact]
    public void Close_ViaEnterCommit_RestoresFocusToField_DR24()
    {
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.OnKeyDown(VirtualKeys.AltDown); // grid focused

        Assert.True(dp.GridFocusProxyForTest.OnKeyDown(VirtualKeys.Return));

        Assert.False(dp.IsOpen);
        Assert.Same(dp.FieldForTest, router.FocusedControl);
    }

    [Fact]
    public void Close_ViaEsc_RestoresFocusToField_DR24()
    {
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.OnKeyDown(VirtualKeys.AltDown);

        Assert.True(router.HandleKeyDown(0x1B));

        Assert.False(dp.IsOpen);
        Assert.Same(dp.FieldForTest, router.FocusedControl);
    }

    [Fact]
    public void Close_ViaClickAway_RestoresFocusToField_DR24()
    {
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.True(dp.IsOpen);

        router.SetFocus(null);

        // Click-away closes via the popup's own outside-click WM_LBUTTONDOWN detection — not
        // reachable without a real HWND; LogicalCloseForTest exercises the same LogicalClose()/
        // Closed path that real path funnels through (the EscapeDismissalTests MarkOpenForTest
        // convention).
        dp.PopoverForTest!.LogicalCloseForTest();

        Assert.False(dp.IsOpen);
        Assert.Same(dp.FieldForTest, router.FocusedControl);
    }

    [Fact]
    public void Close_ViaTriggerReclick_RestoresFocusToField_DR24()
    {
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.True(dp.IsOpen);

        router.SetFocus(null);

        dp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5); // click again — toggles closed

        Assert.False(dp.IsOpen);
        Assert.Same(dp.FieldForTest, router.FocusedControl);
    }

    // ── T-1.5: the popover now drives router focus, so a mouse-picked day must not disturb the field ──

    [Fact]
    public void MousePickedDay_LeavesTheFieldFocused_WithItsActiveSegmentIntact()
    {
        // Popover.FocusChild hands focus to the router, so a click inside the popup can now reach
        // the field's OnLostFocus/OnGotFocus pair where before focus never left the main window.
        // SegmentedDateTimeField.OnGotFocus re-seeds the active segment when IsFocusVisible, and
        // OnLostFocus finalizes a pending digit, so this pins that a mouse pick disturbs neither.
        // Calendar commits a clicked day inside OnMouseDown (Calendar.cs:1180 -> :1260), which closes
        // the popover BEFORE Popover's WM_LBUTTONDOWN calls FocusChild — that exact order is
        // reproduced here, since driving the real message needs a live popup HWND.
        var (window, router) = WireWindow();
        var dp = NewWired(window);
        dp.SimulatePopoverOpenForTest = true;
        dp.TriggerForTest.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.True(dp.IsOpen);
        Assert.Same(dp.FieldForTest, router.FocusedControl);

        dp.FieldForTest.SetActiveIndexForTest(2); // park on a segment that is NOT the default
        int activeBefore = dp.FieldForTest.ActiveIndexForTest;

        var calendar = dp.CalendarForTest!;
        calendar.SelectedDate = new DateTime(2026, 6, 15); // what the day cell's OnMouseDown does
        dp.PopoverForTest!.FocusChildForTest(calendar); // the FocusChild that follows it

        Assert.False(dp.IsOpen);
        Assert.Same(dp.FieldForTest, router.FocusedControl);
        Assert.Equal(activeBefore, dp.FieldForTest.ActiveIndexForTest);
        Assert.Equal(new DateTime(2026, 6, 15), dp.SelectedDate);

        // And no focus scope was stranded on the closed popover: with a scope still on the router,
        // traversal would be confined to the dead popup's content and never reach a window control.
        var elsewhere = new Button { Focusable = true };
        elsewhere.OwnerWindow = window;
        elsewhere.IsVisualNode = true;
        window.Add(elsewhere); // the DatePicker's own field stays parented to the DatePicker
        Assert.True(router.HandleTabKey(ctrl: false, shift: false));
        Assert.Same(elsewhere, router.FocusedControl);
    }
}
