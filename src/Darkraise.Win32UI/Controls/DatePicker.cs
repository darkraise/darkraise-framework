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
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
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

        POINT pt;
        if (IsVisualNode && OwnerWindow?.Handle is { } wh && wh != IntPtr.Zero)
        {
            // Retained mode: compute absolute position relative to Window, then convert to screen
            int ax = 0, ay = 0;
            Control? c = this;
            while (c is not null && c is not Window) { ax += c.X; ay += c.Y; c = c.Parent; }
            pt = new POINT { X = ax, Y = ay + Height };
            NativeMethods.ClientToScreen(wh, ref pt);
        }
        else
        {
            pt = new POINT { X = 0, Y = Height };
            NativeMethods.ClientToScreen(Handle, ref pt);
        }

        var displayDate = _selectedDate ?? DateTime.Today;
        _popup = new CalendarPopup(this, displayDate);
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

/// <summary>
/// Popup window that hosts a <see cref="Calendar"/> control for the DatePicker.
/// </summary>
internal class CalendarPopup : ContainerControl
{
    private readonly DatePicker _owner;
    private readonly Calendar _calendar;

    private const int PopupWidth = 276;
    private const int PopupHeight = 292;

    public CalendarPopup(DatePicker owner, DateTime displayDate)
    {
        _owner = owner;
        UsesBoxModel = true;

        _calendar = new Calendar
        {
            DisplayDate = displayDate,
            SelectedDate = owner.SelectedDate,
            MinDate = owner.MinDate,
            MaxDate = owner.MaxDate,
            Width = PopupWidth,
            Height = PopupHeight,
        };
        _calendar.SelectedDateChanged += OnCalendarDateSelected;
        Add(_calendar);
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
        if (msg == NativeConstants.WM_ACTIVATE)
        {
            var activateState = unchecked((short)(long)wParam);
            if (activateState == NativeConstants.WA_INACTIVE)
                _owner.ClosePopup();
            return IntPtr.Zero;
        }
        return base.HandleMessage(msg, wParam, lParam);
    }

    private void OnCalendarDateSelected(DateTime? date)
    {
        if (date.HasValue)
            _owner.OnDateSelected(date.Value);
    }
}
