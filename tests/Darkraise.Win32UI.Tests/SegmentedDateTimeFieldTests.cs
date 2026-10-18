namespace Darkraise.Win32UI.Tests;

using System;
using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 7.5a acceptance tests (a)-(h), per the 2026-07-13 datetime-segments design spec: pattern
/// derivation, the keyboard/digit-entry matrix, Up/Down wrap-vs-clamp, compose/validity, paint,
/// and focus-visible states — all HWND-free via direct handler calls, mirroring the InputOTP
/// precedent's testing style.
/// </summary>
[Collection("ThemeManager")]
public class SegmentedDateTimeFieldTests
{
    public SegmentedDateTimeFieldTests() => ThemeManager.Initialize();

    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkHome = 0x24;
    private const int VkEnd = 0x23;
    private const int VkBack = 0x08;
    private const int VkDelete = 0x2E;

    private static (Window Window, InputRouter Router) WireWindow()
    {
        var window = new Window { Width = 400, Height = 100 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    private static SegmentedDateTimeField NewField(Window window, string pattern = "yyyy-MM-dd")
    {
        var field = new SegmentedDateTimeField
        {
            IsVisualNode = true,
            Width = 300,
            Height = 32,
        };
        field.OwnerWindow = window;
        field.SetPattern(pattern);
        return field;
    }

    // ── (a) pattern → segments derivation ──

    [Fact]
    public void Pattern_InvariantCulture_MonthDayYear_SlashSeparators()
    {
        var (window, _) = WireWindow();
        var field = NewField(window, CultureInfo.InvariantCulture.DateTimeFormat.ShortDatePattern); // MM/dd/yyyy

        Assert.Equal(3, field.SegmentCountForTest);
        Assert.Equal(DateTimePartKind.Month, field.SegmentKindForTest(0));
        Assert.Equal(DateTimePartKind.Day, field.SegmentKindForTest(1));
        Assert.Equal(DateTimePartKind.Year, field.SegmentKindForTest(2));
        Assert.Equal("", field.SeparatorForTest(0));
        Assert.Equal("/", field.SeparatorForTest(1));
        Assert.Equal("/", field.SeparatorForTest(2));
        Assert.Equal("", field.SeparatorForTest(3));
    }

    [Fact]
    public void Pattern_DeDE_DayMonthYear_DotSeparators()
    {
        var (window, _) = WireWindow();
        var field = NewField(window, new CultureInfo("de-DE").DateTimeFormat.ShortDatePattern); // dd.MM.yyyy

        Assert.Equal(3, field.SegmentCountForTest);
        Assert.Equal(DateTimePartKind.Day, field.SegmentKindForTest(0));
        Assert.Equal(DateTimePartKind.Month, field.SegmentKindForTest(1));
        Assert.Equal(DateTimePartKind.Year, field.SegmentKindForTest(2));
        Assert.Equal(".", field.SeparatorForTest(1));
        Assert.Equal(".", field.SeparatorForTest(2));
    }

    [Fact]
    public void Pattern_IsoCustom_YearMonthDay_DashSeparators_YearIsFourDigits()
    {
        var (window, _) = WireWindow();
        var field = NewField(window, "yyyy-MM-dd");

        Assert.Equal(DateTimePartKind.Year, field.SegmentKindForTest(0));
        Assert.Equal(DateTimePartKind.Month, field.SegmentKindForTest(1));
        Assert.Equal(DateTimePartKind.Day, field.SegmentKindForTest(2));
        Assert.Equal(4, field.SegmentDigitWidthForTest(0));
        Assert.Equal(2, field.SegmentDigitWidthForTest(1));
        Assert.Equal(2, field.SegmentDigitWidthForTest(2));
        Assert.Equal("-", field.SeparatorForTest(1));
        Assert.Equal("-", field.SeparatorForTest(2));
    }

    [Fact]
    public void Pattern_WithTimeParts_ProducesHourMinuteSecondAmPm()
    {
        var (window, _) = WireWindow();
        var field = NewField(window, "hh:mm:ss tt");

        Assert.Equal(4, field.SegmentCountForTest);
        Assert.Equal(DateTimePartKind.Hour, field.SegmentKindForTest(0));
        Assert.Equal(DateTimePartKind.Minute, field.SegmentKindForTest(1));
        Assert.Equal(DateTimePartKind.Second, field.SegmentKindForTest(2));
        Assert.Equal(DateTimePartKind.AmPm, field.SegmentKindForTest(3));
        Assert.Equal(":", field.SeparatorForTest(1));
        Assert.Equal(":", field.SeparatorForTest(2));
        Assert.Equal(" ", field.SeparatorForTest(3));
    }

    [Fact]
    public void DisplayTextForTest_EmptyAmPmSegment_IsDashDash_NotPatternLetters()
    {
        // M3 (7.5b engine fix, ledgered from the 7.5a review): TimePicker's content contract
        // (date-time.md:152, "AM/PM segment shows -- when empty") wants "--" for an empty AM/PM
        // segment, unlike every other kind, which shows its own pattern letters (e.g. "dd").
        var (window, _) = WireWindow();
        var field = NewField(window, "hh:mm tt");

        Assert.Equal("--", field.DisplayTextForTest(2));
    }

    [Fact]
    public void Pattern_SingleLetterMonthDay_StillTwoDigitsWide()
    {
        // en-US's ShortDatePattern is "M/d/yyyy" — single letters — but a masked segment is always
        // a fixed 2/2/4-digit box (the anatomy's "dd/mm/yyyy" reference), never 1-digit.
        var (window, _) = WireWindow();
        var field = NewField(window, "M/d/yyyy");

        Assert.Equal(2, field.SegmentDigitWidthForTest(0));
        Assert.Equal(2, field.SegmentDigitWidthForTest(1));
        Assert.Equal(4, field.SegmentDigitWidthForTest(2));
    }

    // ── (b)/(c) keyboard + digit entry ──

    [Fact]
    public void Digit_FullDigitWidth_AlwaysAdvances_EvenIfNotForced()
    {
        var (window, router) = WireWindow();
        var field = NewField(window); // yyyy-MM-dd
        router.SetFocus(field, focusVisible: true); // active -> 0 (Year, first empty)

        router.HandleChar('1');
        router.HandleChar('2');
        router.HandleChar('0');
        router.HandleChar('3'); // 4 digits — Year always advances at full width regardless of value
        Assert.Equal(1203, field.SegmentValueForTest(0));
        Assert.Equal(1, field.ActiveIndexForTest);
    }

    [Fact]
    public void Digit_CannotStartValidLargerValue_AdvancesImmediately()
    {
        var (window, router) = WireWindow();
        var field = NewField(window);
        router.SetFocus(field, focusVisible: true);
        field.SetActiveIndexForTest(1); // Month (max 12)

        field.OnChar('4'); // no valid 2-digit month starts with 4 (40-49 > 12)
        Assert.Equal(4, field.SegmentValueForTest(1));
        Assert.Equal(2, field.ActiveIndexForTest); // advanced to Day
    }

    [Fact]
    public void Digit_AmbiguousFirstDigit_WaitsForSecond()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.SetActiveIndexForTest(1); // Month

        field.OnChar('1'); // 10, 11, 12 all valid — ambiguous
        Assert.Equal(1, field.ActiveIndexForTest);
        Assert.Equal(1, field.SegmentValueForTest(1));

        field.OnChar('1');
        Assert.Equal(11, field.SegmentValueForTest(1));
        Assert.Equal(2, field.ActiveIndexForTest); // now advances
    }

    [Fact]
    public void Digit_TypedSeparatorChar_FinalizesPendingAmbiguousDigit()
    {
        var (window, _) = WireWindow();
        var field = NewField(window); // yyyy-MM-dd
        field.SetActiveIndexForTest(1); // Month

        field.OnChar('1'); // ambiguous, waits
        Assert.Equal(1, field.ActiveIndexForTest);
        Assert.False(field.SegmentCompleteForTest(1)); // still pending

        field.OnChar('-'); // the pattern's own separator — a lone digit in a 2-digit box IS its value
        Assert.Equal(1, field.SegmentValueForTest(1));
        Assert.True(field.SegmentCompleteForTest(1)); // C1: finalized, not left dangling
        Assert.Equal(2, field.ActiveIndexForTest);
    }

    [Fact]
    public void Digit_ArrowMoveOff_FinalizesPendingAmbiguousDigit()
    {
        var (window, _) = WireWindow();
        var field = NewField(window); // yyyy-MM-dd
        field.SetActiveIndexForTest(1); // Month

        field.OnChar('1'); // ambiguous, waits
        field.OnKeyDown(VkRight); // move off with Right
        Assert.Equal(1, field.SegmentValueForTest(1));
        Assert.True(field.SegmentCompleteForTest(1)); // finalized on arrow move-off
    }

    [Fact]
    public void Digit_PartialYear_NotFinalizedOnMoveOff()
    {
        var (window, _) = WireWindow();
        var field = NewField(window); // yyyy-MM-dd
        field.SetActiveIndexForTest(0); // Year (4-digit)

        field.OnChar('2'); // a lone "2" is NOT a year
        field.OnKeyDown(VkRight);
        Assert.False(field.SegmentCompleteForTest(0)); // stays incomplete — never composes
    }

    [Fact]
    public void Arrows_MoveActiveSegment_ClampAtEdges()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);

