namespace Darkraise.Win32UI.Controls;

using System;
using System.Collections.Generic;
using System.Globalization;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Time entry (docs/win32ui/design/date-time.md §TimePicker; task 7.5b, decision 7): a masked
/// <c>HH:mm</c> field built on <see cref="SegmentedDateTimeField"/>, hosted next to a clock
/// <see cref="PickerTriggerStrip"/> — the ONLY pointer path that opens the hour/minute dropdown; a
/// click on the segments themselves just places segment focus. Mirrors <see cref="NumberInput"/>'s
/// split (Flat field + trigger chrome docked side by side inside one bordered wrapper).
/// SANCTIONED BREAK (7.5b decision 7): no longer subclasses <see cref="TextBox"/> — free text is
/// exactly what a masked field forbids (the DateInput/DR-22 finding). Typing still works, through
/// the engine; <c>Text</c>/<c>Placeholder</c>/<c>IsReadOnly</c> are gone with the TextBox base.
/// </summary>
public class TimePicker : Panel
{
    private readonly SegmentedDateTimeField _field;
    private readonly PickerTriggerStrip _trigger;

    private Popover? _popover;
    private ListBox? _hourList;
    private ListBox? _minuteList;
    private readonly List<int> _minuteValues = [];
    private int _minuteStep = 1;
    private bool _syncingList;

    public TimePicker()
    {
        UsesBoxModel = true;
        Padding = Padding.Zero;
        Width = 120; // room for HH:mm plus the clock trigger strip (matches the pre-7.5b default)

        var dock = new DockLayout();
        Layout = dock;

        // Add the trigger first so the Right dock claims its width before the field fills the rest.
        _trigger = new PickerTriggerStrip(IconKind.Clock);
        _trigger.Pressed += OnTriggerPressed;
        Add(_trigger);
        dock.SetDockPosition(_trigger, DockPosition.Right);

        _field = new SegmentedDateTimeField();
        _field.SetPattern("HH:mm");
        _field.SegmentsChanged += OnFieldSegmentsChanged;
        _field.FocusGained += OnFieldFocusChanged;
        _field.FocusLost += OnFieldFocusChanged;
        _field.FocusVisibleChanged += OnFieldFocusChanged;
        _field.MouseEntered += OnFieldHoverChanged;
        _field.MouseExited += OnFieldHoverChanged;
        Add(_field);
        dock.SetDockPosition(_field, DockPosition.Fill);
    }

    public TimeOnly? Value
    {
        get => _field.TryComposeTime(out var t) ? t : null;
        set
        {
            if (value is { } t)
                _field.SetTime(t);
            else
                _field.Clear();
        }
    }

    /// <summary>Minute granularity of the dropdown column (1–30) — a dropdown-only convenience; a
    /// typed off-step minute always wins (date-time.md: "don't disable typing of off-step minutes").</summary>
    public int MinuteStep
    {
        get => _minuteStep;
        set => _minuteStep = Math.Clamp(value, 1, 30);
    }

    public bool IsOpen => _popover?.IsOpen ?? false;

    private bool _hasErrorOverride;

    /// <summary>Derived (any segment invalid, e.g. an out-of-range typed value) OR-ed with this
    /// externally settable override — e.g. a form's server-side validation. Mirrors DateInput's
    /// HasError shape ("Field states are identical to DateInput" — date-time.md §TimePicker).</summary>
    public bool HasError
    {
        get => _hasErrorOverride || _field.HasError;
        set
        {
            if (_hasErrorOverride == value)
                return;
            _hasErrorOverride = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    /// <summary>Give the inner segment field keyboard focus.</summary>
    public void Focus() => _field.Focus();

    // ── Test seams (HWND-free) ──

    internal SegmentedDateTimeField FieldForTest => _field;

    internal PickerTriggerStrip TriggerForTest => _trigger;

    internal ListBox? HourListForTest => _hourList;

    internal ListBox? MinuteListForTest => _minuteList;

    internal Popover? PopoverForTest => _popover;

    internal void EnsurePopoverForTest() => EnsurePopover();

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
        ToggleDropdown();
    }

    private void ToggleDropdown()
    {
        if (IsOpen)
            _popover!.IsOpen = false;
        else
            OpenDropdown();
    }

    private void OpenDropdown()
    {
        EnsurePopover();
        SyncDropdownState();
        ShowPopover();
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
                OpenDropdown();
            return true;
        }
        if (keyCode == VirtualKeys.Return && IsOpen)
        {
            CommitHighlighted();
            return true;
        }
        return base.OnKeyDown(keyCode);
    }

