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
    // ── Selection helpers ──

    private (int Line, int Col) PositionFromPoint(int x, int y)
    {
        int row = Math.Clamp((y - _textTop + _scrollY) / Math.Max(1, _lineHeight), 0, Math.Max(0, VisibleRowCount() - 1));
        if (IsLensRow(row))
            row = Math.Min(row + 1, Math.Max(0, VisibleRowCount() - 1)); // a lens row maps to the line it annotates
        int line = RowToLine(row);
        int segBase = RowSegBase(row);
        float relX = x - _textX + _scrollX;
        int offset = relX <= 0 ? 0 : (int)Math.Round(relX / _charWidth);
        int col = RawIndexFromVisualColumn(_document.GetLine(line), segBase + offset);
        if (_inlayProviders.Count > 0 && InlayShift(line, col) > 0f)
        {
            // relX includes the inlay-hint pixels; subtract the shift at this estimate and refine once.
            float adj = relX - InlayShift(line, col);
            offset = adj <= 0 ? 0 : (int)Math.Round(adj / _charWidth);
            col = RawIndexFromVisualColumn(_document.GetLine(line), segBase + offset);
        }
        col = Math.Clamp(col, RowStart(row), RowEnd(row));
        return (line, col);
    }

    private void ExtendSelectionTo(int x, int y)
    {
        var (line, col) = PositionFromPoint(x, y);
        if (_wordAnchorStart >= 0)
        {
            // Word/line drag: keep the original word/line fully selected as the pivot.
            int pivotLine = _anchorLine; // anchor line is set when the word/line was selected
            if (line < pivotLine || (line == pivotLine && col < _wordAnchorStart))
            {
                _anchorLine = pivotLine;
                _anchorCol = _wordAnchorEnd;
                _caretLine = line;
                _caretCol = col;
            }
            else
            {
                _anchorLine = pivotLine;
                _anchorCol = _wordAnchorStart;
                _caretLine = line;
                _caretCol = col;
            }
        }
        else
        {
            _caretLine = line;
            _caretCol = col;
        }
        _hasSelection = _caretLine != _anchorLine || _caretCol != _anchorCol;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>The character span of the word containing (or ending at) <paramref name="col"/>, or an
    /// empty span when the position is not on a word. Pure — no selection/caret side effects.</summary>
    private (int Start, int End) WordRangeAt(int line, int col)
    {
        string s = _document.GetLine(line);
        int start = col;
        int end = col;
        if (s.Length > 0)
        {
            int probe = Math.Min(col, s.Length - 1);
            if (col < s.Length && IsWordChar(s[probe]))
            {
                start = col;
                while (start > 0 && IsWordChar(s[start - 1]))
                    start--;
                end = col;
                while (end < s.Length && IsWordChar(s[end]))
                    end++;
            }
            else if (col > 0 && IsWordChar(s[col - 1]))
            {
                end = col;
                start = col;
                while (start > 0 && IsWordChar(s[start - 1]))
                    start--;
            }
        }
        return (start, end);
    }

    private void SelectWordAt(int line, int col)
    {
        var (start, end) = WordRangeAt(line, col);
        _anchorLine = line;
        _anchorCol = start;
        _caretLine = line;
        _caretCol = end;
        _hasSelection = start != end;
        _wordAnchorStart = start;
        _wordAnchorEnd = end;
        _desiredCol = VisualColumn(_document.GetLine(line), end);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private void SelectLineAt(int line)
    {
        int len = _document.GetLine(line).Length;
        _anchorLine = line;
        _anchorCol = 0;
        _caretLine = line;
        _caretCol = len;
        _hasSelection = true;
        _wordAnchorStart = 0;
        _wordAnchorEnd = len;
        _desiredCol = VisualColumn(_document.GetLine(line), len);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private (int sL, int sC, int eL, int eC) OrderedSelection()
    {
        if (_anchorLine < _caretLine || (_anchorLine == _caretLine && _anchorCol <= _caretCol))
            return (_anchorLine, _anchorCol, _caretLine, _caretCol);
        return (_caretLine, _caretCol, _anchorLine, _anchorCol);
    }

    /// <summary>Select the entire document.</summary>
    public void SelectAll()
    {
        int last = _document.LineCount - 1;
        _anchorLine = 0;
        _anchorCol = 0;
        _caretLine = last;
        _caretCol = _document.GetLine(last).Length;
        _hasSelection = _caretLine > 0 || _caretCol > 0;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Select the range from an anchor to a caret, as 0-based lines and columns clamped to the text.
    /// Equal positions place the caret and select nothing. Secondary carets are dropped, the caret is
    /// scrolled into view and StateChanged is raised once.</summary>
    public void Select(int anchorLine, int anchorColumn, int caretLine, int caretColumn)
    {
        int last = _document.LineCount - 1;
        _anchorLine = Math.Clamp(anchorLine, 0, last);
        _anchorCol = Math.Clamp(anchorColumn, 0, _document.GetLine(_anchorLine).Length);
        _caretLine = Math.Clamp(caretLine, 0, last);
        _caretCol = Math.Clamp(caretColumn, 0, _document.GetLine(_caretLine).Length);
        _hasSelection = _caretLine != _anchorLine || _caretCol != _anchorCol;
        _secondaryCarets.Clear();
        _coalesceBroken = true;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private string ExtractSelection()
    {
        var (sL, sC, eL, eC) = OrderedSelection();
        return _document.GetTextRange(sL, sC, eL, eC);
    }

    // ── Copy ──

    private void CopyAll()
    {
        _copied = ClipboardSet(_document.Text); // no "Copied!" confirmation when the write never landed
        Invalidate();
    }

    private bool CopySelectionOrAll() => ClipboardSet(_hasSelection ? ExtractSelection() : _document.Text);

    // ── Capture ──

    private bool _holdsMouseCapture;

    /// <summary>Whether this editor has taken mouse capture and not yet released it (test hook).</summary>
    internal bool HoldsMouseCaptureForTest => _holdsMouseCapture;

    /// <summary>Whether a press has started a text or column selection drag (test hook).</summary>
    internal bool SelectionDragActiveForTest => _selecting || _boxSelecting;

    private void BeginMouseCapture()
    {
        _holdsMouseCapture = true;
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
        else
            NativeMethods.SetCapture(Handle);
    }

    private void EndMouseCapture()
    {
        _holdsMouseCapture = false;
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        else
            NativeMethods.ReleaseCapture();
    }

    // ── Lifecycle ──

    // ════════════════════════════════════════════════════════════════════════════════════════════════
    // Code intelligence: quick fixes (lightbulb / Ctrl+.), snippets (tab stops), rename (F2), inlay hints,
    // code lens. Each follows the existing provider model (a registered list queried with a context object)
    // and reuses the grouped-edit pipeline (BeginEditGroup / ApplyGroupedEdit / EndEditGroup) so a multi-
    // location change is one undo unit. All of it is inert until a provider is registered or a session starts,
    // so the single-caret viewer path — and the existing test suite — is unaffected.
    // ════════════════════════════════════════════════════════════════════════════════════════════════
}