        field.SetActiveIndexForTest(0);
        field.OnKeyDown(VkLeft);
        Assert.Equal(0, field.ActiveIndexForTest); // clamps, does not wrap

        field.OnKeyDown(VkRight);
        Assert.Equal(1, field.ActiveIndexForTest);
        field.OnKeyDown(VkEnd);
        Assert.Equal(2, field.ActiveIndexForTest);
        field.OnKeyDown(VkRight);
        Assert.Equal(2, field.ActiveIndexForTest); // clamps at the last segment
        field.OnKeyDown(VkHome);
        Assert.Equal(0, field.ActiveIndexForTest);
    }

    [Fact]
    public void Backspace_ClearsActiveThenMovesLeft()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.SetDate(new DateOnly(2026, 6, 15));
        field.SetActiveIndexForTest(2); // Day

        field.OnKeyDown(VkBack);
        Assert.Null(field.SegmentValueForTest(2));
        Assert.Equal(1, field.ActiveIndexForTest);

        field.OnKeyDown(VkBack);
        Assert.Null(field.SegmentValueForTest(1));
        Assert.Equal(0, field.ActiveIndexForTest);
    }

    [Fact]
    public void Delete_ClearsInPlace_DoesNotMove()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.SetDate(new DateOnly(2026, 6, 15));
        field.SetActiveIndexForTest(1);

        field.OnKeyDown(VkDelete);
        Assert.Null(field.SegmentValueForTest(1));
        Assert.Equal(1, field.ActiveIndexForTest);
    }

    [Fact]
    public void Delete_MidAmbiguousDigit_DoesNotLeaveStaleBuffer()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.SetActiveIndexForTest(1); // Month

        field.OnChar('1'); // ambiguous, buffered
        field.OnKeyDown(VkDelete); // clears the segment — must also drop the pending buffer
        field.OnChar('2'); // a fresh digit, not a continuation of the deleted "1"

        Assert.Equal(2, field.SegmentValueForTest(1));
    }

    // ── (d) Up/Down wrap (never carries) + Min/Max clamp on complete values ──

    [Fact]
    public void UpDown_WrapsWithinSegment_NeverCarriesToNeighbour()
    {
        var (window, _) = WireWindow();
        var field = NewField(window, "HH:mm");
        field.SetTime(new TimeOnly(9, 59));
        field.SetActiveIndexForTest(1); // minute

        field.OnKeyDown(VkUp); // 59 -> 00, never 10:00
        Assert.Equal(0, field.SegmentValueForTest(1));
        Assert.Equal(9, field.SegmentValueForTest(0));
    }

    [Fact]
    public void UpDown_WrapsDownFromEmpty_ToMaxOfRange()
    {
        var (window, _) = WireWindow();
        var field = NewField(window, "HH:mm");
        field.SetActiveIndexForTest(0);

        field.OnKeyDown(VkDown);
        Assert.Equal(23, field.SegmentValueForTest(0));
    }

    [Fact]
    public void UpDown_ClampsToMaxDate_WhenValueBecomesComplete()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.MaxDate = new DateOnly(2026, 3, 31);
        field.SetDate(new DateOnly(2026, 3, 31));
        field.SetActiveIndexForTest(0); // Year

        field.OnKeyDown(VkUp); // 2026 -> 2027, composed exceeds Max -> clamp to MaxDate exactly
        Assert.True(field.TryComposeDate(out var d));
        Assert.Equal(new DateOnly(2026, 3, 31), d);
        Assert.False(field.HasError);
    }

    [Fact]
    public void UpDown_ClampsToMinDate_WhenValueBecomesComplete()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.MinDate = new DateOnly(2026, 3, 1);
        field.SetDate(new DateOnly(2026, 3, 1));
        field.SetActiveIndexForTest(0); // Year

        field.OnKeyDown(VkDown); // 2026 -> 2025, below Min -> clamp to MinDate exactly
        Assert.True(field.TryComposeDate(out var d));
        Assert.Equal(new DateOnly(2026, 3, 1), d);
        Assert.False(field.HasError);
    }

    // ── (e) compose / validity — never coerce ──

    [Fact]
    public void Compose_Feb30_MarksDayInvalid_NeverCoerces()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.SetActiveIndexForTest(0);
        foreach (char c in "2026")
            field.OnChar(c);
        foreach (char c in "02")
            field.OnChar(c);
        foreach (char c in "30")
            field.OnChar(c);

        Assert.True(field.SegmentInvalidForTest(2)); // Day is the conventional offending part
        Assert.False(field.SegmentInvalidForTest(0));
        Assert.False(field.SegmentInvalidForTest(1));
        Assert.True(field.HasError);
        Assert.False(field.TryComposeDate(out _));
        Assert.Equal(30, field.SegmentValueForTest(2)); // never silently coerced to a valid day
    }

    [Fact]
    public void Compose_TypedOutOfRange_MarksInvalid_NeverClamps()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.MinDate = new DateOnly(2026, 3, 1);
        field.MaxDate = new DateOnly(2026, 3, 31);
        field.SetActiveIndexForTest(0);
        foreach (char c in "2026")
            field.OnChar(c);
        foreach (char c in "02")
            field.OnChar(c); // February — before MinDate's month
        foreach (char c in "15")
            field.OnChar(c);

        Assert.False(field.TryComposeDate(out _));
        Assert.True(field.HasError);
        Assert.Equal(2, field.SegmentValueForTest(1)); // typed value preserved, not clamped to March
    }

    [Fact]
    public void Compose_ClearingASegment_RevalidatesAndDropsStaleInvalidFlags()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.SetActiveIndexForTest(0);
        foreach (char c in "2026")
            field.OnChar(c);
        foreach (char c in "02")
            field.OnChar(c);
        foreach (char c in "30")
            field.OnChar(c);
        Assert.True(field.HasError);

        field.SetActiveIndexForTest(2);
        field.OnKeyDown(VkDelete); // clear the day — no longer a complete (or invalid) date
        Assert.False(field.HasError);
        Assert.False(field.SegmentInvalidForTest(2));
    }

    [Fact]
    public void Compose_PartialValue_NeverFlagsInvalid()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.SetActiveIndexForTest(0);
        foreach (char c in "2026")
            field.OnChar(c);
        foreach (char c in "02")
            field.OnChar(c);
        // Day left empty.

        Assert.False(field.HasError);
        Assert.False(field.TryComposeDate(out _));
    }

    // ── Time compose/decompose (proves the "one engine, three consumers" surface) ──

    [Fact]
    public void TimeCompose_RoundTrips_24Hour()
    {
        var (window, _) = WireWindow();
        var field = NewField(window, "HH:mm:ss");
        field.SetTime(new TimeOnly(14, 30, 5));
        Assert.True(field.TryComposeTime(out var t));
        Assert.Equal(new TimeOnly(14, 30, 5), t);
    }

    [Fact]
    public void TimeCompose_RoundTrips_12HourWithAmPm()
    {
        var (window, _) = WireWindow();
        var field = NewField(window, "hh:mm tt");
        field.SetTime(new TimeOnly(14, 30)); // 2:30 PM
        Assert.True(field.TryComposeTime(out var t));
        Assert.Equal(new TimeOnly(14, 30), t);
        Assert.Equal(1, field.SegmentValueForTest(2)); // AmPm index for PM
    }

    // ── (f) paint — per-segment runs, SelectionFill, cross-fade, invalid/empty colors ──

    [Fact]
    public void Paint_EmptySegments_ShowPatternLettersInSubtle()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        var ctx = new RecordingDrawingContext();

        field.OnPaintContent(ctx, new Rectangle(0, 0, field.Width, field.Height));

        var subtle = ThemeManager.Current.ForegroundSubtle;
        Assert.Contains(ctx.Texts, t => t.Text == "yyyy" && t.Color == subtle);
        Assert.Contains(ctx.Texts, t => t.Text == "mm" && t.Color == subtle);
        Assert.Contains(ctx.Texts, t => t.Text == "dd" && t.Color == subtle);
        Assert.Contains(ctx.Texts, t => t.Text == "-" && t.Color == subtle);
    }

    [Fact]
    public void Paint_EmptyAmPmSegment_ShowsDashDash_NotPatternLetters()
    {
        // M3: paint-level pin — the "tt" pattern letters must never reach the canvas for an
        // empty AM/PM segment; "--" renders in the same ForegroundSubtle as every other empty run.
        var (window, _) = WireWindow();
        var field = NewField(window, "hh:mm tt");
        var ctx = new RecordingDrawingContext();

        field.OnPaintContent(ctx, new Rectangle(0, 0, field.Width, field.Height));

        var subtle = ThemeManager.Current.ForegroundSubtle;
        Assert.Contains(ctx.Texts, t => t.Text == "--" && t.Color == subtle);
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "tt");
    }

    [Fact]
    public void Paint_FilledValidSegments_RenderForeground()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.SetDate(new DateOnly(2026, 3, 28));
        var ctx = new RecordingDrawingContext();

        field.OnPaintContent(ctx, new Rectangle(0, 0, field.Width, field.Height));

        var fg = ThemeManager.Current.Foreground;
        Assert.Contains(ctx.Texts, t => t.Text == "2026" && t.Color == fg);
        Assert.Contains(ctx.Texts, t => t.Text == "03" && t.Color == fg);
        Assert.Contains(ctx.Texts, t => t.Text == "28" && t.Color == fg);
    }

    [Fact]
    public void Paint_InvalidSegment_RendersDestructive()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.SetActiveIndexForTest(0);
        foreach (char c in "2026")
            field.OnChar(c);
        foreach (char c in "02")
            field.OnChar(c);
        foreach (char c in "30")
            field.OnChar(c);
        var ctx = new RecordingDrawingContext();

        field.OnPaintContent(ctx, new Rectangle(0, 0, field.Width, field.Height));

        Assert.Contains(ctx.Texts, t => t.Text == "30" && t.Color == ThemeManager.Current.Destructive.Base);
    }

    [Fact]
    public void Paint_ActiveSegment_WhenFocused_PaintsSelectionFillPill()
    {
        var (window, router) = WireWindow();
        var field = NewField(window);
        router.SetFocus(field, focusVisible: true); // settles instantly — no index change, no fade
        var ctx = new RecordingDrawingContext();

        field.OnPaintContent(ctx, new Rectangle(0, 0, field.Width, field.Height));

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color.A == ThemeManager.Current.SelectionFill.A);
    }

    [Fact]
    public void Paint_NotFocused_PaintsNoSelectionFill()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        var ctx = new RecordingDrawingContext();

        field.OnPaintContent(ctx, new Rectangle(0, 0, field.Width, field.Height));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect");
    }

    [Fact]
    public void HighlightFade_CrossesFromOldToNewSegment_OverMotionMicroMs()
    {
        using var scope = new MotionSettingsScope(true);
        var (window, router) = WireWindow();
        var field = NewField(window);
        router.SetFocus(field, focusVisible: true); // active = 0, settled

        field.SetActiveIndexForTest(1);
        Assert.Equal(0, field.HighlightFadeFromIndexForTest);
        Assert.True(field.HighlightFadeProgressForTest < 1f);

        field.TickForTest(45f); // halfway through the 90ms micro fade
        Assert.True(field.HighlightFadeProgressForTest is > 0f and < 1f);

        field.TickForTest(60f); // past the full duration
        Assert.Equal(-1, field.HighlightFadeFromIndexForTest);
        Assert.Equal(1f, field.HighlightFadeProgressForTest);
    }

    [Fact]
    public void HighlightFade_ReducedMotion_SnapsInstantly()
    {
        using var scope = new MotionSettingsScope(false);
        var (window, router) = WireWindow();
        var field = NewField(window);
        router.SetFocus(field, focusVisible: true);

        field.SetActiveIndexForTest(1);

        Assert.Equal(-1, field.HighlightFadeFromIndexForTest); // no fade ever started
        Assert.Equal(1f, field.HighlightFadeProgressForTest);
    }

    // ── (g) states: mouse-focus-no-ring vs keyboard-visible ring/halo; disabled ──

    [Fact]
    public void MouseFocus_SetsFocused_NotFocusVisible()
    {
        var (window, router) = WireWindow();
        var field = NewField(window);

        router.SetFocus(field, focusVisible: false);

        Assert.True(field.IsFocused);
        Assert.False(field.IsFocusVisible);
    }

    [Fact]
    public void KeyboardFocus_SetsFocusVisible()
    {
        var (window, router) = WireWindow();
        var field = NewField(window);

        router.SetFocus(field, focusVisible: true);

        Assert.True(field.IsFocused);
        Assert.True(field.IsFocusVisible);
    }

    [Fact]
    public void Disabled_IgnoresCharAndKeyInput()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.Enabled = false;

        field.OnChar('5');
        Assert.Null(field.SegmentValueForTest(0));
        Assert.False(field.OnKeyDown(VkRight));
    }

    // ── (h) one tab stop — no child controls, no per-segment focus ──

    [Fact]
    public void Engine_HasNoChildControls_SegmentsAreNotIndividuallyFocusable()
    {
        // Structural guarantee, not just behavioral: SegmentedDateTimeField derives from the plain
        // Control base (no ContainerControl/Children), so there is no possible child to Tab into.
        Assert.False(typeof(ContainerControl).IsAssignableFrom(typeof(SegmentedDateTimeField)));
    }

    [Fact]
    public void Tab_EntersOnFirstEmptySegment_WhenPartiallyFilled()
    {
        var (window, router) = WireWindow();
        var field = NewField(window);
        field.SetActiveIndexForTest(0);
        foreach (char c in "2026")
            field.OnChar(c); // Year filled, advances to Month
        foreach (char c in "03")
            field.OnChar(c); // Month filled, advances to Day — Day left empty

        var other = NewField(window);
        router.SetFocus(other, focusVisible: true);
        router.SetFocus(field, focusVisible: true); // Tab back onto the field

        Assert.Equal(2, field.ActiveIndexForTest); // Day — the first empty segment
    }

    [Fact]
    public void Tab_EntersOnFirstSegment_WhenComplete()
    {
        var (window, router) = WireWindow();
        var field = NewField(window);
        field.SetDate(new DateOnly(2026, 3, 28));
        field.SetActiveIndexForTest(2);

        var other = NewField(window);
        router.SetFocus(other, focusVisible: true);
        router.SetFocus(field, focusVisible: true);

        Assert.Equal(0, field.ActiveIndexForTest);
    }

    // ── Mouse hit-testing ──

    [Fact]
    public void MouseDown_OnASegmentGlyph_SetsThatSegmentActive()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);
        field.SetDate(new DateOnly(2026, 3, 28));
        var (x, w) = field.SegmentRectForTest(1); // Month

        field.OnMouseDown(MouseButton.Left, (int)(x + w / 2), 10);

        Assert.Equal(1, field.ActiveIndexForTest);
    }

    [Fact]
    public void MouseDown_OutsideAnySegment_FocusesFirstEmpty()
    {
        var (window, _) = WireWindow();
        var field = NewField(window);

        field.OnMouseDown(MouseButton.Left, 5000, 10);

        Assert.Equal(0, field.ActiveIndexForTest); // nothing filled — first empty is index 0
    }

    [Fact]
    public void MouseDown_WithPadding_OnThePaintedSegment_SetsThatSegmentActive()
    {
        var (window, _) = WireWindow();
        var field = new SegmentedDateTimeField
        {
            IsVisualNode = true,
            Width = 300,
            Height = 32,
            Padding = new Padding(80, 0, 0, 0),
        };
        field.OwnerWindow = window;
        field.SetPattern("yyyy-MM-dd");
        field.SetDate(new DateOnly(2026, 3, 28));
        var ctx = new RecordingDrawingContext();

        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(field, ctx, field.Width, field.Height);

        var month = Assert.Single(ctx.Texts, t => t.Text == "03");
        Assert.Equal(month.X, field.SegmentRectForTest(1).X, 2);
        field.OnMouseDown(MouseButton.Left, (int)month.X + 2, 16);
        Assert.Equal(1, field.ActiveIndexForTest);
    }

    [Fact]
    public void Measure_WithPadding_GrowsByTheInsets()
    {
        var plain = new SegmentedDateTimeField().MeasureOverride(new Size(400, 100));

        var padded = new SegmentedDateTimeField { Padding = new Padding(80, 3, 5, 4) }.MeasureOverride(new Size(400, 100));

        Assert.Equal(plain.Width + 85, padded.Width);
        Assert.Equal(plain.Height + 7, padded.Height);
    }
}
