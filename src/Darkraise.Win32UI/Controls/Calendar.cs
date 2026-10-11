namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Calendar : Control, IFrameTickable
{
    // ── Layout constants ──

    private static int DefaultWidth => Cols * CellSize + 2 * HorizPadding;
    private const int DefaultHeight = 328;
    private const int CellSize = 36;
    private const int HeaderHeight = 36;
    private const int DayHeaderHeight = 28;
    private const int FooterHeight = 36;
    private static int HorizPadding => ThemeManager.Current.SpacingMd;
    private const int Cols = 7;
    private const int Rows = 6;
    private const int YearCols = 4;
    private const int YearRows = 3;

    // ── State ──

    private DateTime? _selectedDate;
    private DateTime _displayDate = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private CultureInfo? _culture;
    private CalendarSelectionMode _selectionMode = CalendarSelectionMode.One;
    private DateTime? _rangeStart;
    private DateTime? _rangeEnd;
    private bool _rangePending;
    private DateTime _focusedDate = DateTime.Today;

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
            if (value is { } d)
            {
                _focusedDate = d.Date;
                StartSelectionFade();
            }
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
            SyncFocusToDisplay();
            Invalidate();
            DisplayDateChanged?.Invoke(_displayDate);
        }
    }

    private DateTime _minDate = DateTime.MinValue;
    private DateTime _maxDate = DateTime.MaxValue;
    private DayOfWeek? _firstDayOfWeek;
    private bool _showOutOfMonthDays = true;

    public DateTime MinDate
    {
        get => _minDate;
        set
        {
            if (_minDate == value)
                return;
            _minDate = value;
            Invalidate(); // out-of-range days dim per Min/Max
        }
    }

    public DateTime MaxDate
    {
        get => _maxDate;
        set
        {
            if (_maxDate == value)
                return;
            _maxDate = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Gets or sets the day the week grid starts on. Unset, it follows <see cref="Culture"/>
    /// (Monday across most of Europe), matching the day headers rendered beside it.
    /// </summary>
    public DayOfWeek FirstDayOfWeek
    {
        get => _firstDayOfWeek ?? EffectiveCulture.DateTimeFormat.FirstDayOfWeek;
        set
        {
            if (_firstDayOfWeek == value)
                return;
            _firstDayOfWeek = value;
            _hoveredDay = -1; // the day→cell mapping shifts, so a held hover index would mark the wrong day
            _hoveredCell = -1;
            Invalidate();
        }
    }

    public bool ShowOutOfMonthDays
    {
        get => _showOutOfMonthDays;
        set
        {
            if (_showOutOfMonthDays == value)
                return;
            _showOutOfMonthDays = value;
            Invalidate();
        }
    }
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

    /// <summary>
    /// When true, the "Today" footer button and <see cref="NavigateToToday"/> also select today —
    /// in Range mode this runs today through the same press machine as a normal cell click
    /// (<see cref="CommitDateSelection"/>), so it starts/extends/closes the range identically.
    /// Defaults to false: DR-35 established Today as pure navigation (display + grid focus only,
    /// no selection), because Calendar is embedded inside DatePicker's popover and the DataGrid
    /// date-cell editor, both of which commit/close on selection — flipping the default would
    /// auto-commit a grid edit merely from clicking Today to look around.
    /// </summary>
    public bool TodaySelectsDate { get; set; }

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
            // A culture change can move the first day of the week, shifting the day→cell map.
            _hoveredDay = -1;
            _hoveredCell = -1;
            Invalidate();
        }
    }

    private CultureInfo EffectiveCulture => _culture ?? CultureInfo.CurrentCulture;

    /// <summary>Selection behavior: Single (default), Range (two-press start/end machine), or None
    /// (display/browse only — all selection interaction is gated off).</summary>
    public CalendarSelectionMode SelectionMode
    {
        get => _selectionMode;
        set
        {
            if (_selectionMode == value)
                return;
            _selectionMode = value;
            _rangePending = false;
            Invalidate();
        }
    }

    /// <summary>Start of the selected range (range mode). Chronologically normalized on commit.</summary>
    public DateTime? RangeStart
    {
        get => _rangeStart;
        set
        {
            var v = value?.Date;
            if (_rangeStart == v)
                return;
            _rangeStart = v;
            _rangePending = false;
            Invalidate();
            RangeChanged?.Invoke(_rangeStart, _rangeEnd);
        }
    }

    /// <summary>End of the selected range (range mode); null while an endpoint is pending.</summary>
    public DateTime? RangeEnd
    {
        get => _rangeEnd;
        set
        {
            var v = value?.Date;
            if (_rangeEnd == v)
                return;
            _rangeEnd = v;
            _rangePending = false;
            Invalidate();
            RangeChanged?.Invoke(_rangeStart, _rangeEnd);
        }
    }

    /// <summary>The day cell holding grid focus. Arrows/Home/End/PageUp/PageDown move it; Enter/Space
    /// select it. Paging and zooming keep it on the equivalent cell — it is never lost.</summary>
    public DateTime FocusedDate
    {
        get => _focusedDate;
        set
        {
            var d = value.Date;
            if (_focusedDate == d)
                return;
            _focusedDate = d;
            SyncDisplayToFocus();
            Invalidate();
        }
    }

    /// <summary>Keeps grid focus on the equivalent cell whenever the displayed period moves under it
    /// (chevrons, title zoom, an external DisplayDate write) — focus is never lost off-view.</summary>
    private void SyncFocusToDisplay()
    {
        switch (_displayMode)
        {
            case CalendarDisplayMode.Month:
                if (_focusedDate.Year != _displayDate.Year || _focusedDate.Month != _displayDate.Month)
                    _focusedDate = new DateTime(
                        _displayDate.Year,
                        _displayDate.Month,
                        Math.Min(_focusedDate.Day, DateTime.DaysInMonth(_displayDate.Year, _displayDate.Month))
                    );
                break;
            case CalendarDisplayMode.Year:
                if (_focusedDate.Year != _displayDate.Year)
                    _focusedDate = new DateTime(
                        _displayDate.Year,
                        _focusedDate.Month,
                        Math.Min(_focusedDate.Day, DateTime.DaysInMonth(_displayDate.Year, _focusedDate.Month))
                    );
                break;
            case CalendarDisplayMode.Decade:
                int decadeStart = _displayDate.Year / 10 * 10;
                if (_focusedDate.Year < decadeStart - 1 || _focusedDate.Year > decadeStart + 10)
                {
                    // Equivalent tile = same year-within-decade position.
                    int year = Math.Clamp(decadeStart + (_focusedDate.Year % 10 + 10) % 10, 1, 9999);
                    _focusedDate = new DateTime(
                        year,
                        _focusedDate.Month,
                        Math.Min(_focusedDate.Day, DateTime.DaysInMonth(year, _focusedDate.Month))
                    );
                }
                break;
        }
    }

    private void SyncDisplayToFocus()
    {
        switch (_displayMode)
        {
            case CalendarDisplayMode.Month:
                if (_focusedDate.Year != _displayDate.Year || _focusedDate.Month != _displayDate.Month)
                    DisplayDate = new DateTime(_focusedDate.Year, _focusedDate.Month, 1);
                break;
            case CalendarDisplayMode.Year:
                if (_focusedDate.Year != _displayDate.Year)
                    DisplayDate = new DateTime(_focusedDate.Year, _displayDate.Month, 1);
                break;
            case CalendarDisplayMode.Decade:
                int decadeStart = _displayDate.Year / 10 * 10;
                if (_focusedDate.Year < decadeStart - 1 || _focusedDate.Year > decadeStart + 10)
                    DisplayDate = new DateTime(_focusedDate.Year, _displayDate.Month, 1);
                break;
        }
    }

    // ── Events ──

    public event Action<DateTime?>? SelectedDateChanged;
    public event Action<DateTime>? DisplayDateChanged;

    /// <summary>Raised on every range transition: first press (start, null), commit (start, end),
    /// restart (newStart, null), or an external endpoint write.</summary>
    public event Action<DateTime?, DateTime?>? RangeChanged;

    // ── Construction ──

    public Calendar()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    protected override string GetWindowClassName() => "DarkraiseCalendar";

    // ── Box model ──

    // No container-level FocusRing: focus-visible renders on the focused day face instead
    // (grid focus — exactly one cell holds it at a time).
    protected override BoxStyle ComputeBoxStyle() =>
        new BoxStyle
        {
            Background = Tokens.SurfaceRaised,
            BorderColor = IsFocused ? Tokens.BorderFocus : Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            ClipChildren = true,
        };

    // date-time.md Calendar States: hover plates step one visible rung above what they rest on —
    // the calendar's always-painted SurfaceRaised plate standalone (→ Surface2), or the overlay
    // behind it when hosted in a picker popover (→ Surface3, §3.1). restFill Raised folds the
    // container fill into the host resolution (DR-36).
    private Color HoverPlateFill(ThemeTokens tokens) => tokens.HoverStepFor(HostSurface, SurfaceLevel.Raised);

    private int NaturalHeight => ShowTodayButton ? DefaultHeight : DefaultHeight - FooterHeight;

    public override Size MeasureOverride(Size available)
    {
        var w = HasExplicitWidth ? AuthoredWidth : DefaultWidth;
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
        bool canPrev = CanNavigatePrev;
        bool canNext = CanNavigateNext;

        // Hover plates — the exact rects the hit-tests use, so the affordance
        // never lights up without the click landing (and vice versa).
        if (_hoveredPrev && canPrev)
            ctx.FillRoundedRect(prevRect.X, prevRect.Y, prevRect.Width, prevRect.Height, tokens.RadiusSm, HoverPlateFill(tokens));
        if (_hoveredNext && canNext)
            ctx.FillRoundedRect(nextRect.X, nextRect.Y, nextRect.Width, nextRect.Height, tokens.RadiusSm, HoverPlateFill(tokens));

        const float navIconSize = 16f;
        IconPainter.Stroke(
            ctx,
            IconKind.ChevronLeft,
            prevRect.X + (prevRect.Width - navIconSize) / 2f,
            prevRect.Y + (prevRect.Height - navIconSize) / 2f,
            navIconSize,
            canPrev ? tokens.Foreground : Dim45(tokens.Foreground)
        );
        IconPainter.Stroke(
            ctx,
            IconKind.ChevronRight,
            nextRect.X + (nextRect.Width - navIconSize) / 2f,
            nextRect.Y + (nextRect.Height - navIconSize) / 2f,
            navIconSize,
            canNext ? tokens.Foreground : Dim45(tokens.Foreground)
        );

        // Title (clickable to switch view mode) with its own hover plate.
        var titleRect = GetTitleRect(area);
        if (_hoveredTitle)
            ctx.FillRoundedRect(
                titleRect.X,
                titleRect.Y,
                titleRect.Width,
                titleRect.Height,
                tokens.RadiusSm,
                HoverPlateFill(tokens)
            );
        ThemeRenderer.DrawText(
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
            CalendarDisplayMode.Year => _displayDate.Year.ToString(EffectiveCulture),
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
            ThemeRenderer.DrawText(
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
                ThemeRenderer.DrawText(
                    ctx,
                    day.ToString(EffectiveCulture),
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

        // ── Range band + endpoints (range mode) ──
        var (effFrom, effTo) = EffectiveRangePaint();
        if (effFrom is { } bandFrom && effTo is { } bandTo && bandFrom != bandTo)
            PaintRangeBands(ctx, tokens, gridLeft, gridTop, startOffset, daysInMonth, bandFrom, bandTo);

        // Committed endpoints (normalized) — the solid pills; a pending start is a lone endpoint.
        DateTime? endpointA = null;
        DateTime? endpointB = null;
        if (_selectionMode == CalendarSelectionMode.Range && _rangeStart is { } rs)
        {
            if (_rangeEnd is { } re)
            {
                endpointA = rs <= re ? rs : re;
                endpointB = rs <= re ? re : rs;
            }
            else
            {
                endpointA = rs;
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
            bool isSelected =
                _selectionMode != CalendarSelectionMode.Range && _selectedDate.HasValue && _selectedDate.Value.Date == date;
            bool isHovered = day == _hoveredDay;
            bool inRange = date >= MinDate && date <= MaxDate;
            bool isEndpoint = date == endpointA || date == endpointB;
            bool inBand = effFrom is { } bf && effTo is { } bt && date >= bf && date <= bt;
            bool previewHover = _selectionMode == CalendarSelectionMode.Range && _rangePending && isHovered && inRange;
            bool hoverable = inRange && _selectionMode != CalendarSelectionMode.None;

            float circleSize = CellSize - 4f;
            float circleX = cellX + (CellSize - circleSize) / 2f;
            float circleY = cellY + (CellSize - circleSize) / 2f;

            if (isSelected)
            {
                ctx.FillRoundedRect(
                    circleX,
                    circleY,
                    circleSize,
                    circleSize,
                    tokens.RadiusSm,
                    WithSelectionFade(tokens.Primary.Base)
                );
            }
            else if (isEndpoint)
            {
                // Solid Primary pill, RadiusMd on the OUTER corners only (band side stays square).
                float endpointRadius = MathF.Min(tokens.RadiusMd, circleSize / 2f);
                ctx.FillRoundedRect(
                    circleX,
                    circleY,
                    circleSize,
                    circleSize,
                    EndpointCorners(date, effFrom, effTo, endpointRadius),
                    WithSelectionFade(tokens.Primary.Base)
                );
            }
            else if (isHovered && hoverable && !previewHover && !inBand)
            {
                if (isToday)
                    ctx.FillRoundedRectWithBorder(
                        circleX,
                        circleY,
                        circleSize,
                        circleSize,
                        tokens.RadiusSm,
                        HoverPlateFill(tokens),
                        tokens.Primary.Base,
                        1f
                    );
                else
                    ctx.FillRoundedRect(circleX, circleY, circleSize, circleSize, tokens.RadiusSm, HoverPlateFill(tokens));
            }
            else if (isToday && inRange)
            {
                ctx.DrawRoundedRect(circleX, circleY, circleSize, circleSize, tokens.RadiusSm, tokens.Primary.Base, 1f);
            }

            // Preview: the hovered candidate endpoint gets a 1px BorderFocus outline, not a fill.
            if (previewHover && !isEndpoint)
                ctx.DrawRoundedRect(circleX, circleY, circleSize, circleSize, tokens.RadiusSm, tokens.BorderFocus, 1f);

            Color textColor;
            if (!inRange)
                textColor = new Color(
                    tokens.ForegroundSubtle.R,
                    tokens.ForegroundSubtle.G,
                    tokens.ForegroundSubtle.B,
                    (byte)(tokens.ForegroundSubtle.A / 2)
                );
            else if (isSelected || isEndpoint)
                textColor = tokens.Primary.Foreground;
            else
                textColor = tokens.Foreground;

            ThemeRenderer.DrawText(
                ctx,
                day.ToString(EffectiveCulture),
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

                ThemeRenderer.DrawText(
                    ctx,
                    (i + 1).ToString(EffectiveCulture),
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

        // ── Grid focus-visible: 1px BorderFocus + halo on the focused day face (keyboard only) ──
        if (IsFocusVisible && _focusedDate.Year == year && _focusedDate.Month == month)
        {
            int focusIndex = startOffset + _focusedDate.Day - 1;
            float faceSize = CellSize - 4f;
            float faceX = gridLeft + focusIndex % Cols * CellSize + 2f;
            float faceY = gridTop + focusIndex / Cols * CellSize + 2f;
            PaintFocusRingOnFace(ctx, tokens, faceX, faceY, faceSize);
        }
    }

    /// <summary>Effective range for painting: the committed (normalized) range, or — while an
    /// endpoint is pending — start through the hovered valid day (the live preview). Degenerate
    /// (from == to) means the lone start pill with no band.</summary>
    private (DateTime? From, DateTime? To) EffectiveRangePaint()
    {
        if (_selectionMode != CalendarSelectionMode.Range || _rangeStart is not { } start)
            return (null, null);
        if (_rangeEnd is { } end)
            return start <= end ? (start, end) : (end, start);
        if (_rangePending && _hoveredDay >= 1)
        {
            var hovered = new DateTime(_displayDate.Year, _displayDate.Month, _hoveredDay);
            if (hovered >= MinDate && hovered <= MaxDate)
                return hovered < start ? (hovered, start) : (start, hovered);
        }
        return (start, start);
    }

    /// <summary>One rounded-rect fill per row-run — never per-cell 14% fills (they seam in the
    /// gutters). The band runs edge-to-edge through the gutters; caps clamp to run-height/2.</summary>
    private void PaintRangeBands(
        IDrawingContext ctx,
        ThemeTokens tokens,
        float gridLeft,
        float gridTop,
        int startOffset,
        int daysInMonth,
        DateTime from,
        DateTime to
    )
    {
        int year = _displayDate.Year;
        int month = _displayDate.Month;
        var monthFirst = new DateTime(year, month, 1);
        var monthLast = new DateTime(year, month, daysInMonth);
        if (to < monthFirst || from > monthLast)
            return;

        int fromDay = from <= monthFirst ? 1 : from.Day;
        int toDay = to >= monthLast ? daysInMonth : to.Day;
        int idxFrom = startOffset + fromDay - 1;
        int idxTo = startOffset + toDay - 1;

        float face = CellSize - 4f;
        float radius = MathF.Min(tokens.RadiusMd, face / 2f);
        var fill = WithSelectionFade(tokens.SelectionFill);

        for (int row = idxFrom / Cols; row <= idxTo / Cols; row++)
        {
            int colA = Math.Max(idxFrom, row * Cols) - row * Cols;
            int colB = Math.Min(idxTo, row * Cols + Cols - 1) - row * Cols;
            float x = gridLeft + colA * CellSize + 2f;
            float y = gridTop + row * CellSize + 2f;
            float w = (colB - colA) * CellSize + face;
            ctx.FillRoundedRect(x, y, w, face, radius, fill);
        }
    }

    [ThemeExempt(
        "the zeros square the range band's shared inner corners — only the endpoint caps round (date-time.md "
            + "renders the range as one strip); structural geometry, the cap radius is caller-supplied and token-derived"
    )]
    private static CornerRadius EndpointCorners(DateTime date, DateTime? effFrom, DateTime? effTo, float radius)
    {
        bool leftCap = date == effFrom;
        bool rightCap = date == effTo;
        if (leftCap == rightCap)
            return new CornerRadius(radius);
        return leftCap ? new CornerRadius(radius, 0, 0, radius) : new CornerRadius(0, radius, radius, 0);
    }

    private static void PaintFocusRingOnFace(IDrawingContext ctx, ThemeTokens tokens, float x, float y, float size)
    {
        ctx.DrawRoundedRect(x, y, size, size, tokens.RadiusSm, tokens.BorderFocus, 1f);
        var halo = tokens.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        ctx.DrawRoundedRect(x - 2f, y - 2f, size + 4f, size + 4f, tokens.RadiusSm + 2f, halo, ThemeTokens.FocusHaloWidth);
    }

    private static Color Dim45(Color c) => c.WithAlpha((byte)(c.A * 0.45f));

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

            bool enabled = MonthTileEnabled(_displayDate.Year, i + 1);
            bool isCurrentMonth = i + 1 == DateTime.Today.Month && _displayDate.Year == DateTime.Today.Year;
            bool isSelectedMonth =
                _selectedDate.HasValue && _selectedDate.Value.Month == i + 1 && _selectedDate.Value.Year == _displayDate.Year;
            bool isHovered = _hoveredCell == i && enabled;

            float sq = MathF.Min(cellW, cellH) - 8f;
            float sqX = cellX + (cellW - sq) / 2f;
            float sqY = cellY + (cellH - sq) / 2f;

            if (isSelectedMonth)
            {
                ctx.FillRoundedRect(sqX, sqY, sq, sq, tokens.RadiusSm, tokens.Primary.Base);
            }
            else
            {
                // §M#26: the current-period outline survives hover — fill first, outline on top.
                if (isHovered)
                    ctx.FillRoundedRect(sqX, sqY, sq, sq, tokens.RadiusSm, HoverPlateFill(tokens));
                if (isCurrentMonth)
                    ctx.DrawRoundedRect(sqX, sqY, sq, sq, tokens.RadiusSm, tokens.Primary.Base, 1f);
            }

            Color textColor =
                isSelectedMonth ? tokens.Primary.Foreground
                : !enabled ? Dim45(tokens.Foreground)
                : tokens.Foreground;
            ThemeRenderer.DrawText(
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

        if (IsFocusVisible && _focusedDate.Year == _displayDate.Year)
            PaintTileFocus(ctx, tokens, contentArea, _focusedDate.Month - 1);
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

            bool enabled = YearTileEnabled(displayYear);
            bool isOutside = i == 0 || i == 11;
            bool isCurrentYear = displayYear == DateTime.Today.Year;
            bool isSelectedYear = _selectedDate.HasValue && _selectedDate.Value.Year == displayYear;
            bool isHovered = _hoveredCell == i && enabled;

            float sq = MathF.Min(cellW, cellH) - 8f;
            float sqX = cellX + (cellW - sq) / 2f;
            float sqY = cellY + (cellH - sq) / 2f;

            if (isSelectedYear)
            {
                ctx.FillRoundedRect(sqX, sqY, sq, sq, tokens.RadiusSm, tokens.Primary.Base);
            }
            else
            {
                // §M#26: the current-period outline survives hover — fill first, outline on top.
                if (isHovered)
                    ctx.FillRoundedRect(sqX, sqY, sq, sq, tokens.RadiusSm, HoverPlateFill(tokens));
                if (isCurrentYear)
                    ctx.DrawRoundedRect(sqX, sqY, sq, sq, tokens.RadiusSm, tokens.Primary.Base, 1f);
            }

            Color textColor =
                isSelectedYear ? tokens.Primary.Foreground
                : !enabled ? Dim45(tokens.Foreground)
                : isOutside ? tokens.ForegroundSubtle
                : tokens.Foreground;

            ThemeRenderer.DrawText(
                ctx,
                displayYear.ToString(EffectiveCulture),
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

        if (IsFocusVisible && _focusedDate.Year >= decadeStart - 1 && _focusedDate.Year <= decadeStart + 10)
            PaintTileFocus(ctx, tokens, contentArea, _focusedDate.Year - (decadeStart - 1));
    }

    /// <summary>Focus-visible on a Year/Decade tile: same 1px BorderFocus + halo recipe as the day face.</summary>
    private static void PaintTileFocus(IDrawingContext ctx, ThemeTokens tokens, Layout.Rectangle contentArea, int index)
    {
        float cellW = contentArea.Width / (float)YearCols;
        float gridTop = contentArea.Y + HeaderHeight + 8f;
        float cellH = (contentArea.Height - HeaderHeight - 8f) / YearRows;
        int row = index / YearCols;
        int col = index % YearCols;
        float cellX = contentArea.X + col * cellW;
        float cellY = gridTop + row * cellH;
        float sq = MathF.Min(cellW, cellH) - 8f;
        float sqX = cellX + (cellW - sq) / 2f;
        float sqY = cellY + (cellH - sq) / 2f;
        PaintFocusRingOnFace(ctx, tokens, sqX, sqY, sq);
    }

    /// <summary>§M#27: a month tile is selectable when any of its days falls inside Min/Max.</summary>
    private bool MonthTileEnabled(int year, int month) =>
        new DateTime(year, month, DateTime.DaysInMonth(year, month)) >= MinDate && new DateTime(year, month, 1) <= MaxDate;

    /// <summary>§M#27: a year tile is selectable when the year intersects Min/Max (and is representable).</summary>
    private bool YearTileEnabled(int year) => year >= 1 && year <= 9999 && year >= MinDate.Year && year <= MaxDate.Year;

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
            ctx.FillRoundedRect(btn.X, btn.Y, btn.Width, btn.Height, tokens.RadiusSm, HoverPlateFill(tokens));
        }

        var textColor = todayInRange ? tokens.Primary.Base : tokens.ForegroundSubtle;
        ThemeRenderer.DrawText(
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
    private static int HitTestCell(int x, int y, Layout.Rectangle contentArea)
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

    private static Layout.Rectangle GetPrevArrowRect(Layout.Rectangle area)
    {
        float gridLeft = area.X + (area.Width - Cols * CellSize) / 2f;
        int cx = (int)(gridLeft + 12f);
        int cy = area.Y + HeaderHeight / 2;
        return new Layout.Rectangle(cx - NavButtonSize / 2, cy - NavButtonSize / 2, NavButtonSize, NavButtonSize);
    }

    private static Layout.Rectangle GetNextArrowRect(Layout.Rectangle area)
    {
        float gridLeft = area.X + (area.Width - Cols * CellSize) / 2f;
        int cx = (int)(gridLeft + Cols * CellSize - 12f);
        int cy = area.Y + HeaderHeight / 2;
        return new Layout.Rectangle(cx - NavButtonSize / 2, cy - NavButtonSize / 2, NavButtonSize, NavButtonSize);
    }

    private Layout.Rectangle GetTitleRect(Layout.Rectangle area)
    {
        var (tw, _) = ThemeRenderer.MeasureText(CurrentTitle(), Tokens.FontSizeMd, Tokens.FontWeightBold);
        int w = (int)MathF.Ceiling(tw) + 16;
        int h = 24;
        int x = area.X + (area.Width - w) / 2;
        int y = area.Y + (HeaderHeight - h) / 2;
        return new Layout.Rectangle(x, y, w, h);
    }

    private static Layout.Rectangle GetTodayButtonRect(Layout.Rectangle contentArea)
    {
        int footerTop = contentArea.Y + contentArea.Height - FooterHeight;
        int x = contentArea.X + (contentArea.Width - TodayButtonWidth) / 2;
        int y = footerTop + (FooterHeight - TodayButtonHeight) / 2;
        return new Layout.Rectangle(x, y, TodayButtonWidth, TodayButtonHeight);
    }

    private static bool Contains(Layout.Rectangle r, int x, int y) =>
        x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    private static bool HitTestPrevArrow(int x, int y, Layout.Rectangle contentArea) =>
        Contains(GetPrevArrowRect(contentArea), x, y);

    private static bool HitTestNextArrow(int x, int y, Layout.Rectangle contentArea) =>
        Contains(GetNextArrowRect(contentArea), x, y);

    private bool HitTestHeaderTitle(int x, int y, Layout.Rectangle contentArea) => Contains(GetTitleRect(contentArea), x, y);

    private static bool HitTestTodayButton(int x, int y, Layout.Rectangle contentArea) =>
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

        bool prevArrow = HitTestPrevArrow(x, y, mainArea) && CanNavigatePrev;
        bool nextArrow = HitTestNextArrow(x, y, mainArea) && CanNavigateNext;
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
            bool dayInteractive = false;
            if (day >= 1 && _selectionMode != CalendarSelectionMode.None)
            {
                var date = new DateTime(_displayDate.Year, _displayDate.Month, day);
                dayInteractive = date >= MinDate && date <= MaxDate;
            }
            interactive = dayInteractive || prevArrow || nextArrow || title || today;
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
            interactive = cell >= 0 && cell < 12 && TileEnabledAt(cell) || prevArrow || nextArrow || title || today;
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

        // Today button in footer — DR-35: navigates display + grid focus to today WITHOUT selecting,
        // unless TodaySelectsDate opts in (then today runs through the normal click's selection path).
        if (ShowTodayButton && HitTestTodayButton(x, y, ca))
        {
            var today = DateTime.Today;
            if (today >= MinDate && today <= MaxDate)
            {
                DisplayMode = CalendarDisplayMode.Month;
                DisplayDate = new DateTime(today.Year, today.Month, 1);
                _focusedDate = today;
                if (TodaySelectsDate)
                    CommitDateSelection(today);
                Invalidate();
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

        CommitDateSelection(date);
    }

    /// <summary>The single/range selection reaction to a date being clicked — shared by an actual
    /// cell click and, when <see cref="TodaySelectsDate"/> opts in, the Today shortcut.</summary>
    private void CommitDateSelection(DateTime date)
    {
        switch (_selectionMode)
        {
            case CalendarSelectionMode.One:
                SelectedDate = date;
                break;
            case CalendarSelectionMode.Range:
                RangePress(date);
                break;
        }
    }

    private void HandleYearCellClick(int x, int y, Layout.Rectangle ca)
    {
        int cell = HitTestCell(x, y, ca);
        if (cell < 0 || cell >= 12 || !MonthTileEnabled(_displayDate.Year, cell + 1))
            return;

        int month = cell + 1;
        DisplayMode = CalendarDisplayMode.Month;
        DisplayDate = new DateTime(_displayDate.Year, month, 1);
    }

    private void HandleDecadeCellClick(int x, int y, Layout.Rectangle ca)
    {
        int cell = HitTestCell(x, y, ca);
        if (cell < 0 || cell >= 12)
            return;

        int decadeStart = _displayDate.Year / 10 * 10;
        int newYear = decadeStart - 1 + cell;
        if (!YearTileEnabled(newYear))
            return;

        DisplayMode = CalendarDisplayMode.Year;
        DisplayDate = new DateTime(newYear, _displayDate.Month, 1);
    }

    /// <summary>Whether the Year/Decade tile at <paramref name="cell"/> is inside Min/Max (§M#27).</summary>
    private bool TileEnabledAt(int cell) =>
        _displayMode == CalendarDisplayMode.Year
            ? MonthTileEnabled(_displayDate.Year, cell + 1)
            : YearTileEnabled(_displayDate.Year / 10 * 10 - 1 + cell);

    /// <summary>The range machine: first press sets a pending start; the second commits the
    /// chronologically normalized pair; pressing with a complete range starts a new one.</summary>
    private void RangePress(DateTime date)
    {
        if (_rangePending && _rangeStart is { } start)
        {
            _rangeStart = date <= start ? date : start;
            _rangeEnd = date <= start ? start : date;
            _rangePending = false;
        }
        else
        {
            _rangeStart = date;
            _rangeEnd = null;
            _rangePending = true;
        }
        _focusedDate = date;
        StartSelectionFade();
        Invalidate();
        RangeChanged?.Invoke(_rangeStart, _rangeEnd);
    }

    // ── Keyboard handling (grid focus — selection only via Enter/Space/click) ──

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        bool ctrl = InputState.IsKeyDown(0x11); // VK_CONTROL
        bool shift = InputState.IsKeyDown(0x10); // VK_SHIFT
        return HandleKey(keyCode, ctrl, shift);
    }

    private bool HandleKey(int keyCode, bool ctrl, bool shift)
    {
        switch (keyCode)
        {
            case 0x1B: // VK_ESCAPE — cancel a pending range endpoint back to start-only BEFORE any
                // overlay Esc stack sees the key; returns true exactly then, otherwise bubbles.
                if (_selectionMode == CalendarSelectionMode.Range && _rangePending)
                {
                    _rangePending = false;
                    Invalidate();
                    return true;
                }
                return false;

            case VkReturn:
            case VkSpace:
                return ActivateFocused();

            case 0x21: // VK_PRIOR (Page Up)
                return MoveFocusPage(-1, shift);
            case 0x22: // VK_NEXT (Page Down)
                return MoveFocusPage(1, shift);

            case 0x24: // VK_HOME — first day of the focused week
                return MoveFocusToWeekEdge(toStart: true);
            case 0x23: // VK_END — last day of the focused week
                return MoveFocusToWeekEdge(toStart: false);

            case 0x25: // VK_LEFT
                return MoveFocusBy(-1);
            case 0x27: // VK_RIGHT
                return MoveFocusBy(1);
            case 0x26: // VK_UP
                return ctrl ? ZoomOut() : MoveFocusBy(-GridColumns);
            case 0x28: // VK_DOWN
                return MoveFocusBy(GridColumns);
        }
        return false;
    }

    private int GridColumns => _displayMode == CalendarDisplayMode.Month ? Cols : YearCols;

    /// <summary>Enter/Space: select the focused day (Single/Range) or zoom into the focused tile.</summary>
    private bool ActivateFocused()
    {
        switch (_displayMode)
        {
            case CalendarDisplayMode.Month:
                if (_selectionMode == CalendarSelectionMode.None)
                    return false;
                if (_focusedDate < MinDate || _focusedDate > MaxDate)
                    return true;
                if (_selectionMode == CalendarSelectionMode.One)
                    SelectedDate = _focusedDate;
                else
                    RangePress(_focusedDate);
                return true;

            case CalendarDisplayMode.Year:
                if (!MonthTileEnabled(_focusedDate.Year, _focusedDate.Month))
                    return true;
                DisplayMode = CalendarDisplayMode.Month;
                DisplayDate = new DateTime(_focusedDate.Year, _focusedDate.Month, 1);
                return true;

            default:
                if (!YearTileEnabled(_focusedDate.Year))
                    return true;
                DisplayMode = CalendarDisplayMode.Year;
                DisplayDate = new DateTime(_focusedDate.Year, _focusedDate.Month, 1);
                return true;
        }
    }

    private bool ZoomOut()
    {
        IsFocusVisible = true;
        DisplayMode = _displayMode == CalendarDisplayMode.Month ? CalendarDisplayMode.Year : CalendarDisplayMode.Decade;
        return true;
    }

    /// <summary>Arrows: ±1 / ±columns in the current view's unit (days, months, or years),
    /// auto-paging the display across period boundaries. Blocked (but consumed) at Min/Max.</summary>
    private bool MoveFocusBy(int delta)
    {
        IsFocusVisible = true;
        DateTime candidate;
        switch (_displayMode)
        {
            case CalendarDisplayMode.Month:
            {
                long ticks = _focusedDate.Ticks + delta * TimeSpan.TicksPerDay;
                if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
                    return true;
                candidate = new DateTime(ticks);
                if (candidate < MinDate || candidate > MaxDate)
                    return true;
                break;
            }
            case CalendarDisplayMode.Year:
            {
                int index = MonthIndexOf(_focusedDate.Year, _focusedDate.Month) + delta;
                if (index < MonthIndexOf(1, 1) || index > MonthIndexOf(9999, 12))
                    return true;
                int y = index / 12;
                int m = index % 12 + 1;
                if (!MonthTileEnabled(y, m))
                    return true;
                candidate = new DateTime(y, m, Math.Min(_focusedDate.Day, DateTime.DaysInMonth(y, m)));
                break;
            }
            default:
            {
                int y = _focusedDate.Year + delta;
                if (!YearTileEnabled(y))
                    return true;
                candidate = new DateTime(
                    y,
                    _focusedDate.Month,
                    Math.Min(_focusedDate.Day, DateTime.DaysInMonth(y, _focusedDate.Month))
                );
                break;
            }
        }
        SetFocusedDateInternal(candidate);
        return true;
    }

    /// <summary>PageUp/PageDown: ±1 month (±1 year with Shift) in Month view; ±1 year in Year view;
    /// ±10 years in Decade view. The equivalent cell keeps focus (same day-of-month, clamped).</summary>
    private bool MoveFocusPage(int direction, bool shift)
    {
        IsFocusVisible = true;
        DateTime candidate;
        switch (_displayMode)
        {
            case CalendarDisplayMode.Month:
            {
                int index = MonthIndexOf(_focusedDate.Year, _focusedDate.Month) + (shift ? direction * 12 : direction);
                if (index < MonthIndexOf(1, 1) || index > MonthIndexOf(9999, 12))
                    return true;
                int y = index / 12;
                int m = index % 12 + 1;
                candidate = new DateTime(y, m, Math.Min(_focusedDate.Day, DateTime.DaysInMonth(y, m)));
                if (candidate < MinDate)
                    candidate = MinDate.Date >= MinDate ? MinDate.Date : MinDate.Date.AddDays(1);
                else if (candidate > MaxDate)
                    candidate = MaxDate.Date;
                if (candidate < MinDate || candidate > MaxDate)
                    return true;
                break;
            }
            case CalendarDisplayMode.Year:
            {
                int y = _focusedDate.Year + direction;
                if (!YearTileEnabled(y))
                    return true;
                candidate = new DateTime(
                    y,
                    _focusedDate.Month,
                    Math.Min(_focusedDate.Day, DateTime.DaysInMonth(y, _focusedDate.Month))
                );
                break;
            }
            default:
            {
                int y = _focusedDate.Year + direction * 10;
                if (!YearTileEnabled(y))
                    return true;
                candidate = new DateTime(
                    y,
                    _focusedDate.Month,
                    Math.Min(_focusedDate.Day, DateTime.DaysInMonth(y, _focusedDate.Month))
                );
                break;
            }
        }
        SetFocusedDateInternal(candidate);
        return true;
    }

    private bool MoveFocusToWeekEdge(bool toStart)
    {
        if (_displayMode != CalendarDisplayMode.Month)
            return false;
        IsFocusVisible = true;
        int col = ((int)_focusedDate.DayOfWeek - (int)FirstDayOfWeek + 7) % 7;
        int delta = toStart ? -col : 6 - col;
        long ticks = _focusedDate.Ticks + delta * TimeSpan.TicksPerDay;
        if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
            return true;
        var candidate = new DateTime(ticks);
        // Clamp back inside Min/Max toward the current focus (a week edge may hang past a bound).
        while (candidate < MinDate && candidate < _focusedDate)
            candidate = candidate.AddDays(1);
        while (candidate > MaxDate && candidate > _focusedDate)
            candidate = candidate.AddDays(-1);
        if (candidate < MinDate || candidate > MaxDate)
            return true;
        SetFocusedDateInternal(candidate);
        return true;
    }

    private void SetFocusedDateInternal(DateTime candidate)
    {
        if (_focusedDate != candidate)
        {
            _focusedDate = candidate;
            SyncDisplayToFocus();
        }
        Invalidate();
    }

    private static int MonthIndexOf(int year, int month) => year * 12 + month - 1;

    // ── Navigation ──

    public void NavigateMonth(int delta)
    {
        var target = _displayDate.AddMonths(delta);
        DisplayDate = new DateTime(target.Year, target.Month, 1);
    }

    public void NavigateToToday()
    {
        var today = DateTime.Today;
        DisplayDate = new DateTime(today.Year, today.Month, 1);
        _focusedDate = today;
        if (TodaySelectsDate && today >= MinDate && today <= MaxDate)
            CommitDateSelection(today);
        Invalidate();
    }

    /// <summary>Chevron nav is gated when it would pass Min/Max (§M#27); the icons render at 45%.</summary>
    private bool CanNavigatePrev =>
        _displayMode switch
        {
            CalendarDisplayMode.Month => MonthIndexOf(_displayDate.Year, _displayDate.Month) - 1
                >= MonthIndexOf(MinDate.Year, MinDate.Month),
            CalendarDisplayMode.Year => _displayDate.Year - 1 >= MinDate.Year,
            _ => _displayDate.Year / 10 * 10 - 1 >= Math.Max(MinDate.Year, 1),
        };

    private bool CanNavigateNext =>
        _displayMode switch
        {
            CalendarDisplayMode.Month => MonthIndexOf(_displayDate.Year, _displayDate.Month) + 1
                <= MonthIndexOf(MaxDate.Year, MaxDate.Month),
            CalendarDisplayMode.Year => _displayDate.Year + 1 <= MaxDate.Year,
            _ => _displayDate.Year / 10 * 10 + 10 <= Math.Min(MaxDate.Year, 9999),
        };

    private void NavigatePrev()
    {
        if (!CanNavigatePrev)
            return;
        switch (_displayMode)
        {
            case CalendarDisplayMode.Month:
                NavigateMonth(-1);
                break;
            case CalendarDisplayMode.Year:
                DisplayDate = new DateTime(_displayDate.Year - 1, _displayDate.Month, 1);
                break;
            case CalendarDisplayMode.Decade:
                DisplayDate = new DateTime(Math.Max(1, _displayDate.Year - 10), _displayDate.Month, 1);
                break;
        }
    }

    private void NavigateNext()
    {
        if (!CanNavigateNext)
            return;
        switch (_displayMode)
        {
            case CalendarDisplayMode.Month:
                NavigateMonth(1);
                break;
            case CalendarDisplayMode.Year:
                DisplayDate = new DateTime(_displayDate.Year + 1, _displayDate.Month, 1);
                break;
            case CalendarDisplayMode.Decade:
                DisplayDate = new DateTime(Math.Min(9999, _displayDate.Year + 10), _displayDate.Month, 1);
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

    // ── Selection-fill micro fade (90ms motion token, own clock — the CL-17 pattern) ──

    private bool _selectionFadeActive;
    private float _selectionFadeElapsed;

    private void StartSelectionFade()
    {
        if (ThemeTokens.MotionMicroMs <= 0f)
            return; // reduced motion snaps
        var scheduler = OwnerWindow?.FrameScheduler;
        if (scheduler is null)
            return; // no clock to drive the fade — paint settled
        _selectionFadeActive = true;
        _selectionFadeElapsed = 0f;
        scheduler.RegisterContinuous(this);
    }

    private float SelectionFadeProgress
    {
        get
        {
            if (!_selectionFadeActive)
                return 1f;
            float dur = ThemeTokens.MotionMicroMs;
            return dur <= 0f ? 1f : Easing.Entrance(Math.Clamp(_selectionFadeElapsed / dur, 0f, 1f));
        }
    }

    private Color WithSelectionFade(Color color)
    {
        float progress = SelectionFadeProgress;
        return progress >= 1f ? color : color.WithAlpha((byte)(color.A * progress));
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (!_selectionFadeActive)
        {
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
            return;
        }
        _selectionFadeElapsed += deltaMs;
        float dur = ThemeTokens.MotionMicroMs;
        if (dur <= 0f || _selectionFadeElapsed >= dur)
        {
            _selectionFadeActive = false;
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
        }
        Invalidate();
    }

    protected override void OnDisposing()
    {
        OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
        base.OnDisposing();
    }

    // ── Test seams (HWND-free suite) ──

    internal bool HandleKeyForTest(int keyCode, bool ctrl = false, bool shift = false) => HandleKey(keyCode, ctrl, shift);

    internal bool IsRangePendingForTest => _rangePending;

    internal float SelectionFadeProgressForTest => SelectionFadeProgress;

    internal void TickForTest(float deltaMs) => ((IFrameTickable)this).OnFrameTick(deltaMs);
}
