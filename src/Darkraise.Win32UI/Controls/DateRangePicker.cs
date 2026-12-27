namespace Darkraise.Win32UI.Controls;

using System;
using System.Globalization;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Date-range entry: a bordered trigger (calendar icon, the current range label, a chevron) that opens
/// a stock <see cref="Calendar"/> in <see cref="CalendarSelectionMode.Range"/> mode inside a
/// <see cref="Popover"/>. Committing the second endpoint raises <see cref="RangeChanged"/> and closes
/// the popover. The range sibling of <see cref="DatePicker"/> (single date). The label reads the
/// <see cref="Placeholder"/> until a full range is set, then formats each endpoint with
/// <see cref="Format"/> (or the whole range via a <see cref="LabelFormatter"/> when supplied).
/// </summary>
public class DateRangePicker : Panel
{
    private readonly Label _label;
    private readonly Icon _chevron;

    private Popover? _popover;
    private Calendar? _calendar;
    private DateTime? _rangeStart;
    private DateTime? _rangeEnd;
    private DateTime _minDate = DateTime.MinValue;
    private DateTime _maxDate = DateTime.MaxValue;
    private string _format = "MMM d, yyyy";
    private string _placeholder = "Select a date range";
    private Func<DateTime, DateTime, string>? _labelFormatter;
    private CultureInfo? _culture;
    private bool _syncing;
    private bool _simulatePopoverOpenForTest;

    public DateRangePicker()
    {
        UsesBoxModel = true;
        Width = 220;
        Height = ThemeManager.Current.ControlHeight;
        Padding = new Padding(ThemeManager.Current.SpacingSm);
        Cursor = CursorType.Hand;

        Layout = new DockLayout();

        var icon = Inert(
            new Icon
            {
                Kind = IconKind.Calendar,
                IconSize = 16,
                Color = ThemeColor.Muted,
            }
        );
        _chevron = Inert(
            new Icon
            {
                Kind = IconKind.ChevronDown,
                IconSize = 16,
                Color = ThemeColor.Muted,
            }
        );
        _label = Inert(new Label { Text = _placeholder, FontSizeKind = FontSize.Body });

        Add(icon);
        ((DockLayout)Layout).SetDockPosition(icon, DockPosition.Left);
        Add(_chevron);
        ((DockLayout)Layout).SetDockPosition(_chevron, DockPosition.Right);
        Add(_label);
        ((DockLayout)Layout).SetDockPosition(_label, DockPosition.Fill);

        Click += Toggle;
    }

    /// <summary>Start of the selected range (inclusive); null clears it. Setting seeds the next open.</summary>
    public DateTime? RangeStart
    {
        get => _rangeStart;
        set
        {
            _rangeStart = value?.Date;
            UpdateLabel();
        }
    }

    /// <summary>End of the selected range (inclusive); null clears it. Setting seeds the next open.</summary>
    public DateTime? RangeEnd
    {
        get => _rangeEnd;
        set
        {
            _rangeEnd = value?.Date;
            UpdateLabel();
        }
    }

    /// <summary>Earliest selectable day (default <see cref="DateTime.MinValue"/> — unbounded).</summary>
    public DateTime MinDate
    {
        get => _minDate;
        set => _minDate = value;
    }

    /// <summary>Latest selectable day (default <see cref="DateTime.MaxValue"/> — unbounded).</summary>
    public DateTime MaxDate
    {
        get => _maxDate;
        set => _maxDate = value;
    }

    /// <summary>Per-endpoint .NET date format for the label (default <c>"MMM d, yyyy"</c>). Ignored when
    /// <see cref="LabelFormatter"/> is set.</summary>
    public string Format
    {
        get => _format;
        set
        {
            _format = value;
            UpdateLabel();
        }
    }

    /// <summary>Label shown until a full range is set (default <c>"Select a date range"</c>).</summary>
    public string Placeholder
    {
        get => _placeholder;
        set
        {
            _placeholder = value;
            UpdateLabel();
        }
    }

    /// <summary>Optional full-range label formatter (start, end) — overrides <see cref="Format"/> so a
    /// consumer can collapse a same-year range (e.g. "Apr 6 – Jul 6, 2026").</summary>
    public Func<DateTime, DateTime, string>? LabelFormatter
    {
        get => _labelFormatter;
        set
        {
            _labelFormatter = value;
            UpdateLabel();
        }
    }

    /// <summary>Culture for the calendar and the default label format (defaults to the current culture).</summary>
    public CultureInfo? Culture
    {
        get => _culture;
        set
        {
            _culture = value;
            if (_calendar is not null)
                _calendar.Culture = value;
            UpdateLabel();
        }
    }

    public bool IsOpen => _popover?.IsOpen ?? false;

