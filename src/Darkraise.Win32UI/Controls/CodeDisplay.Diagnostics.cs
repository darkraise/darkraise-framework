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
    // ── Diagnostics ──

    /// <summary>The current diagnostics, sorted by line then start column.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

    /// <summary>Replace all diagnostics (the LSP-style full-set publish model).</summary>
    public void SetDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        _diagnostics.Clear();
        foreach (var d in diagnostics)
            if (d is not null)
                _diagnostics.Add(d);
        _diagnostics.Sort(
            static (a, b) =>
                a.Line != b.Line ? a.Line.CompareTo(b.Line)
                : a.StartColumn != b.StartColumn ? a.StartColumn.CompareTo(b.StartColumn)
                : a.EndColumn.CompareTo(b.EndColumn) // stable tie-break for equal positions
        );
        DismissHover(); // a re-publish can invalidate a shown diagnostic hover
        Invalidate();
    }

    // Index of the first diagnostic on or after `line` (binary search; _diagnostics is line-sorted).
    private int FirstDiagnosticIndex(int line)
    {
        int lo = 0,
            hi = _diagnostics.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_diagnostics[mid].Line < line)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }

    // A diagnostic [Start, End) covers a column with End treated as EXCLUSIVE, widened to one cell when empty
    // (matching the squiggle which always underlines at least one character).
    private static bool Covers(Diagnostic d, int col) => col >= d.StartColumn && col < Math.Max(d.EndColumn, d.StartColumn + 1);

    /// <summary>Remove all diagnostics.</summary>
    public void ClearDiagnostics()
    {
        if (_diagnostics.Count == 0)
            return;
        _diagnostics.Clear();
        DismissHover();
        Invalidate();
    }

    private Color SeverityColor(DiagnosticSeverity severity)
    {
        var p = Palette;
        return severity switch
        {
            DiagnosticSeverity.Error => p.DiagnosticError,
            DiagnosticSeverity.Warning => p.DiagnosticWarning,
            DiagnosticSeverity.Info => p.DiagnosticInfo,
            _ => p.DiagnosticHint,
        };
    }

    // The most severe diagnostic covering (line, col), or null. Error is most severe (lowest enum value).
    private Diagnostic? DiagnosticAt(int line, int col)
    {
        Diagnostic? best = null;
        for (int i = FirstDiagnosticIndex(line); i < _diagnostics.Count && _diagnostics[i].Line == line; i++)
        {
            var d = _diagnostics[i];
            if (!Covers(d, col))
                continue;
            if (best is null || d.Severity < best.Severity)
                best = d;
        }
        return best;
    }

    private bool TryLineSeverity(int line, out DiagnosticSeverity severity)
    {
        severity = DiagnosticSeverity.Hint;
        bool any = false;
        for (int i = FirstDiagnosticIndex(line); i < _diagnostics.Count && _diagnostics[i].Line == line; i++)
        {
            var d = _diagnostics[i];
            if (!any || d.Severity < severity)
                severity = d.Severity;
            any = true;
        }
        return any;
    }

    // segStart/segEnd bound the raw columns of the wrap segment being painted (the whole line when not wrapped).
    private void PaintDiagnosticSquiggles(IDrawingContext ctx, int line, int y, int segStart, int segEnd)
    {
        string s = _document.GetLine(line);
        int segBase = segStart == 0 ? 0 : VisualColumn(s, segStart);
        float baseY = y + _lineHeight - 2f;
        float right = _textX + _viewTextW;
        for (int i = FirstDiagnosticIndex(line); i < _diagnostics.Count && _diagnostics[i].Line == line; i++)
        {
            var d = _diagnostics[i];
            int sc = Math.Clamp(d.StartColumn, 0, s.Length);
            int ec = Math.Clamp(Math.Max(d.EndColumn, d.StartColumn + 1), sc + 1, Math.Max(sc + 1, s.Length));
            sc = Math.Max(sc, segStart); // restrict to the wrap segment so phase/position stay correct
            ec = Math.Min(ec, segEnd);
            if (ec <= sc)
                continue; // diagnostic doesn't overlap this segment
            int vStart = VisualColumn(s, sc) - segBase;
            int vEnd = VisualColumn(s, ec) - segBase;
            if (vEnd <= vStart)
                vEnd = vStart + 1;
            float x0 = _textX - _scrollX + vStart * _charWidth + InlayShift(line, sc);
            float x1 = _textX - _scrollX + vEnd * _charWidth + InlayShift(line, ec);
            if (x1 < _textX || x0 > right)
                continue; // off-screen
            DrawSquiggle(ctx, Math.Max(x0, _textX), Math.Min(x1, right), baseY, SeverityColor(d.Severity));
        }
    }

    private static void DrawSquiggle(IDrawingContext ctx, float x0, float x1, float baseY, Color color)
    {
        const float period = 4f,
            amp = 2f;
        float x = x0;
        bool up = true;
        while (x < x1)
        {
            float nx = Math.Min(x + period / 2f, x1);
            ctx.DrawLine(x, up ? baseY : baseY - amp, nx, up ? baseY - amp : baseY, color, 1f);
            x = nx;
            up = !up;
        }
    }

    /// <summary>Move the caret to the next diagnostic, wrapping (VS Code F8).</summary>
    public void NextDiagnostic() => GoToDiagnostic(forward: true);

    /// <summary>Move the caret to the previous diagnostic, wrapping (VS Code Shift+F8).</summary>
    public void PreviousDiagnostic() => GoToDiagnostic(forward: false);

    private void GoToDiagnostic(bool forward)
    {
        if (_diagnostics.Count == 0)
            return;
        EnsureInputLayout();
        int n = _document.LineCount;
        Diagnostic? target = null;
        if (forward)
        {
            foreach (var d in _diagnostics) // ascending
            {
                if (d.Line >= n)
                    continue;
                if (d.Line > _caretLine || (d.Line == _caretLine && d.StartColumn > _caretCol))
                {
                    target = d;
                    break;
                }
            }
            target ??= FirstValidDiagnostic();
        }
        else
        {
            for (int i = _diagnostics.Count - 1; i >= 0; i--)
            {
                var d = _diagnostics[i];
                if (d.Line >= n)
                    continue;
                if (d.Line < _caretLine || (d.Line == _caretLine && d.StartColumn < _caretCol))
                {
                    target = d;
                    break;
                }
            }
            target ??= LastValidDiagnostic();
        }
        if (target is null)
            return;
        MoveCaret(target.Line, Math.Clamp(target.StartColumn, 0, _document.GetLine(target.Line).Length), false);
    }

    private Diagnostic? FirstValidDiagnostic()
    {
        foreach (var d in _diagnostics)
            if (d.Line < _document.LineCount)
                return d;
        return null;
    }

    private Diagnostic? LastValidDiagnostic()
    {
        for (int i = _diagnostics.Count - 1; i >= 0; i--)
            if (_diagnostics[i].Line < _document.LineCount)
                return _diagnostics[i];
        return null;
    }

    /// <summary>The most severe diagnostic covering (line, col) (test hook).</summary>
    internal Diagnostic? DebugDiagnosticAt(int line, int col) => DiagnosticAt(line, col);

    // ── Change (diff) gutter ──

    /// <summary>Whether a diff baseline is set (the change gutter is shown).</summary>
    public bool HasBaseline => _baseline is not null;

    /// <summary>The current diff hunks of the document against the baseline.</summary>
    public IReadOnlyList<DiffHunk> DiffHunks
    {
        get
        {
            EnsureDiff();
            return _hunks;
        }
    }

    /// <summary>Set the baseline the change gutter diffs against (e.g. last-saved or committed text).</summary>
    public void SetBaseline(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _baseline = SplitDocumentLines(text);
        _diffDirty = true;
        DismissPeek();
        Invalidate();
    }

    /// <summary>Clear the baseline and hide the change gutter.</summary>
    public void ClearBaseline()
    {
        if (_baseline is null)
            return;
        _baseline = null;
        _hunks.Clear();
        _diffDirty = true;
        DismissPeek();
        Invalidate();
    }

    private static string[] SplitDocumentLines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    private void EnsureDiff()
    {
        if (!_diffDirty)
            return;
        _diffDirty = false;
        _hunks.Clear();
        _deletionLines.Clear();
        if (_baseline is null)
            return;
        _docLineView ??= new DocLineView(_document); // avoids copying all lines into a temp array each recompute
        _hunks.AddRange(LineDiffer.Compute(_baseline, _docLineView));
        int last = Math.Max(0, _document.LineCount - 1);
        foreach (var h in _hunks)
            if (h.CurCount == 0)
                _deletionLines.Add(Math.Min(h.CurStart, last)); // deletions at EOF mark the last line
    }

    // Read-only view of the document's lines, so the differ can index lines without a temp-array copy per recompute.
    private sealed class DocLineView(CodeDocument document) : IReadOnlyList<string>
    {
        public int Count => document.LineCount;
        public string this[int index] => document.GetLine(index);

        public IEnumerator<string> GetEnumerator()
        {
            for (int i = 0; i < document.LineCount; i++)
                yield return document.GetLine(i);
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Change kind of a current line (Added/Modified) or None. Hunks are ordered, non-overlapping by CurStart.
    private ChangeKind ChangeKindAt(int line)
    {
        EnsureDiff();
        int lo = 0,
            hi = _hunks.Count - 1,
            found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_hunks[mid].CurStart <= line)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        if (found >= 0)
        {
            var h = _hunks[found];
            if (h.CurCount > 0 && line < h.CurStart + h.CurCount)
                // within a replacement the extra inserted lines (past the replaced baseline lines) are additions.
                return h.BaseCount > 0 && line < h.CurStart + h.BaseCount ? ChangeKind.Modified : ChangeKind.Added;
        }
        return ChangeKind.None;
    }

    private bool HasDeletionAbove(int line)
    {
        EnsureDiff();
        return _deletionLines.Contains(line);
    }

    private DiffHunk? HunkForLine(int line)
    {
        EnsureDiff();
        foreach (var h in _hunks)
            if (h.CurCount == 0 ? h.CurStart == line : line >= h.CurStart && line < h.CurStart + h.CurCount)
                return h;
        return null;
    }

    private void PaintChangeGutter(IDrawingContext ctx, int line, int y, Rectangle contentArea, SyntaxTheme palette)
    {
        var kind = ChangeKindAt(line);
        if (kind != ChangeKind.None)
            ctx.FillRectangle(
                contentArea.X,
                y,
                3,
                _lineHeight,
                kind == ChangeKind.Added ? palette.DiffAdded : palette.DiffModified
            );
        if (HasDeletionAbove(line))
            ctx.FillRectangle(contentArea.X, Math.Max(y - 1, contentArea.Y), 6, 2, palette.DiffDeleted); // lines removed just above
    }

    /// <summary>Move the caret to the next change, wrapping (VS Code Alt+F5).</summary>
    public void NextChange() => GoToChange(forward: true);

    /// <summary>Move the caret to the previous change, wrapping (VS Code Shift+Alt+F5).</summary>
    public void PreviousChange() => GoToChange(forward: false);

    private void GoToChange(bool forward)
    {
        EnsureDiff();
        if (_hunks.Count == 0)
            return;
        EnsureInputLayout();
        int target = -1;
        if (forward)
        {
            foreach (var h in _hunks)
                if (h.CurStart > _caretLine)
                {
                    target = h.CurStart;
                    break;
                }
            if (target < 0)
                target = _hunks[0].CurStart; // wrap
        }
        else
        {
            for (int i = _hunks.Count - 1; i >= 0; i--)
                if (_hunks[i].CurStart < _caretLine)
                {
                    target = _hunks[i].CurStart;
                    break;
                }
            if (target < 0)
                target = _hunks[^1].CurStart; // wrap
        }
        MoveCaret(Math.Clamp(target, 0, _document.LineCount - 1), 0, false);
    }

    // Toggle the original-text peek for a changed line (shows the baseline lines the hunk replaced/removed).
    private void TogglePeek(int line)
    {
        if (_peekActive && _peekLine == line)
        {
            DismissPeek();
            return;
        }
        var h = HunkForLine(line);
        if (_baseline is null || h is null || h.Value.BaseCount == 0)
        {
            DismissPeek(); // a pure addition has no original text to show
            return;
        }
        _peekActive = true;
        _peekLine = line;
        OpenPopupMotion(_diffPeekMotion); // no-op restart if already visible — e.g. switching to a new line
        Invalidate();
    }

    private void DismissPeek()
    {
        if (!_peekActive)
            return;
        _peekActive = false;
        ClosePopupMotion(_diffPeekMotion); // _peekLine lingers for PaintDiffPeek through the leave fade
        Invalidate();
    }

    private void PaintDiffPeek(IDrawingContext ctx)
    {
        if (_peekLine < 0 || _baseline is null)
            return;
        var hn = HunkForLine(_peekLine);
        if (hn is null || hn.Value.BaseCount == 0)
            return;
        var h = hn.Value;
        int count = Math.Min(h.BaseCount, 8);
        int maxLen = 1;
        for (int i = 0; i < count; i++)
        {
            int bi = h.BaseStart + i;
            if ((uint)bi < (uint)_baseline.Length)
                maxLen = Math.Max(maxLen, _baseline[bi].Length);
        }
        int boxW = Math.Clamp((int)(maxLen * _charWidth) + 16, (int)(_charWidth * 8), 480);
        int boxH = count * _lineHeight + 8;
        int row = LineToRow(_peekLine);
        int py = _textTop - _scrollY + row * _lineHeight + _lineHeight + 2;
        int px = _textX;
        if (py + boxH > _contentRect.Y + _contentRect.Height)
            py = _textTop - _scrollY + row * _lineHeight - boxH - 2;
        ClampPopup(ref px, ref py, ref boxW, boxH);
        uint motionState = ctx.SaveState();
        ApplyPopupMotion(ctx, _diffPeekMotion, px, py);
        PaintPopupChrome(ctx, px, py, boxW, boxH, Tokens.RadiusMd);
        int ty = py + 4;
        for (int i = 0; i < count; i++)
        {
            int bi = h.BaseStart + i;
            string text = (uint)bi < (uint)_baseline.Length ? _baseline[bi] : "";
            ctx.DrawText(text, FontFamily, _fontSize, 0, Tokens.ForegroundMuted, px + 8, ty, boxW - 16, _lineHeight, 0, 1);
            ty += _lineHeight;
        }
        ctx.RestoreState(motionState);
    }

    /// <summary>The diff hunks against the baseline (test hook).</summary>
    internal IReadOnlyList<DiffHunk> DebugHunks()
    {
        EnsureDiff();
        return _hunks;
    }

    /// <summary>The change kind of a current line (test hook).</summary>
    internal ChangeKind DebugChangeKindAt(int line) => ChangeKindAt(line);

    /// <summary>Whether the original-text peek is shown (test hook).</summary>
    internal bool DebugPeekActive => _peekActive;

    /// <summary>The diff-peek popup's Pop motion state (test hook).</summary>
    internal PopupMotion.MotionState DebugDiffPeekMotionState => _diffPeekMotion.State;

    /// <summary>Toggle the original-text peek for a line (test hook for the gutter-click behavior).</summary>
    internal void DebugTogglePeek(int line) => TogglePeek(line);

    /// <summary>Whether removed baseline lines sit just above a current line (test hook).</summary>
    internal bool DebugHasDeletionAbove(int line) => HasDeletionAbove(line);
}
