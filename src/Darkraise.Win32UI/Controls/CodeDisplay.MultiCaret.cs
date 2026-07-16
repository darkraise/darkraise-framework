namespace Darkraise.Win32UI.Controls;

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
    // ── Multi-cursor ──

    private sealed class Caret
    {
        public int AnchorLine,
            AnchorCol,
            CaretLine,
            CaretCol,
            DesiredCol;

        public bool HasSelection => AnchorLine != CaretLine || AnchorCol != CaretCol;

        public (int sL, int sC, int eL, int eC) Ordered() =>
            AnchorLine < CaretLine || (AnchorLine == CaretLine && AnchorCol <= CaretCol)
                ? (AnchorLine, AnchorCol, CaretLine, CaretCol)
                : (CaretLine, CaretCol, AnchorLine, AnchorCol);
    }

    /// <summary>Number of active carets — 1 in normal single-cursor mode, more during multi-cursor editing.</summary>
    public int CaretCount => 1 + _secondaryCarets.Count;

    private bool HasMultipleCarets => _secondaryCarets.Count > 0;

    private Caret PrimaryCaret() =>
        new()
        {
            AnchorLine = _anchorLine,
            AnchorCol = _anchorCol,
            CaretLine = _caretLine,
            CaretCol = _caretCol,
            DesiredCol = _desiredCol,
        };

    private void WritePrimary(Caret c)
    {
        _anchorLine = c.AnchorLine;
        _anchorCol = c.AnchorCol;
        _caretLine = c.CaretLine;
        _caretCol = c.CaretCol;
        _desiredCol = c.DesiredCol;
        _hasSelection = c.HasSelection;
    }

    // Primary first, then secondaries; each a fresh independent Caret. The primary mirrors the _caret*/_anchor* fields.
    private List<Caret> AllCarets()
    {
        var list = new List<Caret>(_secondaryCarets.Count + 1) { PrimaryCaret() };
        list.AddRange(_secondaryCarets);
        return list;
    }

    /// <summary>Drop all secondary carets, leaving only the primary. Returns true if anything changed.</summary>
    public bool CollapseCarets()
    {
        if (_secondaryCarets.Count == 0)
            return false;
        _secondaryCarets.Clear();
        _coalesceBroken = true;
        Invalidate();
        RaiseStateChanged();
        return true;
    }

    private static int ComparePos(int l1, int c1, int l2, int c2) => l1 != l2 ? l1.CompareTo(l2) : c1.CompareTo(c2);

    // Two carets overlap if their ordered ranges intersect (touching counts, so duplicate zero-width carets merge).
    private static bool CaretsOverlap(Caret a, Caret b)
    {
        var (asl, asc, ael, aec) = a.Ordered();
        var (bsl, bsc, bel, bec) = b.Ordered();
        // Merge on a true interior overlap (a point strictly inside both, which also covers a zero-width
        // caret inside the other's selection) OR identical ranges (dedup of coincident carets/selections).
        // Selections that merely TOUCH at one endpoint (e.g. adjacent single-char occurrences) do not merge.
        bool interior = ComparePos(asl, asc, bel, bec) < 0 && ComparePos(bsl, bsc, ael, aec) < 0;
        bool identical = ComparePos(asl, asc, bsl, bsc) == 0 && ComparePos(ael, aec, bel, bec) == 0;
        return interior || identical;
    }

    // Dedupe identical carets and merge overlapping ones into a single spanning selection, keeping the
    // primary's identity (the merged caret covering the old primary position stays primary).
    private void MergeCarets()
    {
        if (_secondaryCarets.Count == 0)
            return;

        var all = AllCarets();
        var primary = all[0];
        all.Sort(
            (x, y) =>
            {
                var (xs, xsc, _, _) = x.Ordered();
                var (ys, ysc, _, _) = y.Ordered();
                return ComparePos(xs, xsc, ys, ysc);
            }
        );

        var merged = new List<Caret>();
        foreach (var c in all)
        {
            if (merged.Count > 0 && CaretsOverlap(merged[^1], c))
            {
                var prev = merged[^1];
                var (psl, psc, pel, pec) = prev.Ordered();
                var (csl, csc, cel, cec) = c.Ordered();
                int sl = ComparePos(psl, psc, csl, csc) <= 0 ? psl : csl;
                int sc = ComparePos(psl, psc, csl, csc) <= 0 ? psc : csc;
                int el = ComparePos(pel, pec, cel, cec) >= 0 ? pel : cel;
                int ec = ComparePos(pel, pec, cel, cec) >= 0 ? pec : cec;
                merged[^1] = new Caret
                {
                    AnchorLine = sl,
                    AnchorCol = sc,
                    CaretLine = el,
                    CaretCol = ec,
                    DesiredCol = VisualColumn(_document.GetLine(el), ec),
                };
            }
            else
            {
                merged.Add(c);
            }
        }

        Caret newPrimary = merged.Find(m => CaretContains(m, primary.CaretLine, primary.CaretCol)) ?? merged[^1];
        merged.Remove(newPrimary);
        WritePrimary(newPrimary);
        _secondaryCarets.Clear();
        _secondaryCarets.AddRange(merged);
    }

    private static bool CaretContains(Caret c, int line, int col)
    {
        var (sl, sc, el, ec) = c.Ordered();
        return ComparePos(sl, sc, line, col) <= 0 && ComparePos(line, col, el, ec) <= 0;
    }

    /// <summary>Add a caret on the line above the topmost caret (VS Code Ctrl+Alt+Up). No-op when read-only.</summary>
    public void AddCaretAbove() => AddCaretVertical(down: false);

    /// <summary>Add a caret on the line below the bottommost caret (VS Code Ctrl+Alt+Down). No-op when read-only.</summary>
    public void AddCaretBelow() => AddCaretVertical(down: true);

    private void AddCaretVertical(bool down)
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        var all = AllCarets();
        Caret edge = all[0];
        foreach (var c in all)
        {
            int cmp = ComparePos(c.CaretLine, c.CaretCol, edge.CaretLine, edge.CaretCol);
            if (down ? cmp > 0 : cmp < 0)
                edge = c;
        }
        int targetLine = edge.CaretLine + (down ? 1 : -1);
        if (targetLine < 0 || targetLine >= _document.LineCount)
            return; // no room above/below

        int col = RawIndexFromVisualColumn(_document.GetLine(targetLine), edge.DesiredCol);
        _secondaryCarets.Add(PrimaryCaret()); // demote the current primary; the new caret becomes primary
        _anchorLine = _caretLine = targetLine;
        _anchorCol = _caretCol = col;
        _desiredCol = edge.DesiredCol;
        _hasSelection = false;
        _coalesceBroken = true;
        MergeCarets();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    // Case-sensitive, non-overlapping substring occurrences across the whole document.
    private List<(int Line, int Col)> FindLiteral(string pattern)
    {
        var result = new List<(int, int)>();
        if (pattern.Length == 0 || pattern.Contains('\n'))
            return result;
        for (int line = 0; line < _document.LineCount; line++)
        {
            string s = _document.GetLine(line);
            int from = 0;
            while (from <= s.Length - pattern.Length)
            {
                int idx = s.IndexOf(pattern, from, StringComparison.Ordinal);
                if (idx < 0)
                    break;
                result.Add((line, idx));
                from = idx + pattern.Length;
            }
        }
        return result;
    }

    // The single-line text the multi-cursor occurrence commands match on: the selection, or the word at the
    // primary caret (which it selects as a side effect). Null when there is nothing to match.
    private string? OccurrencePattern()
    {
        if (!_hasSelection)
        {
            var (ws, we) = WordRangeAt(_caretLine, _caretCol);
            if (ws == we)
                return null;
            _anchorLine = _caretLine;
            _anchorCol = ws;
            _caretCol = we;
            _hasSelection = true;
            _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
            return _document.GetLine(_caretLine)[ws..we];
        }
        var (sL, sC, eL, eC) = OrderedSelection();
        if (sL != eL)
            return null; // a multi-line selection isn't a single occurrence pattern
        return _document.GetLine(sL)[sC..eC];
    }

    /// <summary>
    /// VS Code Ctrl+D: with no selection, select the word at the caret; otherwise add a caret selecting the
    /// next occurrence of the selected text (wrapping). No-op when read-only.
    /// </summary>
    public void AddNextOccurrence()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        bool hadSelection = _hasSelection;
        string? pattern = OccurrencePattern();
        if (pattern is null || pattern.Length == 0)
            return;
        if (!hadSelection)
        {
            // First press just selects the word; the caret/selection change is enough.
            _coalesceBroken = true;
            EnsureCaretVisible();
            Invalidate();
            RaiseStateChanged();
            return;
        }

        var occ = FindLiteral(pattern);
        if (occ.Count == 0)
            return;

        var taken = new HashSet<(int, int)>();
        Caret edge = null!;
        foreach (var c in AllCarets())
        {
            var (csl, csc, _, _) = c.Ordered();
            taken.Add((csl, csc));
            if (edge is null || ComparePos(c.CaretLine, c.CaretCol, edge.CaretLine, edge.CaretCol) > 0)
                edge = c;
        }

        (int Line, int Col)? pick = null;
        foreach (var o in occ) // occ is in document order; first one strictly after the bottommost caret
            if (ComparePos(o.Line, o.Col, edge.CaretLine, edge.CaretCol) > 0 && !taken.Contains(o))
            {
                pick = o;
                break;
            }
        if (pick is null)
            foreach (var o in occ) // wrap: first not-yet-taken occurrence
                if (!taken.Contains(o))
                {
                    pick = o;
                    break;
                }
        if (pick is not { } p)
            return; // every occurrence already has a caret

        _secondaryCarets.Add(PrimaryCaret());
        _anchorLine = p.Line;
        _anchorCol = p.Col;
        _caretLine = p.Line;
        _caretCol = p.Col + pattern.Length;
        _hasSelection = true;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _coalesceBroken = true;
        MergeCarets();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>VS Code Ctrl+Shift+L: put a caret on every occurrence of the selection (or word at caret).</summary>
    public void SelectAllOccurrences()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        string? pattern = OccurrencePattern();
        if (pattern is null || pattern.Length == 0)
            return;
        var occ = FindLiteral(pattern);
        if (occ.Count <= 1)
        {
            Invalidate();
            RaiseStateChanged();
            return; // only the current one — leave it selected
        }

        _secondaryCarets.Clear();
        for (int i = 0; i < occ.Count - 1; i++)
            _secondaryCarets.Add(
                new Caret
                {
                    AnchorLine = occ[i].Line,
                    AnchorCol = occ[i].Col,
                    CaretLine = occ[i].Line,
                    CaretCol = occ[i].Col + pattern.Length,
                    DesiredCol = VisualColumn(_document.GetLine(occ[i].Line), occ[i].Col + pattern.Length),
                }
            );
        var last = occ[^1];
        _anchorLine = last.Line;
        _anchorCol = last.Col;
        _caretLine = last.Line;
        _caretCol = last.Col + pattern.Length;
        _hasSelection = true;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _coalesceBroken = true;
        MergeCarets();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    // Apply a per-caret movement to every caret (plain/Shift navigation in multi-cursor mode), then merge.
    private void MoveAllCarets(Func<Caret, (int Line, int Col)> step, bool extend, bool updateDesired = true)
    {
        var all = AllCarets();
        foreach (var c in all)
        {
            var (nl, nc) = step(c);
            c.CaretLine = Math.Clamp(nl, 0, _document.LineCount - 1);
            c.CaretCol = Math.Clamp(nc, 0, _document.GetLine(c.CaretLine).Length);
            if (!extend)
            {
                c.AnchorLine = c.CaretLine;
                c.AnchorCol = c.CaretCol;
            }
            if (updateDesired)
                c.DesiredCol = VisualColumn(_document.GetLine(c.CaretLine), c.CaretCol);
        }
        WritePrimary(all[0]);
        _secondaryCarets.Clear();
        for (int i = 1; i < all.Count; i++)
            _secondaryCarets.Add(all[i]);
        _coalesceBroken = true;
        MergeCarets();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    // Plain navigation keys in multi-cursor mode: move every caret. Returns false for non-nav keys (and any
    // Alt combo) so they fall through to the normal single-caret switch.
    private bool TryHandleMultiCaretNav(int keyCode, bool ctrl, bool shift, bool alt)
    {
        if (alt)
            return false;
        switch (keyCode)
        {
            case 0x25: // Left
                MoveAllCarets(c => ctrl ? PrevWord(c.CaretLine, c.CaretCol) : StepLeft(c.CaretLine, c.CaretCol), shift);
                return true;
            case 0x27: // Right
                MoveAllCarets(c => ctrl ? NextWord(c.CaretLine, c.CaretCol) : StepRight(c.CaretLine, c.CaretCol), shift);
                return true;
            case 0x26 when !ctrl: // Up
                MoveAllCarets(c => VerticalTargetFor(c, -1), shift, updateDesired: false);
                return true;
            case 0x28 when !ctrl: // Down
                MoveAllCarets(c => VerticalTargetFor(c, 1), shift, updateDesired: false);
                return true;
            case 0x21 when !ctrl: // PageUp
                MoveAllCarets(c => VerticalTargetFor(c, -VisibleLineCount()), shift, updateDesired: false);
                return true;
            case 0x22 when !ctrl: // PageDown
                MoveAllCarets(c => VerticalTargetFor(c, VisibleLineCount()), shift, updateDesired: false);
                return true;
            case 0x24: // Home
                MoveAllCarets(c => ctrl ? (0, 0) : (c.CaretLine, FirstNonWsColumn(c.CaretLine)), shift);
                return true;
            case 0x23: // End
                MoveAllCarets(
                    c =>
                        ctrl
                            ? (_document.LineCount - 1, _document.GetLine(_document.LineCount - 1).Length)
                            : (c.CaretLine, _document.GetLine(c.CaretLine).Length),
                    shift
                );
                return true;
            default:
                return false;
        }
    }

    private (int Line, int Col) VerticalTargetFor(Caret c, int deltaLines)
    {
        int target = Math.Clamp(c.CaretLine + deltaLines, 0, _document.LineCount - 1);
        int col = RawIndexFromVisualColumn(_document.GetLine(target), c.DesiredCol);
        return (target, col);
    }

    private int FirstNonWsColumn(int line)
    {
        string s = _document.GetLine(line);
        int i = 0;
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t'))
            i++;
        return i == s.Length ? 0 : i;
    }

    /// <summary>Caret positions (primary first) for tests, as (line, col) of each caret head.</summary>
    internal IReadOnlyList<(int Line, int Col)> DebugCaretPositions()
    {
        var list = new List<(int, int)> { (_caretLine, _caretCol) };
        foreach (var c in _secondaryCarets)
            list.Add((c.CaretLine, c.CaretCol));
        return list;
    }

    // A mouse point as (line, visual column) — the visual column is NOT clamped to the line length, so a box
    // selection can extend a rectangle past the end of short lines. The row->line resolution mirrors
    // PositionFromPoint: rows only match lines one-for-one until a fold, wrap segment, or lens row intervenes.
    private (int Line, int VisCol) VisualPositionFromPoint(int x, int y)
    {
        int row = Math.Clamp((y - _textTop + _scrollY) / Math.Max(1, _lineHeight), 0, Math.Max(0, VisibleRowCount() - 1));
        if (IsLensRow(row))
            row = Math.Min(row + 1, Math.Max(0, VisibleRowCount() - 1)); // a lens row maps to the line it annotates
        float relX = x - _textX + _scrollX;
        int offset = relX <= 0 ? 0 : (int)Math.Round(relX / _charWidth);
        return (RowToLine(row), RowSegBase(row) + offset);
    }

    // Build a caret per line across the visual-column rectangle [anchor, current]. Carets on lines shorter
    // than the rectangle clamp to the line end (a zero-width caret there).
    private void ApplyBoxSelection(int curLine, int curVisCol)
    {
        int minLine = Math.Min(_boxAnchorLine, curLine);
        int maxLine = Math.Max(_boxAnchorLine, curLine);
        int leftVis = Math.Min(_boxAnchorVisCol, curVisCol);
        int rightVis = Math.Max(_boxAnchorVisCol, curVisCol);
        bool caretOnRight = curVisCol >= _boxAnchorVisCol;
        int headVis = caretOnRight ? rightVis : leftVis;
        int tailVis = caretOnRight ? leftVis : rightVis;

        _secondaryCarets.Clear();
        Caret primary = PrimaryCaret();
        for (int L = minLine; L <= maxLine; L++)
        {
            string s = _document.GetLine(L);
            var caret = new Caret
            {
                AnchorLine = L,
                AnchorCol = RawIndexFromVisualColumn(s, tailVis),
                CaretLine = L,
                CaretCol = RawIndexFromVisualColumn(s, headVis),
                DesiredCol = headVis,
            };
            if (L == curLine)
                primary = caret;
            else
                _secondaryCarets.Add(caret);
        }
        WritePrimary(primary);
        _coalesceBroken = true;
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>
    /// The (line, visual column) a box-selection drag maps a point to, addressed as the centre of visual
    /// <paramref name="row"/>, <paramref name="colsAcross"/> visual columns from the text origin (test hook:
    /// the Shift+Alt drag that reaches this needs real key state, so it can't be synthesized headless).
    /// </summary>
    internal (int Line, int VisCol) DebugBoxPositionAtRow(int row, int colsAcross)
    {
        EnsureInputLayout();
        int y = _textTop - _scrollY + row * _lineHeight + _lineHeight / 2;
        int x = _textX - _scrollX + (int)MathF.Round(colsAcross * _charWidth);
        return VisualPositionFromPoint(x, y);
    }

    /// <summary>Run a column (box) selection from an anchor to a point, in visual columns (test hook).</summary>
    internal void DebugBoxSelect(int anchorLine, int anchorVisCol, int line, int visCol)
    {
        EnsureInputLayout();
        _boxAnchorLine = anchorLine;
        _boxAnchorVisCol = anchorVisCol;
        ApplyBoxSelection(line, visCol);
    }
}
