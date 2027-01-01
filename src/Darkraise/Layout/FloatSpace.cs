using System.Runtime.InteropServices;

namespace Darkraise.Layout;

[Flags]
internal enum FloatSides : byte
{
    None = 0,
    Left = 1,
    Right = 2,
    Both = Left | Right,
}

/// <summary>
/// The floats of one block formatting context (CSS 2.1 §9.5) and how far its flow has come, in coordinates of the root's
/// border box. The flow is walked once: margins that may still collapse are held back in a strut, and the floats met
/// meanwhile wait, until something fixes where the strut ends.
/// </summary>
internal sealed class FloatSpace(LayoutContext context)
{
    // The margin box of a float; those of a side start no higher than the ones before them, and Reach is the lowest bottom so
    // far, so that a search leaves out the floats that ended above it.
    private readonly record struct Area(float Edge, float Top, float Bottom, float Reach);

    /// <summary>A block container of the context while it is laid out, and afterwards where its floats are placed from.</summary>
    internal sealed class Level(FloatSpace space, Level? parent, LayoutBox box, float x, float clearance)
    {
        internal FloatSpace Space { get; } = space;

        internal Level? Parent { get; } = parent;

        internal LayoutBox Box { get; } = box;

        // The left edge of the border box.
        internal float X { get; } = x;

        // The highest that the box's clear lets it start.
        internal float Clearance { get; } = clearance;

        // The top of the border box; null while margins may still move it.
        internal float? Top { get; set; }

        internal bool IsRoot => Parent is null;

        internal float ContentX => X + Box.ContentLeft;
    }

    // What placing a line or a box on trial changes.
    internal readonly record struct Mark(int Left, int Right, int Placed, float LastTop, float LeftBottom, float RightBottom);

    private readonly List<Area> _left = [];
    private readonly List<Area> _right = [];
    private readonly List<(LayoutBox Box, Level Level)> _placed = [];
    private readonly List<(LayoutBox Box, Level Level)> _waiting = [];
    private readonly List<Level> _unresolved = [];
    private FloatSides _waitingSides;
    private float _leftBottom = float.NegativeInfinity;
    private float _rightBottom = float.NegativeInfinity;

    // The clearance of the next box opened, and whether it starts where the flow is whatever its margins are.
    private float _clearance = float.NegativeInfinity;
    private bool _isParted;

    internal Level? Current { get; private set; }

    // The top of the last box closed; null while the margins around it may still move it.
    internal float? ClosedTop { get; private set; }

    // Where the flow is: the bottom of the last thing placed, and the margins behind it.
    internal float Edge { get; set; }

    internal MarginSet Strut;

    // The top of the last float: none starts above it.
    internal float LastTop { get; private set; } = float.NegativeInfinity;

    internal float Bottom(FloatSides sides) =>
        Math.Max(
            (sides & FloatSides.Left) != 0 ? _leftBottom : float.NegativeInfinity,
            (sides & FloatSides.Right) != 0 ? _rightBottom : float.NegativeInfinity
        );

    internal Level OpenRoot(LayoutBox box)
    {
        Edge = box.ContentTop;
        Strut = default(MarginSet).AtStartOf(box);
        return Current = new Level(this, null, box, 0, float.NegativeInfinity) { Top = 0 };
    }

    internal Level Open(LayoutBox box, float x, bool canCollapseTop)
    {
        context.Step(1);
        var level = new Level(this, Current, box, x, _clearance);
        _clearance = float.NegativeInfinity;
        Strut.Add(MarginSet.Above(box));
        Current = level;
        _unresolved.Add(level);
        if (!canCollapseTop)
        {
            Resolve();
            Edge += box.ContentTop;
        }
        Strut = Strut.AtStartOf(box);
        return level;
    }

