namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>The severity of a <see cref="LogViewLine"/>, which picks its text color.</summary>
public enum LogViewLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>One line of a <see cref="LogView"/>; <paramref name="Tag"/> carries whatever the host needs back when the line is activated.</summary>
public sealed record LogViewLine(LogViewLevel Level, string Text, object? Tag = null);

/// <summary>The line the user activated.</summary>
public sealed class LogViewLineEventArgs(LogViewLine line) : EventArgs
{
    public LogViewLine Line { get; } = line;
}

/// <summary>
/// An append-only list of log lines that paints only the rows in view, so it stays cheap at its full
/// <see cref="MaxLines"/>. While scrolled to the bottom it follows new lines; scrolled up, it keeps the same lines in
/// view. The arrow keys, PageUp, PageDown, Home and End move the selection, and a click or Enter activates a line. Call its
/// members on the UI thread.
/// </summary>
public class LogView : Control, IScrollable, IFrameTickable
{
    private const int DefaultMaxLines = 10000;
    private const int DefaultVisibleRows = 8;
    private const int DefaultWidth = 480;
    private const int VkPageUp = 0x21;
    private const int VkPageDown = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkUp = 0x26;
    private const int VkDown = 0x28;

    // A ring: _head is the oldest line, and once the ring holds MaxLines a new line overwrites it.
    private LogViewLine[] _buffer = [];
    private int _head;
    private int _count;
    private int _maxLines = DefaultMaxLines;

    private int _selectedIndex = -1;
    private int _hoveredIndex = -1;
    private Tooltip? _lineTooltip;
    private float _textWidth;
    private bool _followTail = true;
    private bool _suppressClick;
    private bool _pendingHoverRefresh;
    private readonly SmoothScroller _scroller = new();
    private readonly ScrollbarPainter _scrollbar = new();
    private Layout.Rectangle _scrollbarTrack;
    private Layout.Rectangle _contentArea;
    private int _pointerX;
    private int _pointerY;
    private bool _pointerInside;

    public LogView()
    {
        Focusable = true;
        UsesBoxModel = true;
    }

    /// <summary>A line was clicked, or Enter was pressed with a line selected.</summary>
    public event EventHandler<LogViewLineEventArgs>? LineActivated;

    /// <summary>A line was selected, by the keyboard or by a click.</summary>
    public event EventHandler<LogViewLineEventArgs>? LineSelected;

    /// <summary>The number of lines held.</summary>
    public int Count => _count;

