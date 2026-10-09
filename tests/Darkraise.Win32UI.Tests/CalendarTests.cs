namespace Darkraise.Win32UI.Tests;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Calendar = Darkraise.Win32UI.Controls.Calendar;

[Collection("ThemeManager")]
public class CalendarTests
{
    public CalendarTests() => ThemeManager.Initialize();

    // Natural size 276x328, border 1 → content area (1,1,274,326).
    private const int W = 276;
    private const int H = 328;
    private const int FooterTop = 1 + 326 - 36; // 291
    private const int HeaderMidY = 1 + 18; // 19
    private const int FooterMidY = FooterTop + 18; // 309
    private const int CenterX = W / 2; // 138
    private const int DayHeaderTop = 1 + 36; // 37

    private static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");

    private static Calendar Arrange(Action<Calendar>? configure = null)
    {
        var cal = new Calendar();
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

    [Fact]
    public void FooterDivider_DrawsOnPixelCenter_OnePixelThick()
    {
        var ctx = Render(Arrange());
        var divider = Assert.Single(ctx.Rects, r => r.Op == "DrawLine" && r.H == 0 && r.Y > FooterTop - 2 && r.Y < FooterTop + 2);
        Assert.Equal(FooterTop + 0.5f, divider.Y);
        Assert.Equal(1f, divider.Thickness);
    }

    [Fact]
    public void TodayRing_IsOnePixelThick()
    {
        var ctx = Render(Arrange());
        var ring = Assert.Single(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == ThemeManager.Current.Primary.Base);
        Assert.Equal(1f, ring.Thickness);
    }

    [Fact]
    public void TodayButton_ClickOutsideButtonRect_DoesNothing()
    {
        var cal = Arrange(c => c.DisplayDate = new DateTime(2024, 3, 1));
        cal.OnMouseDown(MouseButton.Left, 20, FooterMidY); // far-left footer dead zone
        Assert.Null(cal.SelectedDate);
        Assert.Equal(new DateTime(2024, 3, 1), cal.DisplayDate);
    }

    [Fact]
    public void TodayButton_ClickOnButtonRect_NavigatesWithoutSelecting()
    {
        // DR-35: Today is a navigation affordance — it moves display and grid focus to today
        // but never commits a selection.
        var cal = Arrange(c => c.DisplayDate = new DateTime(2024, 3, 1));
        cal.OnMouseDown(MouseButton.Left, CenterX, FooterMidY);
        Assert.Null(cal.SelectedDate);
        Assert.Equal(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), cal.DisplayDate);
        Assert.Equal(DateTime.Today, cal.FocusedDate);
        Assert.Equal(CalendarDisplayMode.Month, cal.DisplayMode);
    }

