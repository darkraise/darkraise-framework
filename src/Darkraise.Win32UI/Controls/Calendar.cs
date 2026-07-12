namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Calendar : Control
{
    // ── Layout constants ──

    private const int DefaultWidth = 276;
    private const int DefaultHeight = 328;
    private const int CellSize = 36;
    private const int HeaderHeight = 36;
    private const int DayHeaderHeight = 28;
    private const int FooterHeight = 36;
    private const int HorizPadding = 12;
    private const int Cols = 7;
    private const int Rows = 6;
    private const int YearCols = 4;
    private const int YearRows = 3;

    // ── State ──

    private DateTime? _selectedDate;
    private DateTime _displayDate = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private CultureInfo? _culture;

    // Two-character headers derived from AbbreviatedDayNames ("Sun" → "Su"): en-US then matches
    // the legacy hardcoded "Su Mo ..." headers the fixed 36px cells were sized for, while
    // ShortestDayNames collapses to single letters on many cultures (en-US: "S").
    private string[] _dayNames = DeriveDayHeaders(CultureInfo.CurrentCulture.DateTimeFormat);
    private string[] _monthNames = CultureInfo.CurrentCulture.DateTimeFormat.AbbreviatedMonthNames;

    private static string[] DeriveDayHeaders(DateTimeFormatInfo format) =>
        [.. format.AbbreviatedDayNames.Select(n => n.Length <= 2 ? n : n[..2])];

    // Hover tracking: day index (1-based) for Month, 0-based flat index for Year/Decade
    private int _hoveredDay = -1;
    private int _hoveredCell = -1; // for Year and Decade views

    // Hover for header navigation arrows
    private bool _hoveredPrev;
    private bool _hoveredNext;
    private bool _hoveredTitle;
    private bool _hoveredToday;

    // ── Public properties ──

    public DateTime? SelectedDate
    {
        get => _selectedDate;
        set
        {
            if (_selectedDate == value)
                return;
            _selectedDate = value;
            Invalidate();
            SelectedDateChanged?.Invoke(value);
        }
    }

    public DateTime DisplayDate
    {
        get => _displayDate;
        set
        {
            var clamped = new DateTime(value.Year, value.Month, 1);
            if (_displayDate == clamped)
                return;
            _displayDate = clamped;
            _hoveredDay = -1;
            _hoveredCell = -1;
            Invalidate();
            DisplayDateChanged?.Invoke(_displayDate);
        }
    }

    public DateTime MinDate { get; set; } = DateTime.MinValue;
    public DateTime MaxDate { get; set; } = DateTime.MaxValue;
    public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Sunday;
    public bool ShowOutOfMonthDays { get; set; } = true;
    private bool _showTodayButton = true;
    public bool ShowTodayButton
    {
        get => _showTodayButton;
        set
        {
            if (_showTodayButton == value)
                return;
            _showTodayButton = value;
            Invalidate();
        }
    }

    private CalendarDisplayMode _displayMode = CalendarDisplayMode.Month;
    public CalendarDisplayMode DisplayMode
    {
        get => _displayMode;
        set
        {
            if (_displayMode == value)
                return;
            _displayMode = value;
            _hoveredDay = -1;
            _hoveredCell = -1;
            Invalidate();
        }
    }

    public CultureInfo? Culture
    {
        get => _culture;
        set
        {
            if (Equals(_culture, value))
                return;
            _culture = value;
            var format = EffectiveCulture.DateTimeFormat;
            _dayNames = DeriveDayHeaders(format);
            _monthNames = format.AbbreviatedMonthNames;
            Invalidate();
        }
    }

    private CultureInfo EffectiveCulture => _culture ?? CultureInfo.CurrentCulture;

    // ── Events ──

    public event Action<DateTime?>? SelectedDateChanged;
    public event Action<DateTime>? DisplayDateChanged;

    // ── Construction ──

    public Calendar()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    protected override string GetWindowClassName() => "DarkraiseCalendar";

    // ── Box model ──

    protected override BoxStyle ComputeBoxStyle() =>
        new BoxStyle
        {
            Background = Tokens.SurfaceRaised,
            BorderColor = IsFocused ? Tokens.BorderFocus : Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
            ClipChildren = true,
        };

    private int NaturalHeight => ShowTodayButton ? DefaultHeight : DefaultHeight - FooterHeight;

    public override Size MeasureOverride(Size available)
    {
        var w = Width > 0 ? Width : DefaultWidth;
        return new Size(w, NaturalHeight);
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        // The grid has fixed-size cells, so a wider box only adds empty margin. Cap the
        // arranged size to the natural (or explicit) extent so a stretching parent can't
        // spread the calendar full-width — it fits its content and pins to the slot start.
        int naturalW = Width > 0 ? Width : DefaultWidth;
        var capped = new Layout.Rectangle(
            bounds.X,
            bounds.Y,
            Math.Min(bounds.Width, naturalW),
            Math.Min(bounds.Height, NaturalHeight)
        );
        base.ArrangeOverride(capped);
    }

    // ── Rendering ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var mainArea = ShowTodayButton
            ? new Layout.Rectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height - FooterHeight)
            : contentArea;

        switch (_displayMode)
        {
            case CalendarDisplayMode.Month:
                PaintMonthView(ctx, mainArea);
                break;
            case CalendarDisplayMode.Year:
                PaintYearView(ctx, mainArea);
                break;
            case CalendarDisplayMode.Decade:
                PaintDecadeView(ctx, mainArea);
                break;
        }

        if (ShowTodayButton)
            PaintFooter(ctx, Tokens, contentArea);
    }

    private void PaintMonthView(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var tokens = Tokens;
        var w = contentArea.Width;

        // The 7-column grid is centred within the content area.
        float gridWidth = Cols * CellSize;
        float gridLeft = contentArea.X + (w - gridWidth) / 2f;

        // ── Header ──
        float headerY = contentArea.Y;
        PaintHeader(ctx, tokens, contentArea);

        // ── Day-of-week labels ──
        float dayHeaderY = headerY + HeaderHeight;
        PaintDayOfWeekHeaders(ctx, tokens, gridLeft, dayHeaderY);

        // ── Day grid ──
        float gridTop = dayHeaderY + DayHeaderHeight;
        PaintDayGrid(ctx, tokens, gridLeft, gridTop);
    }

    private void PaintHeader(IDrawingContext ctx, ThemeTokens tokens, Layout.Rectangle area)
    {
        var prevRect = GetPrevArrowRect(area);
        var nextRect = GetNextArrowRect(area);

        // Hover plates — the exact rects the hit-tests use, so the affordance
        // never lights up without the click landing (and vice versa).
        if (_hoveredPrev)
            ctx.FillRoundedRect(prevRect.X, prevRect.Y, prevRect.Width, prevRect.Height, tokens.RadiusSm, tokens.Surface2);
        if (_hoveredNext)
            ctx.FillRoundedRect(nextRect.X, nextRect.Y, nextRect.Width, nextRect.Height, tokens.RadiusSm, tokens.Surface2);

        const float navIconSize = 16f;
        IconPainter.Stroke(
            ctx,
            IconKind.ChevronLeft,
            prevRect.X + (prevRect.Width - navIconSize) / 2f,
            prevRect.Y + (prevRect.Height - navIconSize) / 2f,
            navIconSize,
            tokens.Foreground
        );
        IconPainter.Stroke(
            ctx,
            IconKind.ChevronRight,
            nextRect.X + (nextRect.Width - navIconSize) / 2f,
            nextRect.Y + (nextRect.Height - navIconSize) / 2f,
            navIconSize,
            tokens.Foreground
        );

        // Title (clickable to switch view mode) with its own hover plate.
        var titleRect = GetTitleRect(area);
        if (_hoveredTitle)
            ctx.FillRoundedRect(titleRect.X, titleRect.Y, titleRect.Width, titleRect.Height, tokens.RadiusSm, tokens.Surface2);
        Renderer.DrawText(
            ctx,
            CurrentTitle(),
            tokens.Foreground,
            area.X,
            area.Y,
            area.Width,
            HeaderHeight,
            tokens.FontSizeMd,
            tokens.FontWeightBold,
            hAlign: 1,
            vAlign: 1
        );
    }

    private string CurrentTitle() =>
        _displayMode switch
        {
            CalendarDisplayMode.Year => _displayDate.Year.ToString(),
            CalendarDisplayMode.Decade => DecadeTitle(),
            _ => new DateTime(_displayDate.Year, _displayDate.Month, 1).ToString("MMMM yyyy", EffectiveCulture),
        };

    private string DecadeTitle()
    {
        int decadeStart = (_displayDate.Year / 10) * 10;
        return $"{decadeStart}–{decadeStart + 9}";
    }

    private void PaintDayOfWeekHeaders(IDrawingContext ctx, ThemeTokens tokens, float gridLeft, float dayHeaderY)
    {
        for (int col = 0; col < Cols; col++)
        {
            int dayIndex = ((int)FirstDayOfWeek + col) % 7;
            float cellX = gridLeft + col * CellSize;
            Renderer.DrawText(
                ctx,
                _dayNames[dayIndex],
                tokens.ForegroundMuted,
                cellX,
                dayHeaderY,
                CellSize,
                DayHeaderHeight,
                tokens.FontSizeSm,
                tokens.FontWeightBold,
                hAlign: 1,
                vAlign: 1
            );
        }
    }

    private void PaintDayGrid(IDrawingContext ctx, ThemeTokens tokens, float gridLeft, float gridTop)
    {
        var today = DateTime.Today;
        int year = _displayDate.Year;
        int month = _displayDate.Month;
        int daysInMonth = DateTime.DaysInMonth(year, month);
        int startOffset = GetStartOffset(year, month);

        // ── Previous month overflow ──
        if (ShowOutOfMonthDays && startOffset > 0)
        {
            int prevMonth = month == 1 ? 12 : month - 1;
            int prevYear = month == 1 ? year - 1 : year;
            int daysInPrev = DateTime.DaysInMonth(prevYear, prevMonth);

            for (int i = 0; i < startOffset; i++)
            {
                int day = daysInPrev - startOffset + 1 + i;
                float cellX = gridLeft + i * CellSize;
                Renderer.DrawText(
                    ctx,
                    day.ToString(),
                    tokens.ForegroundSubtle,
                    cellX,
                    gridTop,
                    CellSize,
                    CellSize,
                    tokens.FontSizeSm,
                    tokens.FontWeightNormal,
                    hAlign: 1,
                    vAlign: 1
                );
            }
        }

        // ── Current month days ──
        for (int day = 1; day <= daysInMonth; day++)
        {
            int gridIndex = startOffset + day - 1;
            int row = gridIndex / Cols;
            int col = gridIndex % Cols;
            float cellX = gridLeft + col * CellSize;
            float cellY = gridTop + row * CellSize;

            var date = new DateTime(year, month, day);
            bool isToday = date == today;
            bool isSelected = _selectedDate.HasValue && _selectedDate.Value.Date == date;
            bool isHovered = day == _hoveredDay;
            bool inRange = date >= MinDate && date <= MaxDate;

            float circleSize = CellSize - 4f;
            float circleX = cellX + (CellSize - circleSize) / 2f;
            float circleY = cellY + (CellSize - circleSize) / 2f;

            if (isSelected)
            {
                ctx.FillRoundedRect(circleX, circleY, circleSize, circleSize, tokens.RadiusSm, tokens.Primary.Base);
            }
            else if (isHovered && inRange)
            {
                if (isToday)
                    ctx.FillRoundedRectWithBorder(
                        circleX,
                        circleY,
                        circleSize,
                        circleSize,
                        tokens.RadiusSm,
                        tokens.Surface2,
                        tokens.Primary.Base,
                        1f
                    );
                else
                    ctx.FillRoundedRect(circleX, circleY, circleSize, circleSize, tokens.RadiusSm, tokens.Surface2);
            }
            else if (isToday && inRange)
            {
                ctx.DrawRoundedRect(circleX, circleY, circleSize, circleSize, tokens.RadiusSm, tokens.Primary.Base, 1f);
            }

            Color textColor;
            if (!inRange)
                textColor = new Color(
                    tokens.ForegroundSubtle.R,
                    tokens.ForegroundSubtle.G,
                    tokens.ForegroundSubtle.B,
                    (byte)(tokens.ForegroundSubtle.A / 2)
                );
            else if (isSelected)
                textColor = tokens.Primary.Foreground;
            else
                textColor = tokens.Foreground;

            Renderer.DrawText(
                ctx,
                day.ToString(),
                textColor,
                cellX,
                cellY,
                CellSize,
                CellSize,
                tokens.FontSizeSm,
                tokens.FontWeightNormal,
                hAlign: 1,
                vAlign: 1
            );
        }

        // ── Next month overflow ──
        if (ShowOutOfMonthDays)
        {
            int totalCells = startOffset + daysInMonth;
            int remaining = Rows * Cols - totalCells;
            for (int i = 0; i < remaining; i++)
            {
                int gridIndex = totalCells + i;
                int row = gridIndex / Cols;
                int col = gridIndex % Cols;
                float cellX = gridLeft + col * CellSize;
                float cellY = gridTop + row * CellSize;

                Renderer.DrawText(
                    ctx,
                    (i + 1).ToString(),
                    tokens.ForegroundSubtle,
                    cellX,
                    cellY,
                    CellSize,
                    CellSize,
                    tokens.FontSizeSm,
                    tokens.FontWeightNormal,
                    hAlign: 1,
                    vAlign: 1
                );
            }
        }
    }

    private void PaintYearView(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var tokens = Tokens;
        float headerY = contentArea.Y;
        float gridLeft = contentArea.X + (contentArea.Width - Cols * CellSize) / 2f;

        PaintHeader(ctx, tokens, contentArea);

        float cellW = contentArea.Width / (float)YearCols;
        float gridTop = headerY + HeaderHeight + 8f;
        float cellH = (contentArea.Height - HeaderHeight - 8f) / YearRows;

        for (int i = 0; i < 12; i++)
        {
            int row = i / YearCols;
            int col = i % YearCols;
            float cellX = contentArea.X + col * cellW;
            float cellY = gridTop + row * cellH;

            bool isCurrentMonth = i + 1 == DateTime.Today.Month && _displayDate.Year == DateTime.Today.Year;
            bool isSelectedMonth =
                _selectedDate.HasValue && _selectedDate.Value.Month == i + 1 && _selectedDate.Value.Year == _displayDate.Year;
            bool isHovered = _hoveredCell == i;

            float sq = MathF.Min(cellW, cellH) - 8f;
            float sqX = cellX + (cellW - sq) / 2f;
            float sqY = cellY + (cellH - sq) / 2f;

            if (isSelectedMonth)
                ctx.FillRoundedRect(sqX, sqY, sq, sq, tokens.RadiusSm, tokens.Primary.Base);
            else if (isHovered)
                ctx.FillRoundedRect(sqX, sqY, sq, sq, tokens.RadiusSm, tokens.Surface2);
            else if (isCurrentMonth)
                ctx.DrawRoundedRect(sqX, sqY, sq, sq, tokens.RadiusSm, tokens.Primary.Base, 1f);

            var textColor = isSelectedMonth ? tokens.Primary.Foreground : tokens.Foreground;
            Renderer.DrawText(
                ctx,
                _monthNames[i],
                textColor,
                cellX,
                cellY,
                cellW,
                cellH,
                tokens.FontSizeSm,
                tokens.FontWeightNormal,
                hAlign: 1,
                vAlign: 1
            );
        }
    }

    private void PaintDecadeView(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var tokens = Tokens;
        float headerY = contentArea.Y;
        float gridLeft = contentArea.X + (contentArea.Width - Cols * CellSize) / 2f;

        int decadeStart = (_displayDate.Year / 10) * 10;
        PaintHeader(ctx, tokens, contentArea);

        float cellW = contentArea.Width / (float)YearCols;
        float gridTop = headerY + HeaderHeight + 8f;
        float cellH = (contentArea.Height - HeaderHeight - 8f) / YearRows;

        for (int i = 0; i < 12; i++)
        {
            int displayYear = decadeStart - 1 + i; // one before + 10 + one after
            int row = i / YearCols;
            int col = i % YearCols;
            float cellX = contentArea.X + col * cellW;
            float cellY = gridTop + row * cellH;

            bool isOutside = i == 0 || i == 11;
            bool isCurrentYear = displayYear == DateTime.Today.Year;
            bool isSelectedYear = _selectedDate.HasValue && _selectedDate.Value.Year == displayYear;
            bool isHovered = _hoveredCell == i;

            float sq = MathF.Min(cellW, cellH) - 8f;
            float sqX = cellX + (cellW - sq) / 2f;
            float sqY = cellY + (cellH - sq) / 2f;

            if (isSelectedYear)
                ctx.FillRoundedRect(sqX, sqY, sq, sq, tokens.RadiusSm, tokens.Primary.Base);
            else if (isHovered)
                ctx.FillRoundedRect(sqX, sqY, sq, sq, tokens.RadiusSm, tokens.Surface2);
            else if (isCurrentYear)
                ctx.DrawRoundedRect(sqX, sqY, sq, sq, tokens.RadiusSm, tokens.Primary.Base, 1f);

            Color textColor =
                isSelectedYear ? tokens.Primary.Foreground
                : isOutside ? tokens.ForegroundSubtle
                : tokens.Foreground;

            Renderer.DrawText(
                ctx,
                displayYear.ToString(),
                textColor,
                cellX,
                cellY,
                cellW,
                cellH,
                tokens.FontSizeSm,
                tokens.FontWeightNormal,
                hAlign: 1,
                vAlign: 1
            );
        }
    }

    private void PaintFooter(IDrawingContext ctx, ThemeTokens tokens, Layout.Rectangle contentArea)
    {
        float footerTop = contentArea.Y + contentArea.Height - FooterHeight;
        bool todayInRange = DateTime.Today >= MinDate && DateTime.Today <= MaxDate;

        // Half-pixel alignment: a 1px line drawn AT an integer y straddles the
        // pixel boundary and antialiases into two half-alpha rows (reads as 2px).
        ctx.DrawLine(
            contentArea.X + HorizPadding,
            footerTop + 0.5f,
            contentArea.X + contentArea.Width - HorizPadding,
            footerTop + 0.5f,
            tokens.Border,
            1f
        );

        if (_hoveredToday && todayInRange)
        {
            var btn = GetTodayButtonRect(contentArea);
            ctx.FillRoundedRect(btn.X, btn.Y, btn.Width, btn.Height, tokens.RadiusSm, tokens.Surface2);
        }

        var textColor = todayInRange ? tokens.Primary.Base : tokens.ForegroundSubtle;
        Renderer.DrawText(
            ctx,
            "Today",
            textColor,
            contentArea.X,
            footerTop,
            contentArea.Width,
            FooterHeight,
            tokens.FontSizeSm,
            tokens.FontWeightBold,
            hAlign: 1,
            vAlign: 1
        );
    }

    // ── Hit-testing helpers ──

    /// <summary>Returns the day (1-based) hit by (x, y) in Month view, or -1.</summary>
    private int HitTestDay(int x, int y, Layout.Rectangle contentArea)
    {
        float gridLeft = contentArea.X + (contentArea.Width - Cols * CellSize) / 2f;
        float gridTop = contentArea.Y + HeaderHeight + DayHeaderHeight;

        if (y < gridTop)
            return -1;

        int col = (int)((x - gridLeft) / CellSize);
        int row = (int)((y - gridTop) / CellSize);
        if (col < 0 || col >= Cols || row < 0 || row >= Rows)
            return -1;

        int startOffset = GetStartOffset(_displayDate.Year, _displayDate.Month);
        int daysInMonth = DateTime.DaysInMonth(_displayDate.Year, _displayDate.Month);
        int gridIndex = row * Cols + col;
        int day = gridIndex - startOffset + 1;
        return day >= 1 && day <= daysInMonth ? day : -1;
    }

    /// <summary>Returns the 0-based cell index hit by (x, y) in Year/Decade views, or -1.</summary>
    private int HitTestCell(int x, int y, Layout.Rectangle contentArea)
    {
        float gridTop = contentArea.Y + HeaderHeight + 8f;
        float cellW = contentArea.Width / (float)YearCols;
        float cellH = (contentArea.Height - HeaderHeight - 8f) / YearRows;

        if (y < gridTop)
            return -1;

        int col = (int)((x - contentArea.X) / cellW);
        int row = (int)((y - gridTop) / cellH);
        if (col < 0 || col >= YearCols || row < 0 || row >= YearRows)
            return -1;
        return row * YearCols + col;
    }

    // ── Interactive-element rects (shared by painting and hit-testing, so the
    // hover affordance and the click target are always the same pixels) ──

    private const int NavButtonSize = 24;
    private const int TodayButtonWidth = 58;
    private const int TodayButtonHeight = 26;

    private Layout.Rectangle GetPrevArrowRect(Layout.Rectangle area)
    {
        float gridLeft = area.X + (area.Width - Cols * CellSize) / 2f;
        int cx = (int)(gridLeft + 12f);
        int cy = area.Y + HeaderHeight / 2;
        return new Layout.Rectangle(cx - NavButtonSize / 2, cy - NavButtonSize / 2, NavButtonSize, NavButtonSize);
    }

    private Layout.Rectangle GetNextArrowRect(Layout.Rectangle area)
    {
        float gridLeft = area.X + (area.Width - Cols * CellSize) / 2f;
        int cx = (int)(gridLeft + Cols * CellSize - 12f);
        int cy = area.Y + HeaderHeight / 2;
        return new Layout.Rectangle(cx - NavButtonSize / 2, cy - NavButtonSize / 2, NavButtonSize, NavButtonSize);
    }

    private Layout.Rectangle GetTitleRect(Layout.Rectangle area)
    {
        var (tw, _) = Renderer.MeasureText(CurrentTitle(), Tokens.FontSizeMd, Tokens.FontWeightBold);
        int w = (int)MathF.Ceiling(tw) + 16;
        int h = 24;
        int x = area.X + (area.Width - w) / 2;
        int y = area.Y + (HeaderHeight - h) / 2;
        return new Layout.Rectangle(x, y, w, h);
    }

    private Layout.Rectangle GetTodayButtonRect(Layout.Rectangle contentArea)
    {
        int footerTop = contentArea.Y + contentArea.Height - FooterHeight;
        int x = contentArea.X + (contentArea.Width - TodayButtonWidth) / 2;
        int y = footerTop + (FooterHeight - TodayButtonHeight) / 2;
        return new Layout.Rectangle(x, y, TodayButtonWidth, TodayButtonHeight);
    }

    private static bool Contains(Layout.Rectangle r, int x, int y) =>
        x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    private bool HitTestPrevArrow(int x, int y, Layout.Rectangle contentArea) => Contains(GetPrevArrowRect(contentArea), x, y);

    private bool HitTestNextArrow(int x, int y, Layout.Rectangle contentArea) => Contains(GetNextArrowRect(contentArea), x, y);

    private bool HitTestHeaderTitle(int x, int y, Layout.Rectangle contentArea) => Contains(GetTitleRect(contentArea), x, y);

    private bool HitTestTodayButton(int x, int y, Layout.Rectangle contentArea) =>
        Contains(GetTodayButtonRect(contentArea), x, y);

    // ── Content area computation ──

    /// <summary>
    /// Produces the content area from current Width/Height (mirrors what the renderer uses).
    /// Approximation: border=1, padding=0 — sufficient for hit-testing.
    /// </summary>
    private Layout.Rectangle GetContentArea()
    {
        int border = 1;
        return new Layout.Rectangle(border, border, Width - border * 2, Height - border * 2);
    }

    // ── Mouse handling ──

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        var ca = GetContentArea();
        var mainArea = ShowTodayButton ? new Layout.Rectangle(ca.X, ca.Y, ca.Width, ca.Height - FooterHeight) : ca;

        bool prevArrow = HitTestPrevArrow(x, y, mainArea);
        bool nextArrow = HitTestNextArrow(x, y, mainArea);
        bool title = HitTestHeaderTitle(x, y, mainArea);
        bool today = ShowTodayButton && HitTestTodayButton(x, y, ca);

        bool interactive;
        if (_displayMode == CalendarDisplayMode.Month)
        {
            int day = HitTestDay(x, y, mainArea);
            bool changed =
                day != _hoveredDay
                || prevArrow != _hoveredPrev
                || nextArrow != _hoveredNext
                || title != _hoveredTitle
                || today != _hoveredToday;
            _hoveredDay = day;
            _hoveredPrev = prevArrow;
            _hoveredNext = nextArrow;
            _hoveredTitle = title;
            _hoveredToday = today;
            interactive = day >= 1 || prevArrow || nextArrow || title || today;
            if (changed)
                Invalidate();
        }
        else
        {
            int cell = HitTestCell(x, y, mainArea);
            bool changed =
                cell != _hoveredCell
                || prevArrow != _hoveredPrev
                || nextArrow != _hoveredNext
                || title != _hoveredTitle
                || today != _hoveredToday;
            _hoveredCell = cell;
            _hoveredPrev = prevArrow;
            _hoveredNext = nextArrow;
            _hoveredTitle = title;
            _hoveredToday = today;
            interactive = cell >= 0 || prevArrow || nextArrow || title || today;
            if (changed)
                Invalidate();
        }

        // Hand cursor only over the actual interactive targets, not the whole
        // control surface (header/footer dead zones read as non-clickable).
        Cursor = interactive ? CursorType.Hand : CursorType.Arrow;
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        bool changed = _hoveredDay != -1 || _hoveredCell != -1 || _hoveredPrev || _hoveredNext || _hoveredTitle || _hoveredToday;
        _hoveredDay = -1;
        _hoveredCell = -1;
        _hoveredPrev = false;
        _hoveredNext = false;
        _hoveredTitle = false;
        _hoveredToday = false;
        if (changed)
            Invalidate();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;

        var ca = GetContentArea();

        // Today button in footer
        if (ShowTodayButton && HitTestTodayButton(x, y, ca))
        {
            var today = DateTime.Today;
            if (today >= MinDate && today <= MaxDate)
            {
                DisplayDate = new DateTime(today.Year, today.Month, 1);
                DisplayMode = CalendarDisplayMode.Month;
                SelectedDate = today;
            }
            return;
        }

        var mainArea = ShowTodayButton ? new Layout.Rectangle(ca.X, ca.Y, ca.Width, ca.Height - FooterHeight) : ca;

        // Navigation arrows
        if (HitTestPrevArrow(x, y, mainArea))
        {
            NavigatePrev();
            return;
        }
        if (HitTestNextArrow(x, y, mainArea))
        {
            NavigateNext();
            return;
        }

        // Header title — advance display mode
        if (HitTestHeaderTitle(x, y, mainArea))
        {
            AdvanceDisplayMode();
            return;
        }

        switch (_displayMode)
        {
            case CalendarDisplayMode.Month:
                HandleMonthCellClick(x, y, mainArea);
                break;
            case CalendarDisplayMode.Year:
                HandleYearCellClick(x, y, mainArea);
                break;
            case CalendarDisplayMode.Decade:
                HandleDecadeCellClick(x, y, mainArea);
                break;
        }
    }

    private void HandleMonthCellClick(int x, int y, Layout.Rectangle ca)
    {
        int day = HitTestDay(x, y, ca);
        if (day < 1)
            return;

        var date = new DateTime(_displayDate.Year, _displayDate.Month, day);
        if (date < MinDate || date > MaxDate)
            return;

        SelectedDate = date;
    }

    private void HandleYearCellClick(int x, int y, Layout.Rectangle ca)
    {
        int cell = HitTestCell(x, y, ca);
        if (cell < 0 || cell >= 12)
            return;

        DisplayDate = new DateTime(_displayDate.Year, cell + 1, 1);
        DisplayMode = CalendarDisplayMode.Month;
    }

    private void HandleDecadeCellClick(int x, int y, Layout.Rectangle ca)
    {
        int cell = HitTestCell(x, y, ca);
        if (cell < 0 || cell >= 12)
            return;

        int decadeStart = (_displayDate.Year / 10) * 10;
        int newYear = decadeStart - 1 + cell;
        int clampedYear = Math.Max(1, Math.Min(9999, newYear));
        DisplayDate = new DateTime(clampedYear, _displayDate.Month, 1);
        DisplayMode = CalendarDisplayMode.Year;
    }

    // ── Keyboard handling ──

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        switch (keyCode)
        {
            case 0x1B: // VK_ESCAPE — collapse one level; already at Month, there's nothing to do
                if (_displayMode == CalendarDisplayMode.Decade)
                {
                    DisplayMode = CalendarDisplayMode.Year;
                    return true;
                }
                if (_displayMode == CalendarDisplayMode.Year)
                {
                    DisplayMode = CalendarDisplayMode.Month;
                    return true;
                }
                return false;

            case 0x0D: // VK_RETURN
                if (_displayMode == CalendarDisplayMode.Month && _selectedDate.HasValue)
                {
                    SelectedDateChanged?.Invoke(_selectedDate);
                    return true;
                }
                return false;

            case 0x21: // VK_PRIOR (Page Up)
                NavigatePrev();
                return true;

            case 0x22: // VK_NEXT (Page Down)
                NavigateNext();
                return true;

            case 0x25: // VK_LEFT
                MoveSelection(-1);
                return true;
            case 0x27: // VK_RIGHT
                MoveSelection(1);
                return true;
            case 0x26: // VK_UP
                MoveSelection(-Cols);
                return true;
            case 0x28: // VK_DOWN
                MoveSelection(Cols);
                return true;
        }
        return false;
    }

    private void MoveSelection(int delta)
    {
        if (_displayMode != CalendarDisplayMode.Month)
            return;

        var base_ = _selectedDate?.Date ?? _displayDate;
        var candidate = base_.AddDays(delta);
        if (candidate < MinDate || candidate > MaxDate)
            return;

        // If the candidate falls in a different month, navigate there
        if (candidate.Year != _displayDate.Year || candidate.Month != _displayDate.Month)
            DisplayDate = new DateTime(candidate.Year, candidate.Month, 1);

        SelectedDate = candidate;
    }

    // ── Navigation ──

    public void NavigateMonth(int delta)
    {
        var target = _displayDate.AddMonths(delta);
        DisplayDate = new DateTime(target.Year, target.Month, 1);
    }

    public void NavigateToToday()
    {
        DisplayDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    }

    private void NavigatePrev()
    {
        switch (_displayMode)
        {
            case CalendarDisplayMode.Month:
                NavigateMonth(-1);
                break;
            case CalendarDisplayMode.Year:
                DisplayDate = new DateTime(_displayDate.Year - 1, _displayDate.Month, 1);
                break;
            case CalendarDisplayMode.Decade:
                DisplayDate = new DateTime(_displayDate.Year - 10, _displayDate.Month, 1);
                break;
        }
    }

    private void NavigateNext()
    {
        switch (_displayMode)
        {
            case CalendarDisplayMode.Month:
                NavigateMonth(1);
                break;
            case CalendarDisplayMode.Year:
                DisplayDate = new DateTime(_displayDate.Year + 1, _displayDate.Month, 1);
                break;
            case CalendarDisplayMode.Decade:
                DisplayDate = new DateTime(_displayDate.Year + 10, _displayDate.Month, 1);
                break;
        }
    }

    private void AdvanceDisplayMode()
    {
        DisplayMode = _displayMode switch
        {
            CalendarDisplayMode.Month => CalendarDisplayMode.Year,
            CalendarDisplayMode.Year => CalendarDisplayMode.Decade,
            _ => _displayMode,
        };
    }

    // ── Focus visual updates ──

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        Invalidate();
    }

    // ── Helpers ──

    /// <summary>
    /// Returns the column offset of the first day of the month relative to FirstDayOfWeek.
    /// </summary>
    private int GetStartOffset(int year, int month)
    {
        int rawDow = (int)new DateTime(year, month, 1).DayOfWeek;
        int offset = (rawDow - (int)FirstDayOfWeek + 7) % 7;
        return offset;
    }
}