    internal void Close(Level level, CollapsedMargins margins)
    {
        Current = level.Parent!;
        if (!margins.Through || level.Top is not null)
        {
            ClosedTop = level.Top ?? Resolve();
            Edge = ClosedTop.Value + level.Box.Height;
            Strut = margins.Bottom;
            return;
        }
        _unresolved.RemoveAt(_unresolved.Count - 1);
        float own = _isParted ? Edge : Edge + Strut.Value;
        bool isCleared = _isParted || level.Clearance > own;
        if (isCleared && _unresolved.Count > 0)
            ResolveBoxes(own);
        if (_unresolved.Count == 0)
        {
            level.Top = Math.Max(own, level.Clearance);
            PlaceWaiting(own);
        }
        // What collapses with the margins of a cleared box goes on from where they put it.
        if (isCleared)
            Edge = Math.Max(own, level.Clearance) - Strut.Value;
        Strut.Add(margins.Bottom);
        ClosedTop = level.Top;
        _isParted = false;
    }

    // Ends the margins that collapse here: the boxes whose tops waited for them have theirs, and so do the floats in them.
    internal float Resolve()
    {
        float own = _isParted ? Edge : Edge + Strut.Value;
        Edge = ResolveBoxes(own);
        Strut = default;
        _isParted = false;
        PlaceWaiting(own);
        return Edge;
    }

    // A box that clears floats goes below them with what is in it, and the boxes around it stay.
    private float ResolveBoxes(float top)
    {
        foreach (Level level in _unresolved)
            level.Top = top = Math.Max(top, level.Clearance);
        _unresolved.Clear();
        return top;
    }

    // Where some of the floats a box clears still wait, only the clearance can part its margins from theirs, so it takes the
    // place below them whatever its own are; false where none waits.
    internal bool Part(FloatSides sides)
    {
        if (_unresolved.Count == 0 || (_waitingSides & sides) == 0)
            return false;
        Resolve();
        Edge = Bottom(sides);
        _isParted = true;
        return true;
    }

    // Puts the next box below the floats its clear names.
    internal void Clear(FloatSides sides) => _clearance = Bottom(sides);

    internal bool IsEmpty => _placed.Count == 0 && _waiting.Count == 0;

    internal bool IsClearFrom(float y) => IsEmpty || _waiting.Count == 0 && NextBottom(y) is null;

    internal bool HasUnresolved => _unresolved.Count > 0;

    internal readonly record struct Attempt(
        Level[] Unresolved,
        (LayoutBox, Level)[] Waiting,
        FloatSides WaitingSides,
        float Edge,
        MarginSet Strut,
        Mark Mark
    );

    // Resolves with a margin of the next box, and gives what takes that back.
    internal Attempt Try(float margin)
    {
        var before = new Attempt([.. _unresolved], [.. _waiting], _waitingSides, Edge, Strut, Save());
        context.Step(_unresolved.Count + _waiting.Count);
        Strut.Add(margin);
        Resolve();
        return before;
    }

    internal void TakeBack(in Attempt before)
    {
        Restore(before.Mark);
        foreach (Level level in before.Unresolved)
            level.Top = null;
        _unresolved.AddRange(before.Unresolved);
        _waiting.AddRange(before.Waiting);
        (Edge, Strut, _waitingSides) = (before.Edge, before.Strut, before.WaitingSides);
    }

    internal Mark Save() => new(_left.Count, _right.Count, _placed.Count, LastTop, _leftBottom, _rightBottom);

    internal void Restore(in Mark mark)
    {
        CollectionsMarshal.SetCount(_left, mark.Left);
        CollectionsMarshal.SetCount(_right, mark.Right);
        _placed.RemoveRange(mark.Placed, _placed.Count - mark.Placed);
        (LastTop, _leftBottom, _rightBottom) = (mark.LastTop, mark.LeftBottom, mark.RightBottom);
    }

    // Takes in a float met in the flow, which is laid out already.
    internal void Add(LayoutBox box, Level level)
    {
        if (_unresolved.Count > 0)
        {
            _waiting.Add((box, level));
            _waitingSides |= box.Style.FloatSide();
        }
        else
            Place(box, level, Edge + Strut.Value);
    }

