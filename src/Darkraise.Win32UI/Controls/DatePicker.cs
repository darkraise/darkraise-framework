namespace Darkraise.Win32UI.Controls;

using System;
using System.Globalization;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Date entry with a browsing accelerator (docs/win32ui/design/date-time.md §DatePicker; task 7.5b,
/// decision 8): DateInput-grade masked segments built on <see cref="SegmentedDateTimeField"/>, hosted
/// next to a calendar <see cref="PickerTriggerStrip"/> that opens the stock <see cref="Calendar"/> in
/// a popover — the ONLY pointer path that opens it; a click on the segments themselves just places
/// segment focus (DR-23 core). Alt+Down/F4 additionally move keyboard focus into the grid.
/// SANCTIONED BREAKS (7.5b decision 8): exact-string paint tests no longer apply (segments are
/// separate runs, not one string) and the "Select date" prose placeholder is gone — the placeholder
/// is always the pattern letters, per DateInput; <c>Placeholder</c> is removed with it.
/// </summary>
public class DatePicker : Panel
{
    private readonly SegmentedDateTimeField _field;
    private readonly PickerTriggerStrip _trigger;
    private readonly GridFocusProxy _gridProxy;

    private Popover? _popover;
    private Calendar? _calendar;
    private DateOnly? _lastRaisedValue;
    private bool _suppressSelectionCommit;
    private string _format = "yyyy-MM-dd";
    private DateTime _minDate = DateTime.MinValue;
    private DateTime _maxDate = DateTime.MaxValue;
    private CultureInfo? _culture;
    private DateTimeFormat _displayFormat = DateTimeFormat.IsoDate;

    public DatePicker()
    {
        UsesBoxModel = true;
        Padding = new Padding(0);
        Width = 200;

        var dock = new DockLayout();
        Layout = dock;

        // Add the trigger first so the Right dock claims its width before the field fills the rest.
        _trigger = new PickerTriggerStrip(IconKind.Calendar);
        _trigger.Pressed += OnTriggerPressed;
        Add(_trigger);
        dock.SetDockPosition(_trigger, DockPosition.Right);

        _field = new SegmentedDateTimeField(); // engine defaults to "yyyy-MM-dd", matching _format
        _field.SegmentsChanged += OnFieldSegmentsChanged;
        _field.FocusGained += OnFieldFocusChanged;
        _field.FocusLost += OnFieldFocusChanged;
        _field.MouseEntered += OnFieldHoverChanged;
        _field.MouseExited += OnFieldHoverChanged;
        Add(_field);
        dock.SetDockPosition(_field, DockPosition.Fill);

        _gridProxy = new GridFocusProxy(this);
    }

    /// <summary>Composed value — null until the segments hold a complete, calendar-valid,
    /// in-[MinDate,MaxDate] date (the engine's never-coerce rule). Setting decomposes into segments;
    /// setting null clears the field.</summary>
    public DateTime? SelectedDate
    {
        get => _field.TryComposeDate(out var d) ? d.ToDateTime(TimeOnly.MinValue) : null;
        set
        {
            if (value is { } v)
                _field.SetDate(DateOnly.FromDateTime(v));
            else
                _field.Clear();
        }
    }

    public DateTime MinDate
    {
        get => _minDate;
        set
        {
            _minDate = value;
            _field.MinDate = value == DateTime.MinValue ? null : DateOnly.FromDateTime(value);
        }
    }

    public DateTime MaxDate
    {
        get => _maxDate;
        set
        {
            _maxDate = value;
            _field.MaxDate = value == DateTime.MaxValue ? null : DateOnly.FromDateTime(value);
        }
    }

    /// <summary>
    /// Custom .NET date format string — feeds the segment pattern directly (decision 8: "Format now
    /// feeds the segment pattern"). Setting it re-derives segments and wipes whatever was typed, the
    /// same "invalidates" rule DateInput's Culture switch follows. Presets containing textual month
    /// tokens (MMMM/MMM — <see cref="DateTimeFormat.LongDate"/>/<see cref="DateTimeFormat.MediumDate"/>)
    /// or an embedded time part no longer render as literal text under the masked engine — a known,
    /// documented limitation (see the 7.5b report); <see cref="DateTimeFormat.IsoDate"/> and
    /// <see cref="DateTimeFormat.ShortDate"/> stay fully numeric and unaffected.
    /// </summary>
    public string Format
    {
        get => _format;
        set
        {
            if (_format == value)
                return;
            _format = value;
            _field.SetPattern(value);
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
            if (_calendar is not null)
                _calendar.Culture = value;
            Invalidate();
        }
    }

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
        }
    }

    public bool IsOpen => _popover?.IsOpen ?? false;

    public event Action<DateTime?>? DateChanged;

    /// <summary>Give the inner segment field keyboard focus.</summary>
    public void Focus() => _field.Focus();

    // ── Test seams (HWND-free — mirrors DateInput's *ForTest surface) ──

    internal SegmentedDateTimeField FieldForTest => _field;

    internal PickerTriggerStrip TriggerForTest => _trigger;

    internal Calendar? CalendarForTest => _calendar;

    internal Popover? PopoverForTest => _popover;

    internal void EnsurePopoverForTest() => EnsurePopover();

    internal Control GridFocusProxyForTest => _gridProxy;

    private bool _simulatePopoverOpenForTest;

    /// <summary>
    /// Test seam: once set, every place that would call the real <c>Popover.IsOpen = true</c> —
    /// which creates an actual WS_POPUP HWND + D2D render target, thread-affine and unsafe to
    /// create from a unit test under this suite's parallel xUnit run — instead calls
    /// <see cref="Popover.MarkOpenForTest"/>. This lets the REAL trigger-click / Alt+Down / F4 call
    /// chains be driven end-to-end in tests, mirroring <c>InputRouter.CursorWindowPositionForTests</c>'
    /// "redirect production logic to a safe substitute" pattern.
    /// </summary>
    internal bool SimulatePopoverOpenForTest
    {
        set => _simulatePopoverOpenForTest = value;
    }

    // ── Trigger open (the ONLY pointer path — text clicks place segment focus via the field itself) ──

    private void OnTriggerPressed()
    {
        _field.Focus();
        if (IsOpen)
            _popover!.IsOpen = false;
        else
            OpenPopoverMouse();
    }

    private void OpenPopoverMouse()
    {
        EnsurePopover();
        SyncCalendarState();
        ShowPopover();
    }

    /// <summary>Alt+Down/F4: opens the popover AND moves focus into the grid, on the selected date
    /// (today when empty — date-time.md: "moves focus into the grid on the selected date, or today
    /// when empty"). Pushes <see cref="_gridProxy"/> as a focus scope (the 4.2 stack) so Tab cycles
    /// within the popover and never escapes to the page behind.</summary>
    private void OpenPopoverKeyboard()
    {
        EnsurePopover();
        SyncCalendarState();
        ShowPopover();

        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        router?.PushFocusScope(_gridProxy); // moves FocusedControl to the proxy
        if (_calendar!.SelectedDate is null)
        {
            // Positioning-only preview: highlight today in the grid WITHOUT committing it to the field
            // or raising DateChanged (decision 8's committed-transition contract — the consumer only
            // hears a date the user actually chose, and Esc must leave the field empty). Calendar fires
            // SelectedDateChanged synchronously from its setter, so this guard scopes exactly the one
            // programmatic write; a subsequent user arrow-nav or Enter runs unguarded and commits.
            _suppressSelectionCommit = true;
            try
            {
                _calendar.SelectedDate = DateTime.Today;
            }
            finally
            {
                _suppressSelectionCommit = false;
            }
        }
    }

    private void ShowPopover()
    {
        if (_simulatePopoverOpenForTest)
        {
            _popover!.MarkOpenForTest();
            _trigger.IsOpen = true;
            InvalidateBoxStyle();
        }
        else
        {
            _popover!.IsOpen = true;
        }
    }

    // ── Keyboard: Alt+Down/F4 open (greenfield); bare Up/Down NEVER open — the field consumes them
    // first to step the active segment, so this is only ever reached when the field declined the key. ──

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (keyCode is VirtualKeys.AltDown or VirtualKeys.F4)
        {
            if (!IsOpen)
                OpenPopoverKeyboard();
            return true;
        }
        return base.OnKeyDown(keyCode);
    }

    // ── Popover / Calendar ──

    private void EnsurePopover()
    {
        if (_popover is not null)
            return;

        _calendar = new Calendar { Culture = _culture };
        _calendar.SelectedDateChanged += OnCalendarSelectionChanged;

        _popover = new Popover
        {
            Target = this,
            Content = _calendar,
            Placement = PopoverPlacement.BottomStart,
            ContentPadding = 0,
            // The trigger strip opens the popover itself (OnTriggerPressed); the field's own segment
            // clicks must not also toggle it (date-time.md: "don't open the popover on field focus").
            AttachTriggerEvents = false,
            DismissOnTriggerClick = true,
        };
        _popover.Opened += () =>
        {
            _trigger.IsOpen = true;
            InvalidateBoxStyle();
        };
        _popover.Closed += OnPopoverClosed;
    }

    private void SyncCalendarState()
    {
        if (_calendar is null)
            return;
        var current = SelectedDate;
        _calendar.DisplayDate = current ?? DateTime.Today;
        _calendar.SelectedDate = current;
        _calendar.MinDate = MinDate;
        _calendar.MaxDate = MaxDate;
        _calendar.DisplayMode = CalendarDisplayMode.Month;
    }

    /// <summary>
    /// Fires for EVERY Calendar selection change — a mouse click on a day, the Today button, AND
    /// every arrow-key preview move while the grid holds keyboard focus (Calendar's own OnKeyDown
    /// commits eagerly per keystroke; that per-keystroke commit is Calendar's own concern, out of
    /// 7.5b's scope to change). Always live-syncs the field (so a keyboard-navigated day is visible
    /// as you arrow around) and, via <see cref="SegmentedDateTimeField.SetDate"/>, always clears
    /// invalid (date-time.md: "picking any date from the popover always clears the invalid state").
    /// Closes ONLY when the grid does not currently hold keyboard focus — i.e. a mouse pick from the
    /// default (non-Alt+Down-opened) state — so arrow-key browsing doesn't self-close after one
    /// keystroke; Enter's explicit commit (<see cref="GridFocusProxy"/>) is the keyboard path that
    /// closes. KNOWN LIMITATION: a mouse click on a day WHILE the grid holds keyboard focus (i.e.
    /// Alt+Down, then a click) also does not close — see the 7.5b report's concerns.
    /// </summary>
    private void OnCalendarSelectionChanged(DateTime? date)
    {
        if (date is not { } d)
            return;
        if (_suppressSelectionCommit)
            return; // open-time positioning preview only — see OpenPopoverKeyboard
        _field.SetDate(DateOnly.FromDateTime(d));
        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        if (router?.FocusedControl != _gridProxy)
            _popover!.IsOpen = false;
    }

    /// <summary>Enter in the grid commits and closes (date-time.md). Routed through
    /// <see cref="GridFocusProxy"/> rather than Calendar's own Enter handling so "commit" can be
    /// distinguished from arrow-key preview navigation, which must NOT close the popover.</summary>
    private void OnGridCommitted(DateTime date)
    {
        _field.SetDate(DateOnly.FromDateTime(date));
        _popover!.IsOpen = false;
    }

    // DR-24-style focus restore (decision 8: "return focus to the field on close"). Pops the grid
    // focus scope first (a no-op if Alt+Down/F4 was never used to enter it) — when the grid DID hold
    // focus, PopFocusScope already restores to the field (its own captured pre-push target), but
    // with focusVisible defaulting false, so the ring is re-asserted explicitly. Every other close
    // path (a plain mouse pick, a trigger re-click, Esc via the overlay-dismiss stack, click-away)
    // may have left focus anywhere — including nowhere, mirroring TimePicker's pre-fix SetFocus(null)
    // bug — so SetFocus is called unconditionally whenever focus isn't already on the field; it is a
    // safe no-op when it already is.
    private void OnPopoverClosed()
    {
        _trigger.IsOpen = false;
        InvalidateBoxStyle();
        Invalidate();

        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        if (router is null)
            return;

        bool wasGridFocused = router.FocusedControl == _gridProxy;
        router.PopFocusScope(_gridProxy);

        if (router.FocusedControl == _field)
        {
            if (wasGridFocused)
                _field.IsFocusVisible = true;
        }
        else
        {
            router.SetFocus(_field, focusVisible: true);
        }
    }

    // ── Field wiring ──

    private void OnFieldSegmentsChanged()
    {
        InvalidateBoxStyle(animate: false);
        var composed = _field.TryComposeDate(out var d) ? d : (DateOnly?)null;

        // Typing while the popover is open live-updates the grid's displayed month (date-time.md).
        if (IsOpen && composed is { } cd)
            _calendar!.DisplayDate = cd.ToDateTime(TimeOnly.MinValue);

        if (composed != _lastRaisedValue)
        {
            _lastRaisedValue = composed;
            DateChanged?.Invoke(composed?.ToDateTime(TimeOnly.MinValue));
        }
    }

    private void OnFieldFocusChanged() => InvalidateBoxStyle(animate: false);

    private void OnFieldHoverChanged() => InvalidateBoxStyle();

    public override void ArrangeOverride(Rectangle bounds)
    {
        // Enabled isn't virtual — this layout pass is the sync point (same as NumberInput/DateInput).
        _field.Enabled = Enabled;
        _trigger.Enabled = Enabled;
        base.ArrangeOverride(bounds);
    }

    // Invalid is derived-only here (no public HasError override — not in decision 8's kept-API
    // list): a typed out-of-range/calendar-invalid entry shows the DateInput recipe automatically;
    // picking from the popover always clears it via SegmentedDateTimeField.SetDate.
    protected override BoxStyle ComputeBoxStyle()
    {
        bool error = _field.HasError;
        var borderColor =
            error ? Tokens.Destructive.Base
            : IsOpen ? Tokens.BorderFocus // "Open: Field border holds BorderFocus; trigger icon Foreground"
            : _field.IsFocusVisible ? Tokens.BorderFocus
            : _field.IsHovered || _trigger.IsHovered ? Tokens.BorderHover
            : Tokens.Border;

        FocusRing? ring = null;
        if (_field.IsFocusVisible)
        {
            ring = error
                ? new FocusRing(
                    Tokens.Destructive.Base.WithAlpha((byte)(255 * Tokens.FocusHaloAlpha)),
                    Tokens.FocusHaloWidth,
                    2f,
                    Tokens.Destructive.Base
                )
                : FocusRing.Default(Tokens);
        }

        return new BoxStyle
        {
            Background = Tokens.SurfaceBase,
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = ring,
        };
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        _calendar?.Invalidate();
        InvalidateBoxStyle();
    }

    /// <summary>
    /// Non-visual keyboard-focus target for the popover's Calendar grid (Alt+Down/F4 path only —
    /// mouse clicks on Calendar cells hit Calendar directly via normal hit-testing and never touch
    /// this). Never added to any visual tree; it exists purely so
    /// <see cref="InputRouter.PushFocusScope"/> has a real, single-element scope to trap Tab against
    /// and a real <see cref="InputRouter.FocusedControl"/> to route keys through. Forwards every key
    /// except Enter to Calendar's own <see cref="Control.OnKeyDown"/> (Left/Right/Up/Down/PageUp/
    /// PageDown navigate the grid); Enter is intercepted here instead of left to Calendar's own Enter
    /// handling so "commit" can be distinguished from Calendar's per-keystroke arrow-nav
    /// <see cref="Calendar.SelectedDateChanged"/> firing, which must not close the popover on its own.
    /// </summary>
    private sealed class GridFocusProxy : Control
    {
        private readonly DatePicker _owner;

        public GridFocusProxy(DatePicker owner)
        {
            _owner = owner;
            Focusable = true;
            IsVisualNode = true; // never attached to a tree — this flag alone satisfies FocusManager's scan
        }

        protected internal override bool OnKeyDown(int keyCode)
        {
            if (keyCode == VirtualKeys.Return)
            {
                // Grid focus (7.6): Enter first selects the FOCUSED day inside the Calendar, then
                // commits it — arrows only move focus now, so the browsed day lives in FocusedDate
                // until this press.
                _owner._calendar?.OnKeyDown(keyCode);
                if (_owner._calendar?.SelectedDate is { } d)
                    _owner.OnGridCommitted(d);
                return true;
            }
            return _owner._calendar?.OnKeyDown(keyCode) ?? false;
        }

        protected internal override void OnGotFocus()
        {
            base.OnGotFocus();
            if (_owner._calendar is { } cal)
            {
                cal.IsFocused = true;
                cal.IsFocusVisible = true;
            }
        }

        protected internal override void OnLostFocus()
        {
            base.OnLostFocus();
            if (_owner._calendar is { } cal)
            {
                cal.IsFocused = false;
                cal.IsFocusVisible = false;
            }
        }
    }
}