    /// <summary>Raised when the user commits a full range in the popover (both endpoints chosen).</summary>
    public event Action<DateTime?, DateTime?>? RangeChanged;

    /// <summary>Seed both endpoints at once (the next open positions the calendar on the range).</summary>
    public void SetRange(DateTime? start, DateTime? end)
    {
        _rangeStart = start?.Date;
        _rangeEnd = end?.Date;
        UpdateLabel();
    }

    // ── Test seams (HWND-free; mirrors DatePicker) ──

    internal Calendar? CalendarForTest => _calendar;
    internal Popover? PopoverForTest => _popover;
    internal Label LabelForTest => _label;

    internal void ToggleForTest() => Toggle();

    /// <summary>Test seam: route the open through <see cref="Popover.MarkOpenForTest"/> instead of the
    /// real <c>IsOpen = true</c> (which creates a thread-affine WS_POPUP HWND unsafe under the parallel
    /// suite) — the same substitution <see cref="DatePicker.SimulatePopoverOpenForTest"/> uses.</summary>
    internal bool SimulatePopoverOpenForTest
    {
        set => _simulatePopoverOpenForTest = value;
    }

    private CultureInfo EffectiveCulture => _culture ?? CultureInfo.CurrentCulture;

    private string CurrentLabel()
    {
        if (_rangeStart is { } s && _rangeEnd is { } e)
            return _labelFormatter is not null
                ? _labelFormatter(s, e)
                : $"{s.ToString(_format, EffectiveCulture)} – {e.ToString(_format, EffectiveCulture)}";
        return _placeholder;
    }

    private void UpdateLabel() => _label.Text = CurrentLabel();

    private void Toggle()
    {
        if (IsOpen)
        {
            _popover!.IsOpen = false;
            return;
        }
        EnsurePopover();
        SyncCalendarState();
        ShowPopover();
    }

    private void EnsurePopover()
    {
        if (_popover is not null)
            return;

        _calendar = new Calendar
        {
            SelectionMode = CalendarSelectionMode.Range,
            DisplayMode = CalendarDisplayMode.Month,
            Culture = _culture,
        };
        _calendar.RangeChanged += OnRangeChanged;

        _popover = new Popover
        {
            Target = this,
            Content = _calendar,
            Placement = PopoverPlacement.BottomStart,
            ContentPadding = Popover.NoContentPadding,
            AttachTriggerEvents = false,
            DismissOnTriggerClick = false,
        };
        _popover.Opened += () => InvalidateBoxStyle();
        _popover.Closed += () =>
        {
            InvalidateBoxStyle();
            Invalidate();
        };
    }

    private void SyncCalendarState()
    {
        if (_calendar is null)
            return;
        // The programmatic seeding writes RangeStart/RangeEnd, which fire Calendar.RangeChanged; guard so
        // that seeding is not mistaken for a user commit.
        _syncing = true;
        try
        {
            _calendar.MinDate = _minDate;
            _calendar.MaxDate = _maxDate;
            _calendar.DisplayDate = _rangeEnd ?? _rangeStart ?? DateTime.Today;
            _calendar.RangeStart = _rangeStart;
            _calendar.RangeEnd = _rangeEnd;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void ShowPopover()
    {
        if (_simulatePopoverOpenForTest)
        {
            _popover!.MarkOpenForTest();
            InvalidateBoxStyle();
        }
        else
        {
            _popover!.IsOpen = true;
        }
    }

    private void OnRangeChanged(DateTime? start, DateTime? end)
    {
        if (_syncing)
            return;
        if (start is { } s && end is { } e)
        {
            _rangeStart = s.Date;
            _rangeEnd = e.Date;
            UpdateLabel();
            RangeChanged?.Invoke(_rangeStart, _rangeEnd);
            if (_popover is not null)
                _popover.IsOpen = false;
        }
    }

    private protected override bool InsetsChildrenByBorder => false;

    protected override BoxStyle ComputeBoxStyle()
    {
        var tokens = ThemeManager.Current;
        var borderColor =
            IsOpen ? tokens.BorderFocus
            : IsHovered ? tokens.ControlBorderHover
            : tokens.ControlBorder;
        return base.ComputeBoxStyle() with
        {
            Background = tokens.SurfaceSunken,
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(tokens.RadiusMd),
        };
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        _calendar?.Invalidate();
        InvalidateBoxStyle();
    }

    protected override void OnDisposing()
    {
        _popover?.Dispose();
        _popover = null;
        _calendar = null;
        base.OnDisposing();
    }

    private static T Inert<T>(T control)
        where T : Control
    {
        control.IsHitTestVisible = false; // the whole field is the click target
        return control;
    }
}
