namespace Darkraise.Win32UI.Controls;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Time entry — mirrors the web template's <c>&lt;TimePicker&gt;</c>. A typeable
/// <see cref="TextBox"/> with an HH:mm placeholder and parsing, plus a clock trigger that opens a
/// dropdown for picking the hour and minute from scrollable columns.
/// </summary>
public class TimePicker : TextBox
{
    private const int IconSize = 16;
    private const int IconZone = 28; // right-edge strip that opens the dropdown

    private Popover? _popover;
    private ListBox? _hourList;
    private ListBox? _minuteList;
    private readonly List<int> _minuteValues = [];
    private int _minuteStep = 1;
    private bool _syncing;
    private bool _iconHovered;

    public TimePicker()
    {
        Placeholder = "HH:mm";
        Width = 120; // room for HH:mm plus the clock trigger
    }

    public TimeOnly? Value
    {
        get => TimeOnly.TryParse(Text, out var t) ? t : null;
        set => Text = value?.ToString("HH:mm") ?? "";
    }

    /// <summary>Minute granularity of the dropdown column (1–30). Default 1 → every minute.</summary>
    public int MinuteStep
    {
        get => _minuteStep;
        set => _minuteStep = Math.Clamp(value, 1, 30);
    }

    public bool IsOpen => _popover?.IsOpen ?? false;

    internal ListBox? HourListForTest => _hourList;

    internal void EnsurePopoverForTest() => EnsurePopover();

    // ── Trigger glyph + hit-testing ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintContent(ctx, contentArea);
        float x = contentArea.Right - Tokens.SpacingSm - 2 - IconSize;
        float y = contentArea.Y + (contentArea.Height - IconSize) / 2f;
        var color = _iconHovered || IsOpen ? Tokens.Foreground : Tokens.ForegroundMuted;
        IconPainter.Stroke(ctx, IconKind.Clock, x, y, IconSize, color);
    }

    private bool InIconZone(int x) => x >= Width - IconZone;

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button == MouseButton.Left && InIconZone(x))
        {
            ToggleDropdown();
            return; // don't place the text caret when opening the picker
        }
        base.OnMouseDown(button, x, y);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        bool over = InIconZone(x);
        if (over != _iconHovered)
        {
            _iconHovered = over;
            Cursor = over ? CursorType.Hand : CursorType.IBeam;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_iconHovered)
        {
            _iconHovered = false;
            Cursor = CursorType.IBeam;
            Invalidate();
        }
    }

    // ── Dropdown ──

    private void ToggleDropdown()
    {
        EnsurePopover();
        if (_popover!.IsOpen)
        {
            _popover.IsOpen = false;
            return;
        }
        SyncDropdownState();
        _popover.IsOpen = true;
        Invalidate();
    }

    private void EnsurePopover()
    {
        if (_popover is not null)
            return;

        _hourList = NewColumn();
        for (int h = 0; h < 24; h++)
            _hourList.Items.Add(h.ToString("D2"));
        _hourList.SelectionChanged += i =>
        {
            if (!_syncing && i >= 0)
                Value = new TimeOnly(i, (Value ?? default).Minute);
        };

        _minuteList = NewColumn();
        _minuteList.SelectionChanged += i =>
        {
            if (!_syncing && i >= 0 && i < _minuteValues.Count)
                Value = new TimeOnly((Value ?? default).Hour, _minuteValues[i]);
        };

        var content = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, 8),
            Padding = new Padding(0),
            Surface = SurfaceLevel.None,
        };
        content.Add(LabeledColumn("Hour", _hourList));
        content.Add(LabeledColumn("Min", _minuteList));

        _popover = new Popover
        {
            Target = this,
            Content = content,
            Placement = PopoverPlacement.BottomStart,
            ContentPadding = 8,
            // TimePicker opens the dropdown itself from the clock-glyph hit-test, so the Popover must
            // NOT also toggle on a plain field click — otherwise clicking the text area to type would
            // pop the dropdown open.
            AttachTriggerEvents = false,
            // While open, a click on the field/icon (or outside) dismisses it. Mouse capture consumes
            // that click, so OnMouseDown never re-fires and the dropdown does not reopen.
            DismissOnTriggerClick = true,
        };
        _popover.Opened += () => InvalidateBoxStyle();
        _popover.Closed += () =>
        {
            InvalidateBoxStyle();
            Invalidate();
            // The dismissing click is swallowed by the popup's capture, so the InputRouter never
            // clears our focus. Blur explicitly so the field doesn't stay focused and OS keyboard
            // focus leaves the native EDIT (SetFocus(null) also pulls OS focus to the main window).
            var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
            if (router?.FocusedControl == this)
                router.SetFocus(null);
        };
    }

    private static ListBox NewColumn() =>
        new()
        {
            Width = 56,
            Height = 204, // ~6 rows; the rest scrolls
            ShowBorder = false,
        };

    private Panel LabeledColumn(string header, ListBox list)
    {
        var col = new Panel
        {
            Layout = new StackLayout(Orientation.Vertical, 4),
            Padding = new Padding(0),
            Surface = SurfaceLevel.None,
        };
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
        _syncing = true;
        try
        {
            _hourList.SelectedIndex = t.Hour;
            _minuteList.SelectedIndex = NearestMinuteIndex(_minuteValues, t.Minute);
        }
        finally
        {
            _syncing = false;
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
            _minuteList.Items.Add(m.ToString("D2"));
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
}
