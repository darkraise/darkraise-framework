namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class DatePicker : Control
{
    public DatePicker() { Cursor = CursorType.Hand; Focusable = true; UsesBoxModel = true; }

    private DateTime? _selectedDate;
    private CalendarPopup? _popup;

    public DateTime? SelectedDate
    {
        get => _selectedDate;
        set
        {
            if (_selectedDate == value) return;
            _selectedDate = value;
            Invalidate();
            DateChanged?.Invoke(value);
        }
    }

    public DateTime MinDate { get; set; } = DateTime.MinValue;
    public DateTime MaxDate { get; set; } = DateTime.MaxValue;
    public string Format { get; set; } = "yyyy-MM-dd";
    public string Placeholder { get; set; } = "Select date";

    private DateTimeFormat _displayFormat = DateTimeFormat.IsoDate;
    /// <summary>
    /// Preset display format. Setting this overrides the Format string.
    /// Set to DateTimeFormat.Custom to use the Format string directly.
    /// </summary>
    public DateTimeFormat DisplayFormat
    {
        get => _displayFormat;
        set
        {
            _displayFormat = value;
            if (value != DateTimeFormat.Custom)
                Format = value.ToFormatString();
            Invalidate();
        }
    }
    public bool IsOpen { get; private set; }

    public event Action<DateTime?>? DateChanged;

    protected override string GetWindowClassName() => "DarkraiseDatePicker";

    protected internal override void OnClick()
    {
        base.OnClick();
        if (IsOpen)
            ClosePopup();
        else
            OpenPopup();
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var borderColor = IsOpen ? Tokens.BorderFocus
            : IsFocused ? Tokens.BorderFocus
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        return new BoxStyle
        {
            Background = Tokens.Surface1,
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocused ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var padding = Tokens.SpacingSm;

        // Calendar icon on right
        float iconSize = 16f;
        float iconRight = contentArea.X + w - padding - 4;
        float iconX = iconRight - iconSize;
        float iconY = contentArea.Y + (h - iconSize) / 2f;
        DrawCalendarIcon(ctx, iconX, iconY, iconSize, Tokens.ForegroundMuted);

        // Date text or placeholder
        var textX = contentArea.X + padding + 2;
        var textW = iconX - textX - padding;

        if (_selectedDate.HasValue)
        {
            var text = _selectedDate.Value.ToString(Format);
            Renderer.DrawText(ctx, text, Tokens.Foreground,
                textX, contentArea.Y, textW, h,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }
        else
        {
            Renderer.DrawText(ctx, Placeholder, Tokens.ForegroundSubtle,
                textX, contentArea.Y, textW, h,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HWND fallback: replicate box chrome manually.
        var style = CurrentBoxStyle;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        if (style.Background.HasValue && style.BorderColor.HasValue)
            e.Context.FillRoundedRectWithBorder(0, 0, w, h, style.Radius.Uniform,
                style.Background.Value, style.BorderColor.Value, style.BorderWidth);
        else if (style.Background.HasValue)
            e.Context.FillRoundedRect(0, 0, w, h, style.Radius.Uniform, style.Background.Value);
        else if (style.BorderColor.HasValue)
            e.Context.DrawRoundedRect(0, 0, w, h, style.Radius.Uniform, style.BorderColor.Value);

        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));

        if (style.FocusRing is { } ring)
            e.Context.DrawRoundedRect(-ring.Offset, -ring.Offset,
                w + ring.Offset * 2, h + ring.Offset * 2,
                style.Radius.Uniform + ring.Offset, ring.Color, ring.Width);
    }

    private void DrawCalendarIcon(IDrawingContext ctx, float x, float y, float size, Color color)
    {
        var pathData = IconData.GetPathData(IconKind.Calendar);
        if (pathData is null) return;

        float scale = size / 24f;

        var state = ctx.SaveState();
        ctx.Translate(x, y);
        ctx.Scale(scale, scale);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData);
        ctx.StrokePath(path, color, 2f / scale,
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }

    protected internal override void OnMouseEnter() { base.OnMouseEnter(); InvalidateBoxStyle(); }
    protected internal override void OnMouseLeave() { base.OnMouseLeave(); InvalidateBoxStyle(); }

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

    protected internal override void OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        switch (keyCode)
        {
            case 0x0D: // VK_RETURN
            case 0x20: // VK_SPACE
                if (!IsOpen)
                    OpenPopup();
                break;
            case 0x1B: // VK_ESCAPE
                if (IsOpen)
                    ClosePopup();
                break;
        }
    }

    public override Size MeasureOverride(Size available)
    {
        var h = Height > 0 ? Height : Tokens.ControlHeight;
        var w = Width > 0 ? Width : Math.Min(200, available.Width);
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        _popup?.Invalidate();
    }

    private void OpenPopup()
    {
        if (IsOpen) return;

        IsOpen = true;

        var pt = new POINT { X = 0, Y = Height };
        NativeMethods.ClientToScreen(Handle, ref pt);

        var displayMonth = _selectedDate ?? DateTime.Today;
        _popup = new CalendarPopup(this, displayMonth.Year, displayMonth.Month);
        _popup.Show(pt.X, pt.Y);

        InvalidateBoxStyle();
    }

    internal void ClosePopup()
    {
        if (!IsOpen) return;

        IsOpen = false;
        _popup?.Close();
        _popup = null;
        InvalidateBoxStyle();
    }

    internal void OnDateSelected(DateTime date)
    {
        if (date < MinDate || date > MaxDate) return;

        ClosePopup();
        SelectedDate = date;
        NativeMethods.SetFocus(Handle);
    }
}

internal class CalendarPopup : Control
{
    private readonly DatePicker _owner;
    private int _displayYear;
    private int _displayMonth;
    private int _hoveredDay = -1;

    private const int PopupWidth = 250;
    private const int HeaderHeight = 36;
    private const int DayHeaderHeight = 24;
    private const int CellSize = 32;
    private const int Rows = 6;
    private const int Cols = 7;
    private const int PopupPadding = 5;
    private const int PopupHeight = HeaderHeight + DayHeaderHeight + Rows * CellSize + PopupPadding * 2;

    private static readonly string[] DayNames = ["Su", "Mo", "Tu", "We", "Th", "Fr", "Sa"];

    public CalendarPopup(DatePicker owner, int year, int month)
    {
        _owner = owner;
        _displayYear = year;
        _displayMonth = month;
        UsesBoxModel = true;
    }

    protected override string GetWindowClassName() => "DarkraiseCalendarPopup";

    protected override uint GetWindowStyle() =>
        NativeConstants.WS_POPUP | NativeConstants.WS_CLIPCHILDREN;

    protected override uint GetWindowExStyle() =>
        NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE;

    protected override uint GetExtraClassStyle() => NativeConstants.CS_DROPSHADOW;

    public void Show(int screenX, int screenY)
    {
        CreateHandleCore(IntPtr.Zero, screenX, screenY, PopupWidth, PopupHeight);
        NativeMethods.ShowWindow(Handle, NativeConstants.SW_SHOWNORMAL);
    }

    public void Close()
    {
        DestroyHandle();
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeConstants.WM_ACTIVATE:
            {
                var activateState = unchecked((short)(long)wParam);
                if (activateState == NativeConstants.WA_INACTIVE)
                    _owner.ClosePopup();
                return IntPtr.Zero;
            }
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle
    {
        Background = Tokens.Surface1,
        BorderColor = Tokens.Border,
        BorderWidth = 1f,
        Radius = new CornerRadius(Tokens.RadiusMd),
        Shadows = BoxShadow.ShadowMd,
    };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var tokens = Tokens;

        var gridLeft = contentArea.X + (w - Cols * CellSize) / 2f;

        // ── Header: < Month Year > ──
        var headerY = contentArea.Y + PopupPadding;
        var monthYearText = new DateTime(_displayYear, _displayMonth, 1).ToString("MMMM yyyy");

        // Navigation arrows
        float arrowY = headerY + HeaderHeight / 2f;
        float arrowSize = 4f;
        float leftArrowX = gridLeft + 8;
        float rightArrowX = gridLeft + Cols * CellSize - 8;

        // Left arrow (<)
        ctx.DrawLine(leftArrowX, arrowY, leftArrowX - arrowSize, arrowY, tokens.Foreground, 1.5f);
        ctx.DrawLine(leftArrowX - arrowSize, arrowY - arrowSize, leftArrowX, arrowY, tokens.Foreground, 1.5f);
        ctx.DrawLine(leftArrowX - arrowSize, arrowY + arrowSize, leftArrowX, arrowY, tokens.Foreground, 1.5f);

        // Right arrow (>)
        ctx.DrawLine(rightArrowX, arrowY, rightArrowX + arrowSize, arrowY, tokens.Foreground, 1.5f);
        ctx.DrawLine(rightArrowX + arrowSize, arrowY - arrowSize, rightArrowX, arrowY, tokens.Foreground, 1.5f);
        ctx.DrawLine(rightArrowX + arrowSize, arrowY + arrowSize, rightArrowX, arrowY, tokens.Foreground, 1.5f);

        // Month/Year text centered
        Renderer.DrawText(ctx, monthYearText, tokens.Foreground,
            gridLeft + 24, headerY, Cols * CellSize - 48, HeaderHeight,
            tokens.FontSizeMd, tokens.FontWeightMedium,
            hAlign: 1, vAlign: 1);

        // ── Day-of-week headers ──
        var dayHeaderY = headerY + HeaderHeight;
        for (int col = 0; col < Cols; col++)
        {
            float cellX = gridLeft + col * CellSize;
            Renderer.DrawText(ctx, DayNames[col], tokens.ForegroundMuted,
                cellX, dayHeaderY, CellSize, DayHeaderHeight,
                tokens.FontSizeSm, tokens.FontWeightMedium,
                hAlign: 1, vAlign: 1);
        }

        // ── Day grid ──
        var firstDay = new DateTime(_displayYear, _displayMonth, 1);
        int startDayOfWeek = (int)firstDay.DayOfWeek;
        int daysInMonth = DateTime.DaysInMonth(_displayYear, _displayMonth);
        var today = DateTime.Today;
        var gridTop = dayHeaderY + DayHeaderHeight;

        // Previous month days
        int prevMonth = _displayMonth == 1 ? 12 : _displayMonth - 1;
        int prevYear = _displayMonth == 1 ? _displayYear - 1 : _displayYear;
        int daysInPrevMonth = DateTime.DaysInMonth(prevYear, prevMonth);

        for (int i = 0; i < startDayOfWeek; i++)
        {
            int day = daysInPrevMonth - startDayOfWeek + 1 + i;
            float cellX = gridLeft + i * CellSize;
            float cellY = gridTop;

            Renderer.DrawText(ctx, day.ToString(), tokens.ForegroundSubtle,
                cellX, cellY, CellSize, CellSize,
                tokens.FontSizeMd, tokens.FontWeightNormal,
                hAlign: 1, vAlign: 1);
        }

        // Current month days
        for (int day = 1; day <= daysInMonth; day++)
        {
            int gridIndex = startDayOfWeek + day - 1;
            int row = gridIndex / Cols;
            int col = gridIndex % Cols;
            float cellX = gridLeft + col * CellSize;
            float cellY = gridTop + row * CellSize;

            var currentDate = new DateTime(_displayYear, _displayMonth, day);
            bool isToday = currentDate == today;
            bool isSelected = _owner.SelectedDate.HasValue && _owner.SelectedDate.Value.Date == currentDate;
            bool isHovered = day == _hoveredDay;
            bool inRange = currentDate >= _owner.MinDate && currentDate <= _owner.MaxDate;

            float circleSize = CellSize - 4;
            float circleX = cellX + (CellSize - circleSize) / 2f;
            float circleY = cellY + (CellSize - circleSize) / 2f;

            if (isSelected)
                ctx.FillEllipse(circleX, circleY, circleSize, circleSize, tokens.Primary.Base);
            else if (isHovered && inRange)
                ctx.FillEllipse(circleX, circleY, circleSize, circleSize, tokens.Surface2);

            if (isToday && !isSelected && inRange)
                ctx.DrawEllipse(circleX, circleY, circleSize, circleSize, tokens.Primary.Base, 1.5f);

            var textColor = !inRange ? tokens.ForegroundSubtle
                : isSelected ? tokens.Primary.Foreground
                : tokens.Foreground;

            Renderer.DrawText(ctx, day.ToString(), textColor,
                cellX, cellY, CellSize, CellSize,
                tokens.FontSizeMd, tokens.FontWeightNormal,
                hAlign: 1, vAlign: 1);
        }

        // Next month days
        int totalCells = startDayOfWeek + daysInMonth;
        int remaining = Rows * Cols - totalCells;
        for (int i = 0; i < remaining; i++)
        {
            int gridIndex = totalCells + i;
            int row = gridIndex / Cols;
            int col = gridIndex % Cols;
            float cellX = gridLeft + col * CellSize;
            float cellY = gridTop + row * CellSize;

            Renderer.DrawText(ctx, (i + 1).ToString(), tokens.ForegroundSubtle,
                cellX, cellY, CellSize, CellSize,
                tokens.FontSizeMd, tokens.FontWeightNormal,
                hAlign: 1, vAlign: 1);
        }
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HWND fallback: box chrome + calendar grid.
        var tokens = Tokens;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;
        var radius = tokens.RadiusMd;

        e.Context.FillRoundedRectWithBorder(0, 0, w, h, radius,
            tokens.Surface1, tokens.Border, 1f);

        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        var w = Width > 0 ? Width : PopupWidth;
        var gridLeft = (w - Cols * CellSize) / 2f;
        var gridTop = PopupPadding + HeaderHeight + DayHeaderHeight;

        int col = (int)((x - gridLeft) / CellSize);
        int row = (int)((y - gridTop) / CellSize);

        if (col < 0 || col >= Cols || row < 0 || row >= Rows || y < gridTop)
        {
            if (_hoveredDay != -1)
            {
                _hoveredDay = -1;
                Invalidate();
            }
            return;
        }

        int firstDayOfWeek = (int)new DateTime(_displayYear, _displayMonth, 1).DayOfWeek;
        int gridIndex = row * Cols + col;
        int day = gridIndex - firstDayOfWeek + 1;
        int daysInMonth = DateTime.DaysInMonth(_displayYear, _displayMonth);

        int newHovered = (day >= 1 && day <= daysInMonth) ? day : -1;
        if (newHovered != _hoveredDay)
        {
            _hoveredDay = newHovered;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_hoveredDay != -1)
        {
            _hoveredDay = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left) return;

        var w = Width > 0 ? Width : PopupWidth;
        var gridLeft = (w - Cols * CellSize) / 2f;
        var gridTop = PopupPadding + HeaderHeight + DayHeaderHeight;
        var headerY = PopupPadding;

        // Check navigation arrows
        if (y >= headerY && y < headerY + HeaderHeight)
        {
            float leftArrowX = gridLeft + 8;
            float rightArrowX = gridLeft + Cols * CellSize - 8;

            if (x >= leftArrowX - 12 && x <= leftArrowX + 8)
            {
                NavigateMonth(-1);
                return;
            }

            if (x >= rightArrowX - 8 && x <= rightArrowX + 12)
            {
                NavigateMonth(1);
                return;
            }

            return;
        }

        // Check day grid
        if (y < gridTop) return;

        int col = (int)((x - gridLeft) / CellSize);
        int row = (int)((y - gridTop) / CellSize);

        if (col < 0 || col >= Cols || row < 0 || row >= Rows) return;

        int firstDayOfWeek = (int)new DateTime(_displayYear, _displayMonth, 1).DayOfWeek;
        int gridIndex = row * Cols + col;
        int day = gridIndex - firstDayOfWeek + 1;
        int daysInMonth = DateTime.DaysInMonth(_displayYear, _displayMonth);

        if (day >= 1 && day <= daysInMonth)
        {
            _owner.OnDateSelected(new DateTime(_displayYear, _displayMonth, day));
        }
    }

    private void NavigateMonth(int delta)
    {
        _displayMonth += delta;
        if (_displayMonth > 12)
        {
            _displayMonth = 1;
            _displayYear++;
        }
        else if (_displayMonth < 1)
        {
            _displayMonth = 12;
            _displayYear--;
        }

        _hoveredDay = -1;
        Invalidate();
    }
}
