namespace Darkraise.Win32UI.Tests;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Calendar = Darkraise.Win32UI.Controls.Calendar;

/// <summary>
/// Task 7.6 acceptance tests per the 2026-07-13 calendar-range design spec: (a) the range
/// pending-endpoint machine, (b) one-band-per-row-run paint, (c) the grid-focus keyboard matrix,
/// (d) DR-35 Today navigation, (e) §M#26 outline-survives-hover, (f) §M#27 year/decade bounds.
/// All HWND-free: handlers are driven directly and paint is asserted via the recording context.
/// March 2026 is the fixture month — the 1st falls on a Sunday, so with the default
/// FirstDayOfWeek the grid starts at offset 0 and rows split cleanly at 1-7 / 8-14 / 15-21 / ...
/// </summary>
[Collection("ThemeManager")]
public class CalendarRangeFocusTests
{
    public CalendarRangeFocusTests() => ThemeManager.Initialize();

    private const int W = 276;
    private const int H = 328;
    private const int CellSize = 36;
    private const int GridLeft = 12; // 1 + (274 - 7*36) / 2
    private const int GridTop = 65; // 1 + 36 (header) + 28 (weekday row)
    private const float FaceSize = 32f; // CellSize - 4
    private const int HeaderMidY = 19;

    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;
    private const int VkSpace = 0x20;
    private const int VkPageUp = 0x21;
    private const int VkPageDown = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;

    private static readonly DateTime March = new(2026, 3, 1);

    private static Calendar Arrange(Action<Calendar>? configure = null)
    {
        var cal = new Calendar();

        // Pinned, not inherited. Every offset in this fixture is computed from March 2026 starting
        // its grid at column 0, which holds only when the week starts on Sunday — and
        // Calendar.FirstDayOfWeek otherwise falls back to the machine's culture
        // (Calendar.cs:125-127). On a Monday-first culture the whole grid shifts one column and
        // three of these tests fail for the machine's locale rather than for anything in the code.
        cal.FirstDayOfWeek = DayOfWeek.Sunday;
        configure?.Invoke(cal);
        cal.IsVisualNode = true;
        cal.ArrangeOverride(new Rectangle(0, 0, W, H));
        return cal;
    }

