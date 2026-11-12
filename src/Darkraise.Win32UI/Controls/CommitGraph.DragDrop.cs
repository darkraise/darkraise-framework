namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using static Darkraise.Win32UI.Controls.CommitGraphGeometry;

/// <summary>Raised by <see cref="CommitGraph.DragStarted"/>.</summary>
public sealed class CommitGraphDragEventArgs(int row, int badge, Point position) : EventArgs
{
    /// <summary>The row the press was on.</summary>
    public int Row { get; } = row;

    /// <summary>The index into that row's <see cref="CommitGraphRow.Refs"/> of the ref chip pressed, or -1.</summary>
    public int Badge { get; } = badge;

    /// <summary>The press position in the graph's own coordinates.</summary>
    public Point Position { get; } = position;
}

/// <summary>
/// Drag and drop for a graph that stays sealed: a consumer starts a <see cref="Input.DragSession"/> from
/// <see cref="DragStarted"/>, and takes drops in an ancestor that implements <see cref="Input.IDropTarget"/>, using
/// <see cref="RowIndexAt"/> and <see cref="RefBadgeAt"/> to find what is under the pointer and
/// <see cref="DropHighlightRow"/> to outline it.
/// </summary>
public sealed partial class CommitGraph
{
    // Ref chip extents of the rows painted last, relative to the row's left edge; only painted chips can be hit.
    private readonly Dictionary<int, (float X, float Width)[]> _badgeBounds = [];
    private int _dropHighlightRow = -1;
    private int _pressRow = -1;
    private int _pressBadge = -1;
    private int _pressX;
    private int _pressY;
    private int _dragThresholdX = SystemDragThreshold.X;
    private int _dragThresholdY = SystemDragThreshold.Y;

    /// <summary>
    /// Raised once per press when the left button, pressed on a row, moves past the system drag threshold. A
    /// handler typically calls <see cref="Input.DragSession.Begin"/>; the press then produces no further events.
    /// </summary>
    public event EventHandler<CommitGraphDragEventArgs>? DragStarted;

    /// <summary>
    /// The row under (<paramref name="x"/>, <paramref name="y"/>) relative to the control's outer edge, or -1 outside
    /// its content box (the border and <see cref="Control.Padding"/> band included), over its scrollbar or below the
    /// last row.
    /// </summary>
    public int RowIndexAt(float x, float y)
    {
        if (!(x >= 0 && x < Width && y >= 0 && y < Height))
            return -1;
        var (ix, iy) = ((int)MathF.Floor(x), (int)MathF.Floor(y));
        return InScrollbar(ix, iy) ? -1 : RowAtPoint(ix, iy);
    }

    /// <summary>
    /// The row and the index into its <see cref="CommitGraphRow.Refs"/> of the ref chip under
    /// (<paramref name="x"/>, <paramref name="y"/>), or (-1, -1). Chips are hit-tested as they were last painted; a
    /// chip that did not fit is not painted and cannot be hit.
    /// </summary>
    public (int Row, int Badge) RefBadgeAt(float x, float y)
    {
        var row = RowIndexAt(x, y);
        if (row < 0 || !_badgeBounds.TryGetValue(row, out var bounds))
            return (-1, -1);
        var content = Content;
        var top = content.Y + row * _rowHeight - _offset + (_rowHeight - BadgeHeight) / 2f;
        if (y < top || y >= top + BadgeHeight)
            return (-1, -1);
        for (var i = 0; i < bounds.Length; i++)
        {
            if (x >= content.X + bounds[i].X && x < content.X + bounds[i].X + bounds[i].Width)
                return (row, i);
        }
        return (-1, -1);
    }

    /// <summary>
    /// A row outlined as the target of a drop, or -1 for none. Set it from <see cref="Input.IDropTarget.OnDragOver"/>
    /// and clear it on leave and drop; replacing <see cref="Rows"/> clears it.
    /// </summary>
    public int DropHighlightRow
    {
        get => _dropHighlightRow;
        set
        {
            value = Math.Max(-1, value);
            if (_dropHighlightRow == value)
                return;
            _dropHighlightRow = value;
            Invalidate();
        }
    }

    internal void SetDragThresholdForTest(int x, int y) => (_dragThresholdX, _dragThresholdY) = (x, y);

    internal void MouseMoveForTest(int x, int y) => OnMouseMove(x, y);

    internal void MouseUpForTest(MouseButton button, int x, int y) => OnMouseUp(button, x, y);

    private void ResetDragState()
    {
        _badgeBounds.Clear();
        _dropHighlightRow = -1;
        _pressRow = -1;
    }

    private void RecordBadges(int index, IReadOnlyList<BadgePlacement> placements, float left)
    {
        if (placements.Count == 0)
            return;
        var bounds = new (float X, float Width)[placements.Count];
        for (var i = 0; i < placements.Count; i++)
            bounds[i] = (placements[i].X - left, placements[i].Width);
        _badgeBounds[index] = bounds;
    }

    private void ArmDrag(int row, int badge, int x, int y)
    {
        _pressRow = row;
        _pressBadge = badge;
        _pressX = x;
        _pressY = y;
    }

    // True when the move raised DragStarted; the press is spent either way once it has.
    private bool TryStartDrag(int x, int y)
    {
        // A press whose capture was lost or handed to a popup never sees its mouse-up, and must not start a drag on a later hover.
        if (_pressRow >= 0 && (OwnerWindow ?? FindOwnerWindow())?.InputRouter is { } router && !router.IsPressHeldBy(this))
            _pressRow = -1;

        if (_pressRow < 0 || !SystemDragThreshold.Exceeds(x - _pressX, y - _pressY, _dragThresholdX, _dragThresholdY))
            return false;
        var args = new CommitGraphDragEventArgs(_pressRow, _pressBadge, new Point(_pressX, _pressY));
        _pressRow = -1;
        DragStarted?.Invoke(this, args);
        return true;
    }

    private void PaintDropHighlight(IDrawingContext ctx, float left, float top, float width, int first, int last)
    {
        if (_dropHighlightRow < first || _dropHighlightRow > last)
            return;
        var y = top + _dropHighlightRow * _rowHeight - _offset;
        ctx.DrawRoundedRect(left + 1f, y + 1f, width - 2f, _rowHeight - 2f, Tokens.RadiusSm, Tokens.Primary.Base, 2f);
    }
}