    [Fact]
    public void TodayButton_ClickOnButtonRect_WithTodaySelectsDate_SelectsToday()
    {
        var cal = Arrange(c =>
        {
            c.DisplayDate = new DateTime(2024, 3, 1);
            c.TodaySelectsDate = true;
        });
        cal.OnMouseDown(MouseButton.Left, CenterX, FooterMidY);
        Assert.Equal(DateTime.Today, cal.SelectedDate);
        Assert.Equal(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), cal.DisplayDate);
        Assert.Equal(DateTime.Today, cal.FocusedDate);
    }

    [Fact]
    public void NavigateToToday_WithTodaySelectsDate_SelectsToday()
    {
        var cal = Arrange(c =>
        {
            c.DisplayDate = new DateTime(2024, 3, 1);
            c.TodaySelectsDate = true;
        });
        cal.NavigateToToday();
        Assert.Equal(DateTime.Today, cal.SelectedDate);
        Assert.Equal(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), cal.DisplayDate);
        Assert.Equal(DateTime.Today, cal.FocusedDate);
    }

    [Fact]
    public void NavigateToToday_DefaultDoesNotSelect()
    {
        var cal = Arrange(c => c.DisplayDate = new DateTime(2024, 3, 1));
        cal.NavigateToToday();
        Assert.Null(cal.SelectedDate);
        Assert.Equal(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), cal.DisplayDate);
        Assert.Equal(DateTime.Today, cal.FocusedDate);
    }

    [Fact]
    public void HeaderDeadZone_ClickDoesNotSwitchModeOrNavigate()
    {
        var cal = Arrange(c =>
        {
            c.Culture = EnUs;
            c.DisplayDate = new DateTime(2026, 6, 1); // "June 2026"
        });
        // Between the prev-arrow plate (ends x=36) and the title text rect.
        cal.OnMouseDown(MouseButton.Left, 48, HeaderMidY);
        Assert.Equal(CalendarDisplayMode.Month, cal.DisplayMode);
        Assert.Equal(new DateTime(2026, 6, 1), cal.DisplayDate);
    }

    [Fact]
    public void HeaderTitle_ClickSwitchesDisplayMode()
    {
        var cal = Arrange(c => c.DisplayDate = new DateTime(2026, 6, 1));
        cal.OnMouseDown(MouseButton.Left, CenterX, HeaderMidY);
        Assert.Equal(CalendarDisplayMode.Year, cal.DisplayMode);
    }

    [Fact]
    public void PrevArrow_ClickOnPlate_Navigates()
    {
        var cal = Arrange(c => c.DisplayDate = new DateTime(2026, 6, 1));
        cal.OnMouseDown(MouseButton.Left, 24, HeaderMidY); // plate centre (grid left 12 + 12)
        Assert.Equal(new DateTime(2026, 5, 1), cal.DisplayDate);
    }

    [Fact]
    public void NavArrow_HoverPlate_Is24Square()
    {
        var cal = Arrange();
        cal.OnMouseMove(24, HeaderMidY);
        var ctx = Render(cal);
        var plate = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 24 && r.H == 24);
        Assert.Equal(ThemeManager.Current.Surface2, plate.Color);
    }

    [Fact]
    public void HoverPlate_InsidePopover_StepsToSurface3()
    {
        // DR-36: hover plates are host-relative. Standalone, the calendar's own SurfaceRaised
        // plate makes the step Surface2 (the tests above); hosted in a DatePicker-style popover
        // the overlay host lifts it to Surface3 (date-time.md Calendar States, §3.1) — in dark
        // mode a Surface2 plate is invisible there.
        var cal = Arrange();
        var popover = new Popover();
        popover.Add(cal);

        cal.OnMouseMove(24, HeaderMidY);
        var ctx = Render(cal);

        var plate = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 24 && r.H == 24);
        Assert.Equal(ThemeManager.Current.Surface3, plate.Color);
    }

    [Fact]
    public void Title_HoverShowsPlateSizedToTitleText()
    {
        var cal = Arrange(c =>
        {
            c.Culture = EnUs;
            c.DisplayDate = new DateTime(2026, 6, 1);
        });
        cal.OnMouseMove(CenterX, HeaderMidY);
        var ctx = Render(cal);
        var plate = Assert.Single(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.H == 24 && r.Color == ThemeManager.Current.Surface2
        );
        // Sized to the title text plus breathing room — far narrower than the
        // old arrow-to-arrow strip (204px), and centred in the header.
        Assert.InRange(plate.W, 40, 160);
        Assert.Equal(1 + (36 - 24) / 2, plate.Y); // header band, vertically centred
    }

    [Fact]
    public void DayHeaders_EnUs_MatchLegacyTwoLetterNames()
    {
        var cal = Arrange(c => c.Culture = EnUs);
        var ctx = Render(cal);
        var headers = ctx.Texts.Where(t => t.Y == DayHeaderTop).Select(t => t.Text).ToArray();
        Assert.Equal(new[] { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" }, headers);
    }

    [Fact]
    public void DayHeaders_RotateByFirstDayOfWeek()
    {
        var cal = Arrange(c =>
        {
            c.Culture = EnUs;
            c.FirstDayOfWeek = DayOfWeek.Monday;
        });
        var ctx = Render(cal);
        var headers = ctx.Texts.Where(t => t.Y == DayHeaderTop).Select(t => t.Text).ToArray();
        Assert.Equal(new[] { "Mo", "Tu", "We", "Th", "Fr", "Sa", "Su" }, headers);
    }

    [Fact]
    public void Culture_LocalizesDayHeaders()
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        var cal = Arrange(c => c.Culture = de);
        var ctx = Render(cal);
        var headers = ctx.Texts.Where(t => t.Y == DayHeaderTop).Select(t => t.Text).ToArray();
        // German weeks start on Monday, so the headers are rotated to match the grid.
        var first = (int)de.DateTimeFormat.FirstDayOfWeek;
        var expected = Enumerable
            .Range(0, 7)
            .Select(i => de.DateTimeFormat.AbbreviatedDayNames[(first + i) % 7])
            .Select(n => n.Length <= 2 ? n : n[..2])
            .ToArray();
        Assert.Equal(expected, headers);
    }

    [Fact]
    public void FirstDayOfWeek_FollowsCulture_UnlessExplicitlySet()
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        var cal = Arrange(c => c.Culture = de);

        Assert.Equal(DayOfWeek.Monday, cal.FirstDayOfWeek);

        cal.FirstDayOfWeek = DayOfWeek.Sunday;
        Assert.Equal(DayOfWeek.Sunday, cal.FirstDayOfWeek);
    }

    [Fact]
    public void Culture_LocalizesMonthTitle()
    {
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        var cal = Arrange(c =>
        {
            c.Culture = fr;
            c.DisplayDate = new DateTime(2026, 6, 1);
        });
        var ctx = Render(cal);
        Assert.Contains(ctx.Texts, t => t.Text == new DateTime(2026, 6, 1).ToString("MMMM yyyy", fr));
    }

    [Fact]
    public void Culture_YearView_UsesCultureMonthAbbreviations()
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        var cal = Arrange(c =>
        {
            c.Culture = de;
            c.DisplayMode = CalendarDisplayMode.Year;
        });
        var ctx = Render(cal);
        var months = ctx.Texts.Where(t => t.Y > DayHeaderTop && t.Y < FooterTop).Select(t => t.Text).ToArray();
        Assert.Equal(de.DateTimeFormat.AbbreviatedMonthNames.Take(12).ToArray(), months);
    }

    [Fact]
    public void SelectedDateChanged_EventRaised()
    {
        var cal = Arrange();
        DateTime? received = null;
        cal.SelectedDateChanged += d => received = d;
        cal.SelectedDate = new DateTime(2026, 6, 15);
        Assert.Equal(new DateTime(2026, 6, 15), received);
    }

    [Fact]
    public void DisplayDateChanged_EventRaised_ClampedToFirstOfMonth()
    {
        var cal = Arrange();
        DateTime received = default;
        cal.DisplayDateChanged += d => received = d;
        cal.DisplayDate = new DateTime(2024, 3, 15);
        Assert.Equal(new DateTime(2024, 3, 1), received);
    }
}