    /// <summary>The most lines held; appending beyond it drops the oldest. Lowering it drops the oldest at once.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int MaxLines
    {
        get => _maxLines;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxLines = value;
            if (_buffer.Length <= value)
                return;

            var before = _count;
            Resize(value);
            if (_count < before)
                ForgetOldest(before - _count);
            if (_followTail)
                _scroller.SnapTo(MaxScroll);
            Invalidate();
        }
    }

    /// <summary>Adds a line after the newest one.</summary>
    public void Append(LogViewLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var dropped = Store(line);
        if (dropped > 0)
            ForgetOldest(dropped);
        if (_followTail)
            _scroller.SnapTo(MaxScroll);
        RefreshHover();
        Invalidate();
    }

    /// <summary>Removes every line.</summary>
    public void Clear()
    {
        _buffer = [];
        _head = 0;
        _count = 0;
        _selectedIndex = -1;
        _hoveredIndex = -1;
        SyncLineTooltip(-1);
        _followTail = true;
        _scroller.SnapTo(0);
        Invalidate();
    }

    internal static int RowHeightForTest => RowHeight;
    internal int ScrollOffsetForTest => _scroller.Offset;
    internal int MaxScrollForTest => MaxScroll;

    internal LogViewLine LineAtForTest(int index) => LineAt(index);

    internal void SnapScrollForTest(int offset) => ScrollSnapTo(offset);

    protected override string GetWindowClassName() => "DarkraiseLogView";

    // ── Storage ──

    private LogViewLine LineAt(int index) => _buffer[(_head + index) % _buffer.Length];

    /// <returns>The number of oldest lines the new one pushed out: 0 or 1.</returns>
    private int Store(LogViewLine line)
    {
        if (_count < _buffer.Length)
        {
            _buffer[(_head + _count) % _buffer.Length] = line;
            _count++;
            return 0;
        }

        if (_buffer.Length < _maxLines)
        {
            Resize(Math.Min(_maxLines, Math.Max(16, _buffer.Length * 2)));
            _buffer[_count++] = line;
            return 0;
        }

        _buffer[_head] = line;
        _head = (_head + 1) % _buffer.Length;
        return 1;
    }

    /// <summary>Moves the lines into a ring of <paramref name="capacity"/>, keeping the newest that fit.</summary>
    private void Resize(int capacity)
    {
        var keep = Math.Min(_count, capacity);
        var next = new LogViewLine[capacity];
        for (int i = 0; i < keep; i++)
            next[i] = LineAt(_count - keep + i);
        _buffer = next;
        _head = 0;
        _count = keep;
    }

    // Indices count from the oldest line, so dropping lines shifts every index; a view that is not following moves
    // up by the same rows, which keeps the lines on screen where they were.
    private void ForgetOldest(int dropped)
    {
        _selectedIndex = _selectedIndex >= dropped ? _selectedIndex - dropped : -1;
        _hoveredIndex = _hoveredIndex >= dropped ? _hoveredIndex - dropped : -1;
        if (!_followTail)
            _scroller.SnapTo(Math.Max(0, _scroller.Offset - dropped * RowHeight));
    }

    // ── Metrics ──

    private static int RowHeight => Tokens.ControlHeightSm;
    private int ContentHeight => _count * RowHeight;

    // The box the next paint fills, not the last one: a key can scroll between a resize and its paint.
    private int ViewHeight => LocalContentBox().Height;
    private int MaxScroll => Math.Max(0, ContentHeight - ViewHeight);

    private void ScrollSnapTo(int offset)
    {
        var clamped = Math.Clamp(offset, 0, MaxScroll);
        _scroller.SnapTo(clamped);
        _followTail = clamped >= MaxScroll;
        RefreshHover();
    }

    private int RowAt(int y)
    {
        y -= _contentArea.Y;
        if (y < 0 || y >= ViewHeight)
            return -1;
        var index = (y + _scroller.Offset) / RowHeight;
        return index < _count ? index : -1;
    }

    private bool InScrollbarStrip(int x) =>
        _scrollbarTrack.Width > 0 && x >= _scrollbarTrack.X && x < _scrollbarTrack.X + _scrollbarTrack.Width;

    private static Color ColorFor(LogViewLevel level) =>
        level switch
        {
            LogViewLevel.Warning => ThemeTokens.SubtleForegroundFor(Tokens.Warning),
            LogViewLevel.Error => ThemeTokens.SubtleForegroundFor(Tokens.Destructive),
            _ => Tokens.Foreground,
        };

    // ── Paint ──

    protected override BoxStyle ComputeBoxStyle() => new() { FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        _contentArea = contentArea;
        if (_followTail)
        {
            _scroller.SnapTo(MaxScroll);
        }
        else
        {
            _scroller.ClampTo(MaxScroll);
            if (!_scroller.IsAnimating && _scroller.Offset >= MaxScroll)
                _followTail = true;
        }

        var rowHeight = RowHeight;
        var padding = Tokens.SpacingSm;
        var offset = _scroller.Offset;
        var overflowing = ContentHeight > contentArea.Height;
        var reserve = overflowing ? ScrollbarPainter.StripWidth : 0;
        var rowWidth = Math.Max(0, contentArea.Width - reserve);
        var textWidth = Math.Max(0, rowWidth - padding * 2);
        _textWidth = textWidth;

        var state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);

        var (first, last) = RowWindow.Compute(offset, contentArea.Height, rowHeight, _count);
        for (int i = first; i <= last && i < _count; i++)
        {
            var line = LineAt(i);
            float y = contentArea.Y + i * rowHeight - offset;
            // RowWindow's inclusive last row lies wholly below the view when the offset is a whole number of rows.
            if (y >= contentArea.Y + contentArea.Height)
                break;
            if (i == _hoveredIndex)
                ctx.FillRectangle(contentArea.X, y, rowWidth, rowHeight, Tokens.HoverStepFor(HostSurface));
            if (i == _selectedIndex)
                ctx.FillRectangle(contentArea.X, y, rowWidth, rowHeight, Tokens.SelectionFill);
            ctx.DrawText(
                line.Text,
                ThemeTokens.FontFamilyMono,
                Tokens.FontSizeSm,
                0,
                ColorFor(line.Level),
                contentArea.X + padding,
                y,
                textWidth,
                rowHeight,
                hAlign: 0,
                vAlign: 1,
                trim: true
            );
        }

        if (overflowing)
        {
            _scrollbarTrack = new Layout.Rectangle(
                contentArea.X + contentArea.Width - ScrollbarPainter.StripWidth,
                contentArea.Y,
                ScrollbarPainter.StripWidth,
                contentArea.Height
            );
            _scrollbar.Paint(ctx, _scrollbarTrack, offset, ContentHeight, contentArea.Height, Tokens);
            if (_scrollbar.IsAnimating || _scroller.IsAnimating)
                Invalidate();
        }
        else
        {
            _scrollbarTrack = default;
        }

        ctx.RestoreState(state);
    }

    // ── Wheel ──

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        if (horizontal || MaxScroll <= 0 || _scrollbar.IsDragging)
            return false;

        // Scaled in floating point so a precision touchpad's sub-detent delta still moves the view.
        var amount = (int)((double)delta / NativeConstants.WHEEL_DELTA * 3 * RowHeight);
        if (!_scroller.ScrollByPixels(amount, MaxScroll))
            return false;
        if (amount > 0)
            _followTail = false;
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        Invalidate();
        _pendingHoverRefresh = true;
        return true;
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        var animating = _scroller.Tick(deltaMs, MaxScroll);
        Invalidate();
        if (animating)
            return;

        OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
        _followTail = _scroller.Offset >= MaxScroll;
        if (_pendingHoverRefresh)
        {
            _pendingHoverRefresh = false;
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.RefreshHoverAtCursor();
        }
    }

    // ── Mouse ──

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        _suppressClick = false;
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;

        if (_scrollbar.BeginDrag(_scrollbarTrack, x, y, _scroller.Offset, ContentHeight, ViewHeight) is int offset)
        {
            ScrollSnapTo(offset);
            _suppressClick = true;
            if (_scrollbar.IsDragging)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            Invalidate();
        }
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        _pointerX = x;
        _pointerY = y;
        // A scrollbar drag holds the capture, so its moves arrive from outside too.
        _pointerInside = x >= 0 && x < Width && y >= 0 && y < Height;

        if (_scrollbar.IsDragging)
        {
            ScrollSnapTo(_scrollbar.DragTo(_scrollbarTrack, x, y, ContentHeight, ViewHeight));
            Invalidate();
            return;
        }

        if (MaxScroll > 0 ? _scrollbar.UpdateHover(_scrollbarTrack, x, y) : _scrollbar.ClearHover())
            Invalidate();
        RefreshHover();
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        if (_scrollbar.IsDragging)
            EndScrollbarDrag();
        _suppressClick = false;
    }

    // The drag tracked neither hover, and the pointer may have left the strip meanwhile.
    private void EndScrollbarDrag()
    {
        _scrollbar.EndDrag();
        _scrollbar.UpdateHover(_scrollbarTrack, _pointerX, _pointerY);
        RefreshHover();
        Invalidate();
    }

    // The row under the pointer changes whenever the content moves, not only when the pointer does.
    private void RefreshHover()
    {
        var overRows = _pointerInside && !_scrollbar.IsDragging && !_scrollbar.IsHovered && !InScrollbarStrip(_pointerX);
        SetHovered(overRows ? RowAt(_pointerY) : -1);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left || !_scrollbar.IsDragging)
            return;

        EndScrollbarDrag();
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        _pointerInside = false;
        if (_scrollbar.ClearHover())
            Invalidate();
        SetHovered(-1);
    }

    protected internal override void OnClick()
    {
        if (_suppressClick)
        {
            _suppressClick = false;
            return;
        }

        base.OnClick();
        if (_hoveredIndex < 0)
            return;
        _selectedIndex = _hoveredIndex;
        Invalidate();
        RaiseSelected(_selectedIndex);
        Activate(_selectedIndex);
    }

    private void SetHovered(int index)
    {
        if (index == _hoveredIndex)
            return;
        _hoveredIndex = index;
        SyncLineTooltip(index);
        Invalidate();
    }

    /// <summary>
    /// Whether the view, at its current size, draws <paramref name="line"/>'s text cut: the row's text width as paint
    /// sets it (the scrollbar reserve and row padding taken off), against the line's mono measure. False while the view
    /// has no width.
    /// </summary>
    public bool IsLineTrimmed(LogViewLine line)
    {
        int width = Width - Padding.Horizontal;
        if (width <= 0)
            return false;
        int reserve = ContentHeight > Height - Padding.Vertical ? ScrollbarPainter.StripWidth : 0;
        int textWidth = Math.Max(0, width - reserve - Tokens.SpacingSm * 2);
        return ThemeRenderer.MeasureText(line.Text, ThemeTokens.FontFamilyMono, Tokens.FontSizeSm).Width > textWidth;
    }

    /// <summary>
    /// A line trimmed to the row's width shows its whole text as a tooltip while hovered; one that fits shows none.
    /// Only the text changes between lines, as DataGrid's cell tooltip does: re-targeting would cancel the dwell.
    /// </summary>
    private void SyncLineTooltip(int index)
    {
        string? text = index >= 0 && index < _count ? LineAt(index).Text : null;
        if (
            text is null
            || _textWidth <= 0
            || ThemeRenderer.MeasureText(text, ThemeTokens.FontFamilyMono, Tokens.FontSizeSm).Width <= _textWidth
        )
        {
            if (_lineTooltip is not null)
                _lineTooltip.Target = null;
            return;
        }

        _lineTooltip ??= new Tooltip { MaxWidth = 560 };
        _lineTooltip.Text = text;
        if (!ReferenceEquals(_lineTooltip.Target, this))
        {
            _lineTooltip.Target = this;
            _lineTooltip.BeginHover(); // attached under the pointer: its MouseEntered has already passed
        }
    }

    internal Tooltip? LineTooltipForTest => _lineTooltip;

    // ── Keyboard ──

    protected internal override bool OnKeyDown(int keyCode)
    {
        switch (keyCode)
        {
            case VkReturn when _selectedIndex >= 0:
                Activate(_selectedIndex);
                return true;
            case VkUp when _count > 0:
                MoveSelection(-1);
                return true;
            case VkDown when _count > 0:
                MoveSelection(1);
                return true;
            case VkPageUp when _count > 0:
                MoveSelection(-PageRows);
                return true;
            case VkPageDown when _count > 0:
                MoveSelection(PageRows);
                return true;
            case VkHome when _count > 0:
                Select(0);
                return true;
            case VkEnd when _count > 0:
                Select(_count - 1);
                return true;
        }
        return base.OnKeyDown(keyCode);
    }

    private int PageRows => Math.Max(1, ViewHeight / RowHeight);

    // With nothing selected the first press takes the newest line, whichever way it goes.
    private void MoveSelection(int rows) =>
        Select(_selectedIndex < 0 ? _count - 1 : Math.Clamp(_selectedIndex + rows, 0, _count - 1));

    private void Select(int index)
    {
        _selectedIndex = index;
        EnsureVisible(index);
        Invalidate();
        RaiseSelected(index);
    }

    private void RaiseSelected(int index) => LineSelected?.Invoke(this, new LogViewLineEventArgs(LineAt(index)));

    private void EnsureVisible(int index)
    {
        var top = index * RowHeight;
        var bottom = top + RowHeight;
        var offset = _scroller.Offset;
        if (top < offset)
            ScrollSnapTo(top);
        else if (bottom > offset + ViewHeight)
            ScrollSnapTo(bottom - ViewHeight);
    }

    private void Activate(int index) => LineActivated?.Invoke(this, new LogViewLineEventArgs(LineAt(index)));

    // ── Focus, theme, layout ──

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
        InvalidateBoxStyle();
    }

    public override Size MeasureOverride(Size available) =>
        new(
            HasExplicitWidth ? AuthoredWidth : Math.Min(DefaultWidth, available.Width),
            HasExplicitHeight ? AuthoredHeight : RowHeight * DefaultVisibleRows
        );
}