    private static RecordingDrawingContext Render(Calendar cal)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cal, ctx, W, H);
        return ctx;
    }

    private static (int Row, int Col) CellOf(Calendar cal, DateTime date)
    {
        int startOffset = ((int)new DateTime(date.Year, date.Month, 1).DayOfWeek - (int)cal.FirstDayOfWeek + 7) % 7;
        int gridIndex = startOffset + date.Day - 1;
        return (gridIndex / 7, gridIndex % 7);
    }

    private static (int X, int Y) DayCenter(Calendar cal, DateTime date)
    {
        var (row, col) = CellOf(cal, date);
        return (GridLeft + col * CellSize + CellSize / 2, GridTop + row * CellSize + CellSize / 2);
    }

    private static (float X, float Y) FaceTopLeft(Calendar cal, DateTime date)
    {
        var (row, col) = CellOf(cal, date);
        return (GridLeft + col * CellSize + 2f, GridTop + row * CellSize + 2f);
    }

    private static void ClickDay(Calendar cal, DateTime date)
    {
        var (x, y) = DayCenter(cal, date);
        cal.OnMouseDown(MouseButton.Left, x, y);
    }

    private static void HoverDay(Calendar cal, DateTime date)
    {
        var (x, y) = DayCenter(cal, date);
        cal.OnMouseMove(x, y);
    }

    /// <summary>Center of tile <paramref name="index"/> in the Year/Decade 4x3 grid.</summary>
    private static (int X, int Y) TileCenter(int index)
    {
        float cellW = 274f / 4f;
        float cellH = (326f - 36f - 36f - 8f) / 3f; // content minus footer, header, gap
        float gridTop = 1 + 36 + 8;
        int col = index % 4;
        int row = index / 4;
        return ((int)(1 + col * cellW + cellW / 2), (int)(gridTop + row * cellH + cellH / 2));
    }

    private static Color Dim45(Color c) => c.WithAlpha((byte)(c.A * 0.45f));

    // ── (a) the range pending-endpoint machine ──

    [Fact]
    public void Range_FirstPress_SetsPendingStart_NoSelectedDateWrite()
    {
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
        });
        var events = new List<(DateTime? Start, DateTime? End)>();
        cal.RangeChanged += (s, e) => events.Add((s, e));

        ClickDay(cal, new DateTime(2026, 3, 10));

        Assert.Equal(new DateTime(2026, 3, 10), cal.RangeStart);
        Assert.Null(cal.RangeEnd);
        Assert.True(cal.IsRangePendingForTest);
        Assert.Null(cal.SelectedDate);
        Assert.Equal([(new DateTime(2026, 3, 10), null)], events);
    }

    [Fact]
    public void Range_SecondPressEarlierDay_CommitsNormalized()
    {
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
        });

        ClickDay(cal, new DateTime(2026, 3, 10));
        ClickDay(cal, new DateTime(2026, 3, 5));

        Assert.Equal(new DateTime(2026, 3, 5), cal.RangeStart);
        Assert.Equal(new DateTime(2026, 3, 10), cal.RangeEnd);
        Assert.False(cal.IsRangePendingForTest);
    }

    [Fact]
    public void Range_ThirdPress_StartsNewRange()
    {
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
        });
        ClickDay(cal, new DateTime(2026, 3, 5));
        ClickDay(cal, new DateTime(2026, 3, 10));

        ClickDay(cal, new DateTime(2026, 3, 20));

        Assert.Equal(new DateTime(2026, 3, 20), cal.RangeStart);
        Assert.Null(cal.RangeEnd);
        Assert.True(cal.IsRangePendingForTest);
    }

    [Fact]
    public void Range_EscWithPending_CancelsToStartOnly_ReturnsTrueExactlyThen()
    {
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
        });
        ClickDay(cal, new DateTime(2026, 3, 10));
        Assert.True(cal.IsRangePendingForTest);

        Assert.True(cal.HandleKeyForTest(VkEscape)); // consumes: the 4.3 Esc stack must not also see it

        Assert.Equal(new DateTime(2026, 3, 10), cal.RangeStart);
        Assert.Null(cal.RangeEnd);
        Assert.False(cal.IsRangePendingForTest);

        Assert.False(cal.HandleKeyForTest(VkEscape)); // nothing pending anymore — Esc bubbles
    }

    [Fact]
    public void Esc_WithoutPending_ReturnsFalse_EvenWithCompleteRange()
    {
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
        });
        Assert.False(cal.HandleKeyForTest(VkEscape));

        ClickDay(cal, new DateTime(2026, 3, 5));
        ClickDay(cal, new DateTime(2026, 3, 10));
        Assert.False(cal.HandleKeyForTest(VkEscape));
    }

    [Fact]
    public void NoneMode_ClickEnterSpace_AllInert()
    {
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.None;
            c.DisplayDate = March;
        });

        ClickDay(cal, new DateTime(2026, 3, 10));
        Assert.Null(cal.SelectedDate);
        Assert.Null(cal.RangeStart);

        cal.FocusedDate = new DateTime(2026, 3, 10);
        Assert.False(cal.HandleKeyForTest(VkReturn));
        Assert.False(cal.HandleKeyForTest(VkSpace));
        Assert.Null(cal.SelectedDate);
    }

    [Fact]
    public void SingleMode_ClickSelects_Unchanged()
    {
        var cal = Arrange(c => c.DisplayDate = March);
        ClickDay(cal, new DateTime(2026, 3, 15));
        Assert.Equal(new DateTime(2026, 3, 15), cal.SelectedDate);
        Assert.Null(cal.RangeStart);
    }

    [Fact]
    public void Range_EnterEnter_RunsTwoPressMachine()
    {
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
        });
        cal.FocusedDate = new DateTime(2026, 3, 10);

        Assert.True(cal.HandleKeyForTest(VkReturn));
        Assert.True(cal.IsRangePendingForTest);

        cal.HandleKeyForTest(VkRight);
        cal.HandleKeyForTest(VkRight);
        Assert.True(cal.HandleKeyForTest(VkReturn));

        Assert.Equal(new DateTime(2026, 3, 10), cal.RangeStart);
        Assert.Equal(new DateTime(2026, 3, 12), cal.RangeEnd);
        Assert.False(cal.IsRangePendingForTest);
    }

    // ── (b) band paint: one rounded fill per row-run, endpoint solids, preview ──

    [Fact]
    public void RangeBand_MultiRow_OneFillPerRowRun_NoPerCellFills()
    {
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
            c.RangeStart = new DateTime(2026, 3, 5);
            c.RangeEnd = new DateTime(2026, 3, 20);
        });
        var ctx = Render(cal);
        var fill = ThemeManager.Current.SelectionFill;

        // 5..20 spans rows 0 (5-7), 1 (8-14), 2 (15-20) → exactly three run fills, nothing else
        // painted in SelectionFill (no per-cell fills, no rectangles, no paths).
        var bands = ctx.Rects.Where(r => r.Color == fill).ToList();
        Assert.Equal(3, bands.Count);
        Assert.All(bands, b => Assert.Equal("FillRoundedRect", b.Op));

        // Runs span edge-to-edge through the gutters: width = (cells-1)*pitch + face.
        var widths = bands.Select(b => b.W).OrderBy(w => w).ToArray();
        Assert.Equal([2 * CellSize + FaceSize, 5 * CellSize + FaceSize, 6 * CellSize + FaceSize], widths);

        // The full-week run (8-14, row 1) starts at the row's first face edge and is face-high.
        var full = Assert.Single(bands, b => b.W == 6 * CellSize + FaceSize);
        Assert.Equal(GridLeft + 2f, full.X);
        Assert.Equal(GridTop + CellSize + 2f, full.Y);
        Assert.Equal(FaceSize, full.H);

        // Caps clamp to run-height/2.
        float expectedRadius = MathF.Min(ThemeManager.Current.RadiusMd, FaceSize / 2f);
        Assert.All(bands, b => Assert.Equal(expectedRadius, b.Radius));
    }

    [Fact]
    public void RangeEndpoints_SolidPrimary_OuterCornersOnly_OnColorNumerals()
    {
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
            c.RangeStart = new DateTime(2026, 3, 5);
            c.RangeEnd = new DateTime(2026, 3, 20);
        });
        var ctx = Render(cal);
        var tokens = ThemeManager.Current;

        // Outer-corners-only rounding is non-uniform, so endpoint fills route through FillPath.
        var endpoints = ctx.Rects.Where(r => r.Op == "FillPath" && r.Color == tokens.Primary.Base).ToList();
        Assert.Equal(2, endpoints.Count);

        var (sx, sy) = FaceTopLeft(cal, new DateTime(2026, 3, 5));
        var (ex, ey) = FaceTopLeft(cal, new DateTime(2026, 3, 20));
        Assert.Contains(endpoints, r => r.X == sx && r.Y == sy && r.W == FaceSize && r.H == FaceSize);
        Assert.Contains(endpoints, r => r.X == ex && r.Y == ey && r.W == FaceSize && r.H == FaceSize);

        // Endpoint numerals on-color; interior numerals Foreground.
        Assert.Contains(ctx.Texts, t => t.Text == "5" && t.Color == tokens.Primary.Foreground);
        Assert.Contains(ctx.Texts, t => t.Text == "20" && t.Color == tokens.Primary.Foreground);
        Assert.Contains(ctx.Texts, t => t.Text == "10" && t.Color == tokens.Foreground);
    }

    [Fact]
    public void RangePreview_BandToHoveredDay_WithBorderFocusOutline_TracksInstantly()
    {
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
        });
        ClickDay(cal, new DateTime(2026, 3, 10)); // pending start
        HoverDay(cal, new DateTime(2026, 3, 14));

        var ctx = Render(cal);
        var tokens = ThemeManager.Current;

        // One preview band 10 → 14 (single row run: 5 cells).
        var band = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);
        Assert.Equal(GridLeft + 2 * CellSize + 2f, band.X);
        Assert.Equal(4 * CellSize + FaceSize, band.W);

        // Hovered face: 1px BorderFocus outline, no hover fill.
        var (hx, hy) = FaceTopLeft(cal, new DateTime(2026, 3, 14));
        Assert.Single(
            ctx.Rects,
            r => r.Op == "DrawRoundedRect" && r.Color == tokens.BorderFocus && r.Thickness == 1f && r.X == hx && r.Y == hy
        );
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Surface2 && r.X == hx && r.Y == hy);

        // Preview tracks the pointer instantly — a new hover repaints the new geometry at once.
        HoverDay(cal, new DateTime(2026, 3, 12));
        var ctx2 = Render(cal);
        var band2 = Assert.Single(ctx2.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);
        Assert.Equal(2 * CellSize + FaceSize, band2.W);
    }

    [Fact]
    public void Range_PendingWithoutHover_PaintsStartAsUniformSolid_NoBand()
    {
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
        });
        ClickDay(cal, new DateTime(2026, 3, 10));
        cal.OnMouseLeave();

        var ctx = Render(cal);
        var tokens = ThemeManager.Current;

        // Degenerate range: the start pill alone (uniform corners → plain rounded fill), no band.
        var (sx, sy) = FaceTopLeft(cal, new DateTime(2026, 3, 10));
        Assert.Single(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.Color == tokens.Primary.Base && r.X == sx && r.Y == sy && r.W == FaceSize
        );
        Assert.DoesNotContain(ctx.Rects, r => r.Color == tokens.SelectionFill);
    }

    // ── (c) grid-focus keyboard matrix ──

    [Fact]
    public void ArrowRight_MovesFocus_NotSelection()
    {
        var cal = Arrange(c => c.DisplayDate = March);
        cal.FocusedDate = new DateTime(2026, 3, 10);
        int selectionChanges = 0;
        cal.SelectedDateChanged += _ => selectionChanges++;

        Assert.True(cal.HandleKeyForTest(VkRight));

        Assert.Equal(new DateTime(2026, 3, 11), cal.FocusedDate);
        Assert.Null(cal.SelectedDate);
        Assert.Equal(0, selectionChanges);
    }

    [Fact]
    public void ArrowDown_MovesFocusPlusSeven()
    {
        var cal = Arrange(c => c.DisplayDate = March);
        cal.FocusedDate = new DateTime(2026, 3, 10);

        Assert.True(cal.HandleKeyForTest(VkDown));
        Assert.Equal(new DateTime(2026, 3, 17), cal.FocusedDate);

        Assert.True(cal.HandleKeyForTest(VkUp));
        Assert.Equal(new DateTime(2026, 3, 10), cal.FocusedDate);
    }

    [Fact]
    public void Arrows_AutoPageAcrossMonthBoundary()
    {
        var cal = Arrange(c => c.DisplayDate = March);
        cal.FocusedDate = new DateTime(2026, 3, 31);

        Assert.True(cal.HandleKeyForTest(VkRight));

        Assert.Equal(new DateTime(2026, 4, 1), cal.FocusedDate);
        Assert.Equal(new DateTime(2026, 4, 1), cal.DisplayDate);
    }

    [Fact]
    public void Arrows_BlockedOutsideMinMax()
    {
        var cal = Arrange(c =>
        {
            c.DisplayDate = March;
            c.MinDate = new DateTime(2026, 3, 10);
        });
        cal.FocusedDate = new DateTime(2026, 3, 10);

        Assert.True(cal.HandleKeyForTest(VkLeft)); // consumed but no move

        Assert.Equal(new DateTime(2026, 3, 10), cal.FocusedDate);
    }

    [Fact]
    public void HomeEnd_JumpToWeekFirstAndLast()
    {
        var cal = Arrange(c => c.DisplayDate = March);
        cal.FocusedDate = new DateTime(2026, 3, 11); // Wednesday, week of Mar 8-14

        Assert.True(cal.HandleKeyForTest(VkHome));
        Assert.Equal(new DateTime(2026, 3, 8), cal.FocusedDate);

        Assert.True(cal.HandleKeyForTest(VkEnd));
        Assert.Equal(new DateTime(2026, 3, 14), cal.FocusedDate);
    }

    [Fact]
    public void PageDown_MovesFocusOneMonth_ClampsDayOfMonth()
    {
        var cal = Arrange(c => c.DisplayDate = March);
        cal.FocusedDate = new DateTime(2026, 3, 31);

        Assert.True(cal.HandleKeyForTest(VkPageDown));

        Assert.Equal(new DateTime(2026, 4, 30), cal.FocusedDate);
        Assert.Equal(new DateTime(2026, 4, 1), cal.DisplayDate);
    }

    [Fact]
    public void ShiftPageUpDown_MovesFocusOneYear()
    {
        var cal = Arrange(c => c.DisplayDate = March);
        cal.FocusedDate = new DateTime(2026, 3, 10);

        Assert.True(cal.HandleKeyForTest(VkPageDown, shift: true));
        Assert.Equal(new DateTime(2027, 3, 10), cal.FocusedDate);

        Assert.True(cal.HandleKeyForTest(VkPageUp, shift: true));
        Assert.Equal(new DateTime(2026, 3, 10), cal.FocusedDate);
    }

    [Fact]
    public void EnterAndSpace_SelectFocusedDay_SingleMode()
    {
        var cal = Arrange(c => c.DisplayDate = March);
        cal.FocusedDate = new DateTime(2026, 3, 12);
        Assert.True(cal.HandleKeyForTest(VkReturn));
        Assert.Equal(new DateTime(2026, 3, 12), cal.SelectedDate);

        var cal2 = Arrange(c => c.DisplayDate = March);
        cal2.FocusedDate = new DateTime(2026, 3, 13);
        Assert.True(cal2.HandleKeyForTest(VkSpace));
        Assert.Equal(new DateTime(2026, 3, 13), cal2.SelectedDate);
    }

    [Fact]
    public void CtrlUp_ZoomsOut_FocusPreserved()
    {
        var cal = Arrange(c => c.DisplayDate = March);
        cal.FocusedDate = new DateTime(2026, 3, 10);

        Assert.True(cal.HandleKeyForTest(VkUp, ctrl: true));
        Assert.Equal(CalendarDisplayMode.Year, cal.DisplayMode);
        Assert.Equal(new DateTime(2026, 3, 10), cal.FocusedDate);

        Assert.True(cal.HandleKeyForTest(VkUp, ctrl: true));
        Assert.Equal(CalendarDisplayMode.Decade, cal.DisplayMode);
        Assert.Equal(new DateTime(2026, 3, 10), cal.FocusedDate);
    }

    [Fact]
    public void EnterOnYearTile_ZoomsIn_FocusPreservedOnChosenPeriod()
    {
        var cal = Arrange(c =>
        {
            c.DisplayDate = March;
            c.DisplayMode = CalendarDisplayMode.Year;
        });
        cal.FocusedDate = new DateTime(2026, 3, 10);

        Assert.True(cal.HandleKeyForTest(VkRight)); // → April tile, day carried
        Assert.Equal(new DateTime(2026, 4, 10), cal.FocusedDate);

        Assert.True(cal.HandleKeyForTest(VkReturn));

        Assert.Equal(CalendarDisplayMode.Month, cal.DisplayMode);
        Assert.Equal(new DateTime(2026, 4, 1), cal.DisplayDate);
        Assert.Equal(new DateTime(2026, 4, 10), cal.FocusedDate);
    }

    [Fact]
    public void EnterOnDecadeTile_ZoomsIn_FocusPreserved()
    {
        var cal = Arrange(c =>
        {
            c.DisplayDate = March;
            c.DisplayMode = CalendarDisplayMode.Decade;
        });
        cal.FocusedDate = new DateTime(2026, 3, 10);

        Assert.True(cal.HandleKeyForTest(VkRight)); // → 2027 tile
        Assert.Equal(new DateTime(2027, 3, 10), cal.FocusedDate);

        Assert.True(cal.HandleKeyForTest(VkReturn));

        Assert.Equal(CalendarDisplayMode.Year, cal.DisplayMode);
        Assert.Equal(2027, cal.DisplayDate.Year);
        Assert.Equal(new DateTime(2027, 3, 10), cal.FocusedDate);
    }

    [Fact]
    public void ChevronPaging_KeepsFocusOnEquivalentCell()
    {
        var cal = Arrange(c => c.DisplayDate = March);
        cal.FocusedDate = new DateTime(2026, 3, 31);

        cal.OnMouseDown(MouseButton.Left, 24, HeaderMidY); // prev chevron

        Assert.Equal(new DateTime(2026, 2, 1), cal.DisplayDate);
        Assert.Equal(new DateTime(2026, 2, 28), cal.FocusedDate); // same day-of-month, clamped
    }

    [Fact]
    public void FocusVisible_PaintsFaceOutlineAndHalo_NotContainerRing()
    {
        var cal = Arrange(c => c.DisplayDate = March);
        cal.FocusedDate = new DateTime(2026, 3, 10);
        cal.IsFocusVisible = true;

        var ctx = Render(cal);
        var tokens = ThemeManager.Current;
        var halo = tokens.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        var (fx, fy) = FaceTopLeft(cal, new DateTime(2026, 3, 10));

        Assert.Contains(
            ctx.Rects,
            r => r.Op == "DrawRoundedRect" && r.Color == tokens.BorderFocus && r.Thickness == 1f && r.X == fx && r.Y == fy
        );
        Assert.Contains(
            ctx.Rects,
            r =>
                r.Op == "DrawRoundedRect"
                && r.Color == halo
                && r.Thickness == ThemeTokens.FocusHaloWidth
                && r.X == fx - 2f
                && r.Y == fy - 2f
        );

        // Grid focus replaces the container-level focus ring — no halo at control bounds.
        Assert.DoesNotContain(ctx.Rects, r => r.Color == halo && r.W > W - 10);
    }

    [Fact]
    public void FocusRing_AbsentWithoutFocusVisible()
    {
        var cal = Arrange(c => c.DisplayDate = March);
        cal.FocusedDate = new DateTime(2026, 3, 10);

        var ctx = Render(cal);
        var tokens = ThemeManager.Current;
        var halo = tokens.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));

        Assert.DoesNotContain(ctx.Rects, r => r.Color == halo);
    }

    // ── (e) §M#26: year/decade current-period outline survives hover ──

    [Fact]
    public void YearView_HoveredCurrentMonthTile_PaintsHoverFillAndOutline()
    {
        var today = DateTime.Today;
        var cal = Arrange(c =>
        {
            c.DisplayMode = CalendarDisplayMode.Year;
            c.DisplayDate = new DateTime(today.Year, 1, 1);
        });
        var (x, y) = TileCenter(today.Month - 1);
        cal.OnMouseMove(x, y);

        var ctx = Render(cal);
        var tokens = ThemeManager.Current;

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Surface2 && r.W is > 50 and < 70);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.Primary.Base && r.Thickness == 1f);
    }

    [Fact]
    public void DecadeView_HoveredCurrentYearTile_PaintsHoverFillAndOutline()
    {
        var today = DateTime.Today;
        var cal = Arrange(c =>
        {
            c.DisplayMode = CalendarDisplayMode.Decade;
            c.DisplayDate = new DateTime(today.Year, 1, 1);
        });
        int decadeStart = today.Year / 10 * 10;
        var (x, y) = TileCenter(today.Year - (decadeStart - 1));
        cal.OnMouseMove(x, y);

        var ctx = Render(cal);
        var tokens = ThemeManager.Current;

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Surface2 && r.W is > 50 and < 70);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.Primary.Base && r.Thickness == 1f);
    }

    // ── (f) §M#27: year/decade Min/Max bounds ──

    [Fact]
    public void YearView_OutOfRangeTile_Disabled45_NoHover_NotClickable()
    {
        var cal = Arrange(c =>
        {
            c.Culture = CultureInfo.GetCultureInfo("en-US");
            c.DisplayMode = CalendarDisplayMode.Year;
            c.DisplayDate = new DateTime(2026, 6, 1);
            c.MinDate = new DateTime(2026, 3, 1);
            c.MaxDate = new DateTime(2026, 9, 30);
        });
        var tokens = ThemeManager.Current;

        var ctx = Render(cal);
        Assert.Contains(ctx.Texts, t => t.Text == "Jan" && t.Color == Dim45(tokens.Foreground));
        Assert.Contains(ctx.Texts, t => t.Text == "Dec" && t.Color == Dim45(tokens.Foreground));
        Assert.Contains(ctx.Texts, t => t.Text == "May" && t.Color == tokens.Foreground);

        var (jx, jy) = TileCenter(0); // Jan
        cal.OnMouseMove(jx, jy);
        var hoverCtx = Render(cal);
        Assert.DoesNotContain(
            hoverCtx.Rects,
            r => r.Op == "FillRoundedRect" && r.Color == tokens.Surface2 && r.W is > 50 and < 70
        );

        cal.OnMouseDown(MouseButton.Left, jx, jy);
        Assert.Equal(CalendarDisplayMode.Year, cal.DisplayMode);
        Assert.Equal(new DateTime(2026, 6, 1), cal.DisplayDate);

        var (mx, my) = TileCenter(4); // May — in range, still clickable
        cal.OnMouseDown(MouseButton.Left, mx, my);
        Assert.Equal(CalendarDisplayMode.Month, cal.DisplayMode);
        Assert.Equal(new DateTime(2026, 5, 1), cal.DisplayDate);
    }

    [Fact]
    public void DecadeView_OutOfRangeYear_Disabled45_NotClickable()
    {
        var cal = Arrange(c =>
        {
            c.DisplayMode = CalendarDisplayMode.Decade;
            c.DisplayDate = new DateTime(2026, 6, 1);
            c.MinDate = new DateTime(2024, 1, 1);
            c.MaxDate = new DateTime(2027, 12, 31);
        });
        var tokens = ThemeManager.Current;

        var ctx = Render(cal);
        Assert.Contains(ctx.Texts, t => t.Text == "2022" && t.Color == Dim45(tokens.Foreground));
        Assert.Contains(ctx.Texts, t => t.Text == "2025" && t.Color == tokens.Foreground);

        var (bx, by) = TileCenter(3); // 2022 (tiles 2019..2030)
        cal.OnMouseDown(MouseButton.Left, bx, by);
        Assert.Equal(CalendarDisplayMode.Decade, cal.DisplayMode);
        Assert.Equal(new DateTime(2026, 6, 1), cal.DisplayDate);

        var (gx, gy) = TileCenter(6); // 2025 — in range
        cal.OnMouseDown(MouseButton.Left, gx, gy);
        Assert.Equal(CalendarDisplayMode.Year, cal.DisplayMode);
        Assert.Equal(2025, cal.DisplayDate.Year);
    }

    [Fact]
    public void Chevrons_DisabledWhenNavWouldPassBounds_AllViews()
    {
        var tokens = ThemeManager.Current;
        var dim = Dim45(tokens.Foreground);

        // Month view: prev gated at MinDate's month.
        var month = Arrange(c =>
        {
            c.DisplayDate = March;
            c.MinDate = new DateTime(2026, 3, 1);
        });
        month.OnMouseDown(MouseButton.Left, 24, HeaderMidY);
        Assert.Equal(March, month.DisplayDate);
        var monthCtx = Render(month);
        Assert.Contains(monthCtx.Rects, r => r.Op == "StrokePath" && r.Color == dim);

        // Year view: prev gated at MinDate's year.
        var year = Arrange(c =>
        {
            c.DisplayMode = CalendarDisplayMode.Year;
            c.DisplayDate = new DateTime(2026, 6, 1);
            c.MinDate = new DateTime(2026, 1, 1);
        });
        year.OnMouseDown(MouseButton.Left, 24, HeaderMidY);
        Assert.Equal(2026, year.DisplayDate.Year);
        var yearCtx = Render(year);
        Assert.Contains(yearCtx.Rects, r => r.Op == "StrokePath" && r.Color == dim);

        // Year view: hover on a disabled chevron paints no plate.
        year.OnMouseMove(24, HeaderMidY);
        var yearHover = Render(year);
        Assert.DoesNotContain(yearHover.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Surface2 && r.W == 24);

        // Decade view: prev gated when the previous decade lies fully below MinDate.
        var decade = Arrange(c =>
        {
            c.DisplayMode = CalendarDisplayMode.Decade;
            c.DisplayDate = new DateTime(2026, 6, 1);
            c.MinDate = new DateTime(2020, 1, 1);
        });
        decade.OnMouseDown(MouseButton.Left, 24, HeaderMidY);
        Assert.Equal(2026, decade.DisplayDate.Year);
        var decadeCtx = Render(decade);
        Assert.Contains(decadeCtx.Rects, r => r.Op == "StrokePath" && r.Color == dim);
    }

    // ── selection-fill motion: 90ms micro tempo off the motion tokens ──

    [Fact]
    public void SelectionFade_RunsAtMicroTempo()
    {
        using var scope = new MotionSettingsScope(true);
        var window = new Window { Width = 400, Height = 400 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
        });
        cal.OwnerWindow = window;

        ClickDay(cal, new DateTime(2026, 3, 10));
        Assert.True(cal.SelectionFadeProgressForTest < 1f);

        cal.TickForTest(45f); // halfway through the 90ms micro fade
        Assert.InRange(cal.SelectionFadeProgressForTest, 0.01f, 0.999f);

        cal.TickForTest(60f); // past the full duration
        Assert.Equal(1f, cal.SelectionFadeProgressForTest);
    }

    [Fact]
    public void SelectionFade_ReducedMotion_SnapsInstantly()
    {
        using var scope = new MotionSettingsScope(false);
        var window = new Window { Width = 400, Height = 400 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
        });
        cal.OwnerWindow = window;

        ClickDay(cal, new DateTime(2026, 3, 10));

        Assert.Equal(1f, cal.SelectionFadeProgressForTest);
    }

    // ── (g) TodaySelectsDate opt-in: Today reuses the range click machine ──

    private const int FooterTop = 1 + 326 - 36; // 291
    private const int FooterMidY = FooterTop + 18; // 309
    private const int TodayCenterX = W / 2; // 138

    [Fact]
    public void TodayButton_WithTodaySelectsDate_RangeMode_FirstPress_MatchesTodayCellClick()
    {
        var today = DateTime.Today;

        var viaButton = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
            c.TodaySelectsDate = true;
        });
        viaButton.OnMouseDown(MouseButton.Left, TodayCenterX, FooterMidY);

        var viaCellClick = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = new DateTime(today.Year, today.Month, 1);
        });
        ClickDay(viaCellClick, today);

        Assert.Equal(viaCellClick.RangeStart, viaButton.RangeStart);
        Assert.Equal(viaCellClick.RangeEnd, viaButton.RangeEnd);
        Assert.Equal(viaCellClick.IsRangePendingForTest, viaButton.IsRangePendingForTest);
        Assert.Equal(today, viaButton.RangeStart);
        Assert.Null(viaButton.RangeEnd);
        Assert.True(viaButton.IsRangePendingForTest);
    }

    [Fact]
    public void TodayButton_WithTodaySelectsDate_RangeMode_SecondPress_ClosesRangeLikeCellClick()
    {
        var today = DateTime.Today;
        var earlier = today.AddDays(-5);

        var viaButton = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = new DateTime(earlier.Year, earlier.Month, 1);
        });
        ClickDay(viaButton, earlier); // pending start at `earlier`
        viaButton.TodaySelectsDate = true;
        viaButton.OnMouseDown(MouseButton.Left, TodayCenterX, FooterMidY);

        var viaCellClick = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = new DateTime(earlier.Year, earlier.Month, 1);
        });
        ClickDay(viaCellClick, earlier);
        viaCellClick.DisplayDate = new DateTime(today.Year, today.Month, 1);
        ClickDay(viaCellClick, today);

        Assert.Equal(viaCellClick.RangeStart, viaButton.RangeStart);
        Assert.Equal(viaCellClick.RangeEnd, viaButton.RangeEnd);
        Assert.False(viaButton.IsRangePendingForTest);
        Assert.Equal(earlier, viaButton.RangeStart);
        Assert.Equal(today, viaButton.RangeEnd);
    }

    [Fact]
    public void TodayButton_DefaultRangeMode_ClickDoesNotStartOrTouchRange()
    {
        // DR-35 pin, range-mode variant: without the opt-in, Today never enters the click machine.
        var cal = Arrange(c =>
        {
            c.SelectionMode = CalendarSelectionMode.Range;
            c.DisplayDate = March;
        });
        cal.OnMouseDown(MouseButton.Left, TodayCenterX, FooterMidY);

        Assert.Null(cal.RangeStart);
        Assert.Null(cal.RangeEnd);
        Assert.False(cal.IsRangePendingForTest);
        Assert.Equal(DateTime.Today, cal.FocusedDate);
    }
}