    private void PlaceWaiting(float top)
    {
        if (_waiting.Count == 0)
            return;
        foreach ((LayoutBox box, Level level) in _waiting)
            Place(box, level, level.Top ?? top);
        _waiting.Clear();
        _waitingSides = FloatSides.None;
    }

    // Places a float at a height or below it (CSS 2.1 §9.5.1): under the tops of the floats before it, where it has room.
    internal void Place(LayoutBox box, Level level, float y)
    {
        float left = level.ContentX;
        float right = left + level.Box.ContentWidth;
        float width = box.Width + box.Margin.Horizontal;
        y = Math.Max(Math.Max(y, LastTop), Bottom(box.Style.ClearedSides()));
        (float from, float to) = Band(y, 0, left, right);
        while ((from > left || to < right) && width > Math.Max(0, to - from) + InlineLayout.Epsilon && NextBottom(y) is { } next)
        {
            y = next;
            (from, to) = Band(y, 0, left, right);
        }
        if (from > left || to < right)
            to = Math.Max(from, to);
        PlaceAt(box, level, box.Style.FloatSide() == FloatSides.Left ? from : to - width, y);
    }

    internal void PlaceAt(LayoutBox box, Level level, float x, float y)
    {
        float width = box.Width + box.Margin.Horizontal;
        float bottom = y + Math.Max(0, box.Height + box.Margin.Vertical);
        bool isLeft = box.Style.FloatSide() == FloatSides.Left;
        box.X = x + box.Margin.Left;
        box.Y = y + box.Margin.Top;
        _placed.Add((box, level));
        LastTop = y;
        if (isLeft)
            _leftBottom = Math.Max(_leftBottom, bottom);
        else
            _rightBottom = Math.Max(_rightBottom, bottom);
        if (width <= 0 || bottom <= y)
            return;
        List<Area> side = isLeft ? _left : _right;
        float reach = side.Count > 0 ? Math.Max(side[^1].Reach, bottom) : bottom;
        side.Add(new Area(isLeft ? x + width : x, y, bottom, reach));
    }

    // The part of a width that floats leave free over a height from y on, or right at y.
    internal (float Left, float Right) Band(float y, float height, float left, float right)
    {
        float below = y + height;
        for (int i = First(_left, y); i < _left.Count && Meets(_left[i], y, below); i++)
            if (_left[i].Bottom > y)
                left = Math.Max(left, _left[i].Edge);
        for (int i = First(_right, y); i < _right.Count && Meets(_right[i], y, below); i++)
            if (_right[i].Bottom > y)
                right = Math.Min(right, _right[i].Edge);
        return (left, right);
    }

    private bool Meets(in Area area, float y, float below)
    {
        context.Step(1);
        return area.Top <= y || area.Top < below;
    }

    // The first float of a side that may end below a height.
    private static int First(List<Area> side, float y)
    {
        int low = 0;
        int high = side.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (side[middle].Reach > y)
                high = middle;
            else
                low = middle + 1;
        }
        return low;
    }

    // Where the next float below a height ends; null for none.
    internal float? NextBottom(float y)
    {
        float next = float.PositiveInfinity;
        foreach (List<Area> side in (ReadOnlySpan<List<Area>>)[_left, _right])
            for (int i = First(side, y); i < side.Count && side[i].Top < next; i++)
            {
                context.Step(1);
                if (side[i].Bottom > y)
                    next = Math.Min(next, side[i].Bottom);
            }
        return float.IsPositiveInfinity(next) ? null : next;
    }

    // Once every box has its place: the floats' places, from the border boxes of the containers that hold them.
    internal void Finish()
    {
        foreach ((LayoutBox box, Level level) in _placed)
        {
            box.X -= level.X;
            for (Level? at = level; at is { IsRoot: false }; at = at.Parent)
            {
                context.Step(1);
                box.Y -= at.Box.Y;
            }
        }
    }
}
