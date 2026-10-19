using Darkraise.Git.Staging;

namespace Darkraise.Win32UI.Controls;

// Line selection over a diff's rows, kept as line references so it survives a switch between unified and side by
// side. A click selects one row's changed lines and sets the anchor; shift-click and dragging select every changed
// line from the anchor row to the row under the pointer.
internal sealed class DiffSelection
{
    private readonly HashSet<DiffLineRef> _lines = [];
    private int _anchor = -1;

    public IReadOnlySet<DiffLineRef> Lines => _lines;

    public int Anchor => _anchor;

    // Returns whether the selected lines changed.
    public bool Clear()
    {
        _anchor = -1;
        if (_lines.Count == 0)
            return false;
        _lines.Clear();
        return true;
    }

    // A click on a context row or a hunk header clears the lines but still anchors a range there.
    public bool Click(IReadOnlyList<DiffRow> rows, int row)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (row < 0 || row >= rows.Count)
            return Clear();
        _anchor = row;
        return Replace(DiffLayout.LineRefs(rows[row]));
    }

    public bool Extend(IReadOnlyList<DiffRow> rows, int row)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (_anchor < 0 || _anchor >= rows.Count)
            return Click(rows, row);
        var target = Math.Clamp(row, 0, rows.Count - 1);
        var (from, to) = _anchor <= target ? (_anchor, target) : (target, _anchor);
        var refs = new List<DiffLineRef>();
        for (var i = from; i <= to; i++)
            refs.AddRange(DiffLayout.LineRefs(rows[i]));
        return Replace(refs);
    }

    // The rows change when the layout does; the lines stay and a new click sets a new anchor.
    public void ResetAnchor() => _anchor = -1;

    public bool Contains(DiffLineRef line) => _lines.Contains(line);

    public int CountInHunk(int hunk) => _lines.Count(line => line.Hunk == hunk);

    private bool Replace(IEnumerable<DiffLineRef> refs)
    {
        var next = refs.ToHashSet();
        if (next.SetEquals(_lines))
            return false;
        _lines.Clear();
        _lines.UnionWith(next);
        return true;
    }
}
