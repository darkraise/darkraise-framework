namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Win32UI.Controls.CodeActions;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.CodeLenses;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Controls.Diff;
using Darkraise.Win32UI.Controls.Editing;
using Darkraise.Win32UI.Controls.InlayHints;
using Darkraise.Win32UI.Controls.Refactoring;
using Darkraise.Win32UI.Controls.Snippets;
using Darkraise.Win32UI.Controls.Symbols;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public partial class CodeDisplay
{
    // ── Bookmarks ──

    /// <summary>The bookmarked line numbers (0-based), in ascending order.</summary>
    public IReadOnlyCollection<int> Bookmarks => _bookmarks;

    /// <summary>Toggle a bookmark on the caret's line.</summary>
    public void ToggleBookmark()
    {
        if (!_bookmarks.Remove(_caretLine))
            _bookmarks.Add(_caretLine);
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Remove all bookmarks.</summary>
    public void ClearBookmarks()
    {
        if (_bookmarks.Count == 0)
            return;
        _bookmarks.Clear();
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Move the caret to the next bookmark below it, wrapping to the first.</summary>
    public void NextBookmark() => GoToBookmark(forward: true);

    /// <summary>Move the caret to the previous bookmark above it, wrapping to the last.</summary>
    public void PreviousBookmark() => GoToBookmark(forward: false);

    private void GoToBookmark(bool forward)
    {
        if (_bookmarks.Count == 0)
            return;
        EnsureInputLayout();
        int target = -1;
        if (forward)
        {
            foreach (int l in _bookmarks)
                if (l > _caretLine)
                {
                    target = l;
                    break;
                }
            if (target < 0)
                target = _bookmarks.Min; // wrap to first
        }
        else
        {
            foreach (int l in _bookmarks)
                if (l < _caretLine)
                    target = l; // last one still below the caret
                else
                    break;
            if (target < 0)
                target = _bookmarks.Max; // wrap to last
        }
        _secondaryCarets.Clear();
        MoveCaret(target, 0, false);
    }

    // Keep bookmark line numbers correct across edits that add/remove lines.
    private void AdjustBookmarks(TextChange change) => AdjustLineSet(_bookmarks, change);

    // Keep a set of line indices (bookmarks, fold starts) correct across an edit that adds/removes lines:
    // drop indices strictly inside the replaced span, shift those below by the line delta, clear on reset.
    private void AdjustLineSet(SortedSet<int> set, TextChange change)
    {
        if (set.Count == 0)
            return;
        if (change.IsReset)
        {
            set.Clear();
            return;
        }
        int delta = change.NewLineCount - change.OldLineCount;
        if (delta == 0)
            return;
        int spanEnd = change.StartLine + change.OldLineCount; // exclusive
        var updated = new List<int>(set.Count);
        foreach (int l in set)
        {
            if (l > change.StartLine && l < spanEnd)
                continue;
            updated.Add(l >= spanEnd ? l + delta : l);
        }
        set.Clear();
        int n = _document.LineCount;
        foreach (int l in updated)
            if (l >= 0 && l < n)
                set.Add(l);
    }

    // ── Code folding ──

    // The end line of the indentation-based foldable region starting at `start` — the last non-blank line
    // more indented than `start`. Returns `start` itself when the line isn't a foldable header.
    private int FoldableRegionEnd(int start) => FoldableRegionEnd(start, out _);

    private int FoldableRegionEnd(int start, out int visited)
    {
        visited = 1;
        int n = _document.LineCount;
        if ((uint)start >= (uint)n)
            return start;
        string s = _document.GetLine(start);
        if (IsLeadingWhitespaceOnly(s, s.Length))
            return start;
        int baseIndent = VisualColumn(s, LeadingWhitespace(s));
        int end = start;
        for (int i = start + 1; i < n; i++)
        {
            visited++;
            string t = _document.GetLine(i);
            if (IsLeadingWhitespaceOnly(t, t.Length))
                continue; // blank lines stay with the region only if a deeper line follows
            if (VisualColumn(t, LeadingWhitespace(t)) > baseIndent)
                end = i;
            else
                break;
        }
        return end;
    }

    /// <summary>Whether the line begins a foldable region (has more-indented lines beneath it).</summary>
    public bool IsFoldable(int line) => FoldableRegionEnd(line) > line;

    /// <summary>Whether the region starting at the line is currently collapsed.</summary>
    public bool IsFolded(int line) => _foldedStarts.Contains(line) && FoldableRegionEnd(line) > line;

    /// <summary>Collapse or expand the foldable region starting at the caret's line (or the given line).</summary>
    public void ToggleFold() => ToggleFold(_caretLine);

    /// <summary>Collapse or expand the foldable region starting at <paramref name="line"/>.</summary>
    public void ToggleFold(int line)
    {
        if (!IsFoldable(line))
            return;
        if (!_foldedStarts.Remove(line))
            _foldedStarts.Add(line);
        _visibleDirty = true;
        // If the caret is now hidden inside a collapsed region, pull it to the fold header.
        if (!IsLineVisible(_caretLine))
            MoveCaret(NearestVisibleLine(_caretLine), _caretCol, false);
        else
        {
            EnsureCaretVisible();
            Invalidate();
            RaiseStateChanged();
        }
    }

    /// <summary>Collapse every foldable region.</summary>
    public void FoldAll()
    {
        int n = _document.LineCount;
        for (int i = 0; i < n; i++)
            if (IsFoldable(i))
                _foldedStarts.Add(i);
        _visibleDirty = true;
        if (!IsLineVisible(_caretLine))
            MoveCaret(NearestVisibleLine(_caretLine), 0, false);
        else
        {
            EnsureCaretVisible();
            Invalidate();
            RaiseStateChanged();
        }
    }

    /// <summary>
    /// Collapse every region if any is expanded, otherwise expand every one. Visual Studio's
    /// Edit.ToggleAllOutlining, and one press either way — not <see cref="FoldAll"/> under another
    /// name, which would leave a fully folded document with no toggle back.
    /// </summary>
    private void ToggleAllFolds()
    {
        int n = _document.LineCount;
        for (int i = 0; i < n; i++)
        {
            if (IsFoldable(i) && !IsFolded(i))
            {
                FoldAll();
                return;
            }
        }

        UnfoldAll();
    }

    /// <summary>Expand every collapsed region.</summary>
    public void UnfoldAll()
    {
        if (_foldedStarts.Count == 0)
            return;
        _foldedStarts.Clear();
        _visibleDirty = true;
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private void EnsureVisibleLines()
    {
        EnsureCodeLenses(); // may flag _visibleDirty when the set of reserved annotation rows changed
        if (!_visibleDirty)
            return;
        using var pass = PassTimingsForTest?.Measure("VisibleRows");
        int n = _document.LineCount;
        PassTimingsForTest?.Visited("VisibleRows", n);
        // Wrapped rows can legitimately outnumber lines by a large factor.
        int capacity = _wordWrap ? Math.Max(n, _visibleLines.Count) : n;
        ResetLines(_visibleLines, capacity);
        ResetLines(_rowStart, capacity);
        ResetLines(_rowEnd, capacity);
        int i = 0;
        while (i < n)
        {
            EmitLineRows(i);
            if (_foldedStarts.Count > 0 && _foldedStarts.Contains(i))
            {
                int end = FoldableRegionEnd(i);
                if (end > i)
                {
                    i = end + 1;
                    continue;
                }
            }
            i++;
        }
        _visibleDirty = false;
    }

    // Append one visual row per wrap segment of a line (a single full-width row when wrap is off → identity),
    // preceded by a reserved code-lens annotation row (segment start -1) when the line carries any lens.
    private void EmitLineRows(int line)
    {
        if (_codeLensByLine.Count > 0 && _codeLensByLine.ContainsKey(line))
        {
            _visibleLines.Add(line);
            _rowStart.Add(-1); // sentinel: a lens annotation row sits directly above this line's first text row
            _rowEnd.Add(-1);
        }
        string s = _document.GetLine(line);
        if (!_wordWrap || _wrapColumns == int.MaxValue || s.Length == 0)
        {
            _visibleLines.Add(line);
            _rowStart.Add(0);
            _rowEnd.Add(s.Length);
            return;
        }
        int pos = 0;
        while (pos < s.Length)
        {
            int end = WrapSegmentEnd(s, pos, _wrapColumns);
            _visibleLines.Add(line);
            _rowStart.Add(pos);
            _rowEnd.Add(end);
            pos = end;
        }
    }

    // The raw index where the wrap segment starting at `start` ends, fitting ≤ cols visual columns and
    // preferring a break just after the last whitespace (word wrap); falls back to a hard break for a long word.
    private int WrapSegmentEnd(string s, int start, int cols)
    {
        int vis = 0,
            i = start,
            lastBreak = -1;
        while (i < s.Length)
        {
            int w = s[i] == '\t' ? _tabSize - vis % _tabSize : 1;
            if (vis + w > cols && i > start)
                break; // would overflow this row (always keep ≥1 char to make progress)
            vis += w;
            i++;
            if (i < s.Length && (s[i - 1] == ' ' || s[i - 1] == '\t'))
                lastBreak = i; // a break opportunity sits just after this whitespace
        }
        if (i >= s.Length)
            return s.Length;
        return lastBreak > start ? lastBreak : i;
    }

    private int VisibleRowCount()
    {
        EnsureVisibleLines();
        return _visibleLines.Count;
    }

    // Visual row → document line.
    private int RowToLine(int row)
    {
        EnsureVisibleLines();
        if (_visibleLines.Count == 0)
            return 0;
        return _visibleLines[Math.Clamp(row, 0, _visibleLines.Count - 1)];
    }

    private int RowStart(int row)
    {
        EnsureVisibleLines();
        return _rowStart.Count == 0 ? 0 : _rowStart[Math.Clamp(row, 0, _rowStart.Count - 1)];
    }

    private int RowEnd(int row)
    {
        EnsureVisibleLines();
        return _rowEnd.Count == 0 ? 0 : _rowEnd[Math.Clamp(row, 0, _rowEnd.Count - 1)];
    }

    // Visual column of a row's segment start — the horizontal origin offset (0 unless this is a wrapped row).
    private int RowSegBase(int row) => VisualColumn(_document.GetLine(RowToLine(row)), RowStart(row));

    // Document line → its FIRST visual row. A hidden (folded) line maps to its fold header's row.
    private int LineToRow(int line)
    {
        EnsureVisibleLines();
        if (_visibleLines.Count == 0)
            return 0;
        int lo = 0,
            hi = _visibleLines.Count; // lower bound: first row with _visibleLines[row] >= line
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_visibleLines[mid] < line)
                lo = mid + 1;
            else
                hi = mid;
        }
        if (lo < _visibleLines.Count && _visibleLines[lo] == line)
        {
            // Skip the reserved code-lens annotation row(s) to reach the line's first text row.
            while (lo < _visibleLines.Count - 1 && _rowStart[lo] < 0 && _visibleLines[lo] == line)
                lo++;
            return lo; // first text segment of the line
        }
        return Math.Max(0, lo - 1); // line hidden → its fold header row
    }

    // How many visual rows a document line occupies — one unless it wrapped.
    private int LineSegmentCount(int line)
    {
        EnsureVisibleLines();
        int first = LineToRow(line);
        int count = 0;
        for (int row = first; row < _visibleLines.Count && _visibleLines[row] == line; row++)
            count++;
        return Math.Max(1, count);
    }

    // Document line + wrap segment -> visual row, clamped into the line's real segments. The segment
    // is an ORDINAL — the offset from the line's first row — never RowSegBase, which is a visual
    // column. A line that has since been folded away resolves to its fold header's row.
    private int LineSegmentToRow(int line, int segment) =>
        LineToRow(line) + Math.Min(Math.Max(0, segment), LineSegmentCount(line) - 1);

    /// <summary>Whether <paramref name="row"/> is where <paramref name="line"/> begins, rather than one of
    /// its wrapped continuation rows. What the gutter keys off: a line's number, fold chevron, bookmark
    /// and diagnostic marker belong to it once, not once per visual row.</summary>
    private bool IsLineFirstRow(int row, int line) => LineToRow(line) == row;

    // Document (line, col) → the visual row containing that column (its wrap segment).
    private int LineColToRow(int line, int col)
    {
        int row = LineToRow(line);
        EnsureVisibleLines();
        while (row + 1 < _visibleLines.Count && _visibleLines[row + 1] == line && col >= _rowEnd[row])
            row++;
        return row;
    }

    private bool IsLineVisible(int line)
    {
        EnsureVisibleLines();
        return _visibleLines.Count > 0 && _visibleLines[LineToRow(line)] == line;
    }

    private int NearestVisibleLine(int line) => RowToLine(LineToRow(line));

    // Screen Y of the row containing (line, col). Identity with line*lineHeight when nothing is folded/wrapped.
    private int LineYCol(int line, int col) => _textTop - _scrollY + LineColToRow(line, col) * _lineHeight;

    // Screen X of a column, relative to its wrap segment's start (so wrapped continuations align to the left).
    private float ColX(int line, int col)
    {
        int row = LineColToRow(line, col);
        int segBase = VisualColumn(_document.GetLine(line), RowStart(row));
        return _textX - _scrollX + (VisualColumn(_document.GetLine(line), col) - segBase) * _charWidth + InlayShift(line, col);
    }

    private int LineIndentVisual(int line)
    {
        string s = _document.GetLine(line);
        return IsLeadingWhitespaceOnly(s, s.Length) ? int.MaxValue : VisualColumn(s, LeadingWhitespace(s));
    }

    // The enclosing scope headers (outermost first) for the top visible line: less-indented lines above it
    // whose region contains it. Drives sticky scroll.
    private List<int> StickyHeaders() => StickyHeadersFor(RowToLine(_scrollY / Math.Max(1, _lineHeight)));

    private List<int> StickyHeadersFor(int topLine)
    {
        var result = new List<int>();
        int minIndent = LineIndentVisual(topLine);
        for (int i = topLine - 1; i >= 0 && result.Count < StickyMaxHeaders; i--)
        {
            string s = _document.GetLine(i);
            if (IsLeadingWhitespaceOnly(s, s.Length))
                continue;
            int ind = VisualColumn(s, LeadingWhitespace(s));
            if (ind < minIndent && FoldableRegionEnd(i) >= topLine)
            {
                result.Add(StickyDisplayLine(i));
                minIndent = ind;
                if (ind == 0)
                    break;
            }
        }
        result.Reverse();
        return result;
    }

    // The line to PIN for a region. When the region opens with a brace on its own line (Allman style), the
    // declaration sits above it — show that ("public sealed class Foo"), not the bare "{". Handles both
    // more-indented signature continuations and same-indent multi-line signatures (climbing trailing ','/'(').
    private int StickyDisplayLine(int headerLine)
    {
        string h = _document.GetLine(headerLine);
        int t = LeadingWhitespace(h);
        if (t >= h.Length || h[t] != '{')
            return headerLine; // already a declaration (e.g. "class Foo {" or "def m:")
        int braceIndent = VisualColumn(h, t);
        for (int i = headerLine - 1; i >= 0; i--)
        {
            string s = _document.GetLine(i);
            if (IsLeadingWhitespaceOnly(s, s.Length))
                continue;
            int ind = VisualColumn(s, LeadingWhitespace(s));
            if (ind > braceIndent)
                continue; // an indented wrapped-signature continuation → keep scanning upward
            if (ind < braceIndent)
                break; // reached an outer scope without a declaration → keep the brace line
            // ind == braceIndent: the declaration, or the last line of a same-indent multi-line signature.
            // Climb past further signature lines (each opened by a trailing ',' or '(') to the first line.
            int decl = i;
            for (int j = i - 1; j >= 0; j--)
            {
                string above = _document.GetLine(j);
                if (IsLeadingWhitespaceOnly(above, above.Length))
                    break;
                if (VisualColumn(above, LeadingWhitespace(above)) < braceIndent)
                    break;
                string trimmed = above.TrimEnd();
                char last = trimmed.Length > 0 ? trimmed[^1] : ' ';
                if (last != ',' && last != '(')
                    break; // a complete prior line → `decl` is the declaration's first line
                decl = j;
            }
            return decl;
        }
        return headerLine;
    }

    /// <summary>The pinned scope-header lines if <paramref name="topLine"/> were the top visible line (test hook).</summary>
    internal IReadOnlyList<int> DebugStickyHeadersAt(int topLine) => StickyHeadersFor(topLine);

    // Below the breadcrumb strip (when shown) but flush with it — unlike _textTop, this excludes TopPad so the
    // band butts against the text area's top edge instead of floating below it.
    private int StickyBandTop() => _contentRect.Y + (_showBreadcrumbs ? BreadcrumbHeight : 0);

    internal int StickyBandTopForTest() => StickyBandTop();

    internal int TextAreaTopForTest() => _textTop - TopPad;

    private void PaintStickyHeaders(IDrawingContext ctx, Rectangle contentArea, SyntaxTheme palette)
    {
        var headers = StickyHeaders();
        headers.RemoveAll(h => !IsLineVisible(h)); // never pin a line that a fold has hidden
        if (headers.Count == 0)
            return;
        int bandTop = StickyBandTop();
        int bandH = headers.Count * _lineHeight;
        // Span the full content width; the v-scrollbar and minimap repaint over their own strips afterward.
        int bandW = contentArea.Width;
        for (int k = 0; k < headers.Count; k++)
        {
            int y = bandTop + k * _lineHeight;
            ctx.FillRectangle(contentArea.X, y, bandW, _lineHeight, Tokens.Surface2);
            if (_showLineNumbers && _gutterW > 0)
                ctx.DrawText(
                    (headers[k] + 1).ToString(CultureInfo.CurrentCulture),
                    FontFamily,
                    _fontSize,
                    0,
                    Tokens.ForegroundSubtle,
                    contentArea.X + GutterLeftPad,
                    y,
                    _gutterW - GutterLeftPad - GutterRightPad,
                    _lineHeight,
                    2,
                    1
                );
        }
        ctx.SetClip(_textX, bandTop, _viewTextW, bandH);
        for (int k = 0; k < headers.Count; k++)
            PaintLine(ctx, headers[k], bandTop + k * _lineHeight, palette);
        ctx.ResetClip();
        if (_showLineNumbers && _gutterW > 0) // keep the gutter separator visible through the band
            ctx.FillRectangle(contentArea.X + _gutterW, bandTop, 1, bandH, Tokens.Border);
        ctx.FillRectangle(contentArea.X, bandTop + bandH, bandW, 1, Tokens.BorderSubtle);
    }

    // A faint "⋯" after a collapsed region's header line, marking the hidden content.
    private void PaintFoldIndicator(IDrawingContext ctx, int line, int y)
    {
        string s = _document.GetLine(line);
        int vc = VisualColumn(s, s.Length);
        float x = _textX - _scrollX + (vc + 1) * _charWidth;
        if (x > _textX + _viewTextW)
            return;
        ctx.DrawText("⋯", FontFamily, _fontSize, 0, Tokens.ForegroundSubtle, x, y, _charWidth * 2, _lineHeight, 0, 1);
    }

    /// <summary>The document line shown at each visual row (test hook for folding).</summary>
    internal IReadOnlyList<int> DebugVisibleLines()
    {
        EnsureVisibleLines();
        return _visibleLines;
    }

    /// <summary>Force word wrap at a fixed visual-column width (test hook; viewport-derived width is non-deterministic).</summary>
    internal void DebugForceWrap(int columns)
    {
        _wordWrap = true;
        _debugWrapOverride = true;
        _wrapColumns = columns;
        _visibleDirty = true;
    }

    /// <summary>A visual row's top edge in control coordinates, and the gutter's width — what a test needs
    /// to look at, or click on, one row's gutter.</summary>
    internal int DebugRowY(int row) => _textTop - _scrollY + row * _lineHeight;

    internal int DebugGutterWidth() => _gutterW;

    internal int DebugRowHeight() => _lineHeight;

    /// <summary>Each visual row's (line, segment-start, segment-end) for word-wrap tests.</summary>
    internal IReadOnlyList<(int Line, int Start, int End)> DebugVisualRows()
    {
        EnsureVisibleLines();
        var rows = new List<(int, int, int)>(_visibleLines.Count);
        for (int r = 0; r < _visibleLines.Count; r++)
            rows.Add((_visibleLines[r], _rowStart[r], _rowEnd[r]));
        return rows;
    }
}