    /// <summary>Enter commits the highlighted hour/minute pair and closes (date-time.md: "Enter
    /// commits the highlighted pair and closes"). The highlighted rows are kept in sync with the
    /// field's own segments by <see cref="OnFieldSegmentsChanged"/> while open, so this reads
    /// whichever pair is currently selected in the columns regardless of how it got there (typing,
    /// scrolling, or a row click already committed via SelectionChanged).</summary>
    private void CommitHighlighted()
    {
        if (
            _hourList is { SelectedIndex: >= 0 } hours
            && _minuteList is { SelectedIndex: >= 0 } minutes
            && minutes.SelectedIndex < _minuteValues.Count
        )
            Value = new TimeOnly(hours.SelectedIndex, _minuteValues[minutes.SelectedIndex]);
        _popover!.IsOpen = false;
    }

    // ── Dropdown ──

    private void EnsurePopover()
    {
        if (_popover is not null)
            return;

        _hourList = NewColumn();
        for (int h = 0; h < 24; h++)
            _hourList.Items.Add(h.ToString("D2", CultureInfo.CurrentCulture));
        _hourList.SelectionChanged += i =>
        {
            if (!_syncingList && i >= 0)
                Value = new TimeOnly(i, (Value ?? default).Minute);
        };

        _minuteList = NewColumn();
        _minuteList.SelectionChanged += i =>
        {
            if (!_syncingList && i >= 0 && i < _minuteValues.Count)
                Value = new TimeOnly((Value ?? default).Hour, _minuteValues[i]);
        };

        var content = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, Tokens.SpacingSm),
            Surface = SurfaceLevel.None,
        };
        content.Add(LabeledColumn("Hour", _hourList));
        content.Add(LabeledColumn("Min", _minuteList));

        _popover = new Popover
        {
            Target = this,
            Content = content,
            Placement = PopoverPlacement.BottomStart,
            // date-time.md TimePicker Dropdown: "Interior padding SpacingXs".
            ContentPadding = Tokens.SpacingXs,
            // The trigger strip opens the dropdown itself (OnTriggerPressed), so the Popover must
            // NOT also toggle on a plain field click — otherwise clicking the text to type would pop
            // the dropdown open (date-time.md: "don't open the dropdown on field click").
            AttachTriggerEvents = false,
            // While open, a click on the field/trigger (or outside) dismisses it. Mouse capture
            // consumes that click, so OnMouseDown never re-fires and the dropdown does not reopen.
            DismissOnTriggerClick = true,
        };
        _popover.Opened += () =>
        {
            _trigger.IsOpen = true;
            InvalidateBoxStyle();
        };
        _popover.Closed += OnPopoverClosed;
    }

    // DR-24 FIX: every close path restores focus to the FIELD, replacing the previous SetFocus(null)
    // blur. The dismissing click is swallowed by the popup's own mouse capture, so the InputRouter
    // never naturally re-targets focus on its own — this makes the restore explicit on every close
    // path (Enter-commit, Esc via the overlay-dismiss stack, click-away, and the trigger re-click
    // toggle-close), and idempotent: a no-op when focus never left the field, the common case, since
    // opening the dropdown never moves focus away from it in the first place.
    private void OnPopoverClosed()
    {
        _trigger.IsOpen = false;
        InvalidateBoxStyle();
        Invalidate();
        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        router?.RestoreFocus(_field, focusVisible: true);
    }

    private static ListBox NewColumn() =>
        new()
        {
            Width = 56,
            Height = 204, // ~6 rows; the rest scrolls
            ShowBorder = false,
        };

    private static Panel LabeledColumn(string header, ListBox list)
    {
        var col = new Panel { Layout = new StackLayout(Orientation.Vertical, Tokens.SpacingXs), Surface = SurfaceLevel.None };
        col.Add(
            new Label
            {
                Text = header,
                TextColor = ThemeColor.Muted,
                FontSizeKind = FontSize.Sm,
                FontWeight = Tokens.FontWeightBold,
                Width = list.Width,
                HAlign = 1,
            }
        );
        col.Add(list);
        return col;
    }

    private void SyncDropdownState()
    {
        if (_hourList is null || _minuteList is null)
            return;

        // Rebuild the minute column for the current step, then seed both columns from the value.
        RebuildMinutes();

        var t = Value ?? new TimeOnly(0, 0);
        _syncingList = true;
        try
        {
            _hourList.SelectedIndex = t.Hour;
            _minuteList.SelectedIndex = NearestMinuteIndex(_minuteValues, t.Minute);
        }
        finally
        {
            _syncingList = false;
        }
        _hourList.ScrollToSelected();
        _minuteList.ScrollToSelected();
    }

    private void RebuildMinutes()
    {
        var built = MinuteValues(_minuteStep);
        if (built.Count == _minuteValues.Count)
        {
            bool same = true;
            for (int i = 0; i < built.Count; i++)
                if (built[i] != _minuteValues[i])
                {
                    same = false;
                    break;
                }
            if (same)
                return; // unchanged — keep the existing items
        }

        _minuteValues.Clear();
        _minuteValues.AddRange(built);
        _minuteList!.Items.Clear();
        foreach (var m in built)
            _minuteList.Items.Add(m.ToString("D2", CultureInfo.CurrentCulture));
    }

    internal static List<int> MinuteValues(int step)
    {
        step = Math.Clamp(step, 1, 30);
        var values = new List<int>();
        for (int m = 0; m < 60; m += step)
            values.Add(m);
        return values;
    }

    internal static int NearestMinuteIndex(List<int> values, int minute)
    {
        int best = 0,
            bestDiff = int.MaxValue;
        for (int i = 0; i < values.Count; i++)
        {
            int d = Math.Abs(values[i] - minute);
            if (d < bestDiff)
            {
                bestDiff = d;
                best = i;
            }
        }
        return best;
    }

    // ── Field wiring — typing keeps editing segments (unchanged, focus never leaves the field for
    // typing) and live-scrolls the columns while the dropdown is open (decision 7). SyncDropdownState
    // reads the composed Value, so the columns re-sync once BOTH hour and minute are complete — the
    // engine's consumer surface (TryComposeTime) exposes only the full value, not per-segment partials. ──

    private void OnFieldSegmentsChanged()
    {
        InvalidateBoxStyle(animate: false);
        if (IsOpen)
            SyncDropdownState();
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

    private protected override bool InsetsChildrenByBorder => false;

    protected override BoxStyle ComputeBoxStyle()
    {
        bool error = HasError;
        var borderColor =
            error ? Tokens.Destructive.Base
            : IsOpen ? Tokens.BorderFocus // "Open (field): Border stays BorderFocus while the dropdown is open"
            : _field.IsFocusVisible ? Tokens.BorderFocus
            : _field.IsHovered || _trigger.IsHovered ? Tokens.ControlBorderHover
            : Tokens.ControlBorder;

        FocusRing? ring = null;
        if (_field.IsFocusVisible)
        {
            ring = error
                ? new FocusRing(
                    Tokens.Destructive.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)),
                    ThemeTokens.FocusHaloWidth,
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
        InvalidateBoxStyle();
    }
}
