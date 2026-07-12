namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class DatePicker : Control
{
    public DatePicker()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private DateTime? _selectedDate;
    private Popover? _popover;
    private Calendar? _calendar;

    public DateTime? SelectedDate
    {
        get => _selectedDate;
        set
        {
            if (_selectedDate == value)
                return;
            _selectedDate = value;
            Invalidate();
            DateChanged?.Invoke(value);
        }
    }

    public DateTime MinDate { get; set; } = DateTime.MinValue;
    public DateTime MaxDate { get; set; } = DateTime.MaxValue;
    public string Format { get; set; } = "yyyy-MM-dd";
    public string Placeholder { get; set; } = "Select date";

    private CultureInfo? _culture;

    public CultureInfo? Culture
    {
        get => _culture;
        set
        {
            if (Equals(_culture, value))
                return;
            _culture = value;
            if (_calendar is not null)
                _calendar.Culture = value;
            Invalidate();
        }
    }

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
    public bool IsOpen => _popover?.IsOpen ?? false;

    public event Action<DateTime?>? DateChanged;

    protected override string GetWindowClassName() => "DarkraiseDatePicker";

    protected internal override void OnClick()
    {
        EnsurePopover();
        if (!_popover!.IsOpen)
            SyncCalendarState();
        base.OnClick();
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var borderColor =
            IsOpen ? Tokens.BorderFocus
            : IsFocused ? Tokens.BorderFocus
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        return new BoxStyle
        {
            Background = Tokens.SurfaceSunken,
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
            var text = _selectedDate.Value.ToString(Format, _culture ?? CultureInfo.CurrentCulture);
            Renderer.DrawText(
                ctx,
                text,
                Tokens.Foreground,
                textX,
                contentArea.Y,
                textW,
                h,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }
        else
        {
            Renderer.DrawText(
                ctx,
                Placeholder,
                Tokens.ForegroundSubtle,
                textX,
                contentArea.Y,
                textW,
                h,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    private void DrawCalendarIcon(IDrawingContext ctx, float x, float y, float size, Color color)
    {
        var pathData = IconData.GetPathData(IconKind.Calendar);
        if (pathData is null)
            return;

        float scale = size / 24f;

        var state = ctx.SaveState();
        ctx.Translate(x, y);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(path, color, 2f, lineCap: NativeConstants.LineCapRound, lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle(animate: false);
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle(animate: false);
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        switch (keyCode)
        {
            case 0x0D: // VK_RETURN
            case 0x20: // VK_SPACE — no-op while already open
                if (!IsOpen)
                {
                    EnsurePopover();
                    SyncCalendarState();
                    _popover!.IsOpen = true;
                    return true;
                }
                return false;
            case 0x1B: // VK_ESCAPE — only closing the dropdown counts as consumed
                if (IsOpen)
                {
                    _popover!.IsOpen = false;
                    return true;
                }
                return false;
        }
        return false;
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
        _calendar?.Invalidate();
    }

    private void EnsurePopover()
    {
        if (_popover is not null)
            return;

        _calendar = new Calendar { Culture = _culture };
        _calendar.SelectedDateChanged += OnCalendarDateSelected;

        _popover = new Popover
        {
            Target = this,
            Content = _calendar,
            Placement = PopoverPlacement.BottomStart,
            ContentPadding = 0,
        };
        _popover.Opened += () => InvalidateBoxStyle();
        _popover.Closed += () => InvalidateBoxStyle();
    }

    private void SyncCalendarState()
    {
        if (_calendar is null)
            return;
        _calendar.DisplayDate = _selectedDate ?? DateTime.Today;
        _calendar.SelectedDate = _selectedDate;
        _calendar.MinDate = MinDate;
        _calendar.MaxDate = MaxDate;
        _calendar.DisplayMode = CalendarDisplayMode.Month;
    }

    private void OnCalendarDateSelected(DateTime? date)
    {
        if (!date.HasValue || date.Value < MinDate || date.Value > MaxDate)
            return;
        _popover!.IsOpen = false;
        SelectedDate = date.Value;
    }
}
