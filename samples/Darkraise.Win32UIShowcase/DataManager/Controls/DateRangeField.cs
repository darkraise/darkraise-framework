namespace Darkraise.Win32UIShowcase.DataManager.Controls;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// App-local date-range trigger (spec §8 GAP-1): a TextBox-like bordered box — calendar icon,
/// the current window label, and a chevron — that opens a <see cref="Popover"/> hosting a
/// <see cref="Calendar"/> in range mode. Committing the second endpoint raises
/// <see cref="RangeCommitted"/> and closes the popover. The framework has no
/// <c>DateRangePicker</c> (both date controls are single-date), so this composite stands in.
/// </summary>
public sealed class DateRangeField : Panel
{
    private readonly Label _label;

    private DateTime _seedStart = DataManagerSeed.RangeDefaultStart;
    private DateTime _seedEnd = DataManagerSeed.RangeDefaultEnd;

    private Window? _window;
    private Popover? _popover;
    private Calendar? _calendar;
    private bool _syncing;

    public DateRangeField()
    {
        Height = ThemeManager.Current.ControlHeight;
        Padding = new Padding(ThemeManager.Current.SpacingSm, 0);
        Cursor = CursorType.Hand;

        _label = View.Label(DataManagerSeed.RangeLabel(_seedStart, _seedEnd)).FontSize(FontSize.Body).Build();
        var icon = View.Icon(IconKind.Calendar).Size(16).Color(ThemeColor.Muted).Build();
        var chevron = View.Icon(IconKind.ChevronDown).Size(16).Color(ThemeColor.Muted).Build();

        var content = View.DockPanel()
            .Dock(icon, DockPosition.Left)
            .Dock(chevron, DockPosition.Right)
            .Fill(View.HStack(_label).Align(StackAlign.Center).Build())
            .Build();
        content.IsHitTestVisible = false; // the whole field is the click target
        content.Margin = new Margin(0, 0, 0, 0);
        Add(content);

        Click += Toggle;
    }

    /// <summary>The trigger label — the view binds this to the ViewModel's range label.</summary>
    public string Text
    {
        get => _label.Text;
        set => _label.Text = value;
    }

    /// <summary>Raised when the user commits both endpoints of a range.</summary>
    public event Action<DateTime, DateTime>? RangeCommitted;

    /// <summary>Seeds the calendar's initial selection for the next open (the current active window).</summary>
    public void SetSelectedRange(DateTime start, DateTime end)
    {
        _seedStart = start.Date;
        _seedEnd = end.Date;
    }

    /// <summary>Supplies the hosting window (framework <c>OwnerWindow</c> is internal); required to open the popover.</summary>
    public void AttachWindow(Window window) => _window = window;

    protected override BoxStyle ComputeBoxStyle()
    {
        var tokens = ThemeManager.Current;
        return base.ComputeBoxStyle() with
        {
            Background = tokens.SurfaceSunken,
            BorderColor = IsHovered ? tokens.BorderHover : tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(tokens.RadiusMd),
        };
    }

    private void Toggle()
    {
        if (_window is not { } window || window.Handle == IntPtr.Zero)
            return;

        if (_popover is { IsOpen: true })
        {
            _popover.IsOpen = false;
            return;
        }

        _calendar = new Calendar
        {
            SelectionMode = CalendarSelectionMode.Range,
            DisplayMode = CalendarDisplayMode.Month,
            DisplayDate = _seedEnd,
        };
        _syncing = true;
        _calendar.RangeStart = _seedStart;
        _calendar.RangeEnd = _seedEnd;
        _syncing = false;
        _calendar.RangeChanged += OnRangeChanged;

        _popover?.Dispose();
        _popover = new Popover
        {
            Target = this,
            Content = _calendar,
            Placement = PopoverPlacement.BottomStart,
            AttachTriggerEvents = false,
            DismissOnTriggerClick = false,
        };
        _popover.IsOpen = true;
    }

    private void OnRangeChanged(DateTime? start, DateTime? end)
    {
        if (_syncing)
            return;
        if (start is { } s && end is { } e)
        {
            _seedStart = s.Date;
            _seedEnd = e.Date;
            RangeCommitted?.Invoke(s, e);
            if (_popover is not null)
                _popover.IsOpen = false;
        }
    }

    protected override void OnDisposing()
    {
        _popover?.Dispose();
        _popover = null;
        _calendar = null;
        base.OnDisposing();
    }
}
