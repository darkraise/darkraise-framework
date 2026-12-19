namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

public partial class ListBox
{
    private UnfadedTooltip? _rowTooltip;

    // The row the tooltip is pointed at; -1 while it is detached.
    private int _rowTooltipIndex = -1;

    // Where the pointer rests, in the list's own coordinates; null while it is elsewhere.
    private Point? _pointer;

    /// <summary>
    /// The tooltip of the hovered row, for rows that cut their text or explain only a part of themselves: called with
    /// the row's index and the pointer's x, it returns the tip's text, or null or empty for none. Null (the default)
    /// shows no tooltip.
    ///
    /// <para>
    /// The x is in the list's own coordinates, in DIP, the space of the <see cref="ListBoxItemContext.Bounds"/>
    /// an <see cref="ItemTemplate"/> paints with: the border and <see cref="Control.Padding"/> are already in both, so
    /// compare it with <c>Bounds.X</c> and not with zero. The whole row is hovered, so x can lie a few DIP outside
    /// <c>Bounds</c>.
    /// </para>
    ///
    /// <para>
    /// It is asked on every pointer move over the rows and, while the pointer rests there, on every paint and on
    /// <see cref="RefreshItems"/>, so keep it cheap and change what it reads before refreshing. A tip closes when the
    /// row or its text changes, and a press dismisses it until one of them does. A row <see cref="IsItemHoverable"/>
    /// refuses is not asked for.
    /// </para>
    ///
    /// <para>
    /// The list hears the pointer over a row's hosted <see cref="ItemControl"/> too, so the row's tip shows there. It is
    /// not asked again while a press on a hosted control is held, and the hosted control's own tooltip never opens,
    /// since the list forwards it no hover.
    /// </para>
    /// </summary>
    public Func<int, float, string?>? RowTooltipFor
    {
        get => _rowTooltipFor;
        set
        {
            _rowTooltipFor = value;
            SyncRowTooltip();
        }
    }

    private Func<int, float, string?>? _rowTooltipFor;

    internal Tooltip? RowTooltipForTest => _rowTooltip;

    /// <summary>
    /// Test seam: lets the row tooltip attach, and open, without a window. Without it the tooltip attaches only to a
    /// list in a shown window (the <see cref="TreeView.RowTooltipWithoutWindowForTest"/> rule).
    /// </summary>
    internal bool RowTooltipWithoutWindowForTest { get; set; }

    /// <summary>
    /// Points the tooltip at the row under the pointer when <see cref="RowTooltipFor"/> has a text for it, and detaches
    /// it otherwise. Another row or text attaches it again, since an open popup never reads its text again.
    /// </summary>
    private void SyncRowTooltip()
    {
        if (_rowTooltipFor is null && _rowTooltip is null)
            return;

        // Read from the pointer and not from _hoveredIndex, which a scroll under a resting pointer leaves behind.
        int row = _pointer is { } p ? TooltipRowAt(p.X, p.Y) : -1;
        string? text = row >= 0 ? _rowTooltipFor?.Invoke(row, _pointer!.Value.X) : null;
        bool same = ReferenceEquals(_rowTooltip?.Target, this) && _rowTooltipIndex == row && _rowTooltip!.Text == text;
        if (same && !string.IsNullOrEmpty(text))
            return;

        if (_rowTooltip is not null)
            _rowTooltip.Target = null;
        _rowTooltipIndex = -1;
        // The rows an eased scroll carries past the pointer open no tip; the paint after it settles asks again.
        if (string.IsNullOrEmpty(text) || _scroller.IsAnimating)
            return;

        _rowTooltip ??= new UnfadedTooltip { HwndFreeOpenForTest = RowTooltipWithoutWindowForTest };
        _rowTooltipIndex = row;
        _rowTooltip.Text = text;
        _rowTooltip.Target = this;
        _rowTooltip.BeginHover(); // attached under the pointer: its MouseEntered has already passed
    }

    private int TooltipRowAt(int x, int y)
    {
        bool hosted = RowTooltipWithoutWindowForTest || (OwnerWindow ?? FindOwnerWindow()) is { Handle: not 0 };
        return !hosted || _isBusy || InScrollbarStrip(x) || IsInsideRowEditor(x, y) ? -1 : HoverableRowAt(x, y);
    }

    protected override void OnDisabled()
    {
        base.OnDisabled();
        _pointer = null; // a disabled control hears no leave
        SyncRowTooltip();
    }

    private void DisposeRowTooltip()
    {
        _pointer = null;
        _rowTooltip?.Dispose();
        _rowTooltip = null;
    }
}
