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
    // ── Insert-line / transpose ──

    /// <summary>Open a new (auto-indented) line below the caret's line and move there (VS Code Ctrl+Enter).</summary>
    public void InsertLineBelow()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        _secondaryCarets.Clear();
        string cur = _document.GetLine(_caretLine);
        string indent = cur[..LeadingWhitespace(cur)];
        ApplyEdit(_caretLine, cur.Length, _caretLine, cur.Length, "\n" + indent, EditKind.Other);
    }

    /// <summary>Open a new (auto-indented) line above the caret's line and move there (VS Code Ctrl+Shift+Enter).</summary>
    public void InsertLineAbove()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        _secondaryCarets.Clear();
        int line = _caretLine;
        string indent = _document.GetLine(line)[..LeadingWhitespace(_document.GetLine(line))];
        _deferStateChanged = true;
        try
        {
            ApplyEdit(line, 0, line, 0, indent + "\n", EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        MoveCaret(line, indent.Length, false); // sit on the newly opened line, not the pushed-down original
    }

    /// <summary>Swap the two characters on either side of the caret (VS Code Ctrl+T). No-op with a selection.</summary>
    public void TransposeChars()
    {
        if (ReadOnly || _hasSelection)
            return;
        EnsureInputLayout();
        _secondaryCarets.Clear();
        string s = _document.GetLine(_caretLine);
        if (s.Length < 2 || _caretCol == 0)
            return;
        int left = _caretCol >= s.Length ? s.Length - 2 : _caretCol - 1;
        int right = left + 1;
        _deferStateChanged = true;
        try
        {
            ApplyEdit(_caretLine, left, _caretLine, right + 1, $"{s[right]}{s[left]}", EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        MoveCaret(_caretLine, Math.Min(right + 1, _document.GetLine(_caretLine).Length), false);
    }

    // ── Editing commands (transform / sort / join / trim) ──

    /// <summary>Letter-casing modes for <see cref="TransformCase"/>.</summary>
    public enum LetterCase
    {
        /// <summary>UPPERCASE the affected text.</summary>
        Upper,

        /// <summary>lowercase the affected text.</summary>
        Lower,

        /// <summary>Capitalise The First Letter Of Each Word.</summary>
        Title,
    }

    /// <summary>
    /// Change the letter casing of the selection — or, when nothing is selected, the word under the caret.
    /// One undoable edit; the affected range stays selected. No-op when read-only, when the caret is not on
    /// a word, or when the text is already in the requested casing.
    /// </summary>
    public void TransformCase(LetterCase casing)
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();

        int sL,
            sC,
            eL,
            eC;
        if (_hasSelection)
        {
            (sL, sC, eL, eC) = OrderedSelection();
        }
        else
        {
            var (ws, we) = WordRangeAt(_caretLine, _caretCol);
            if (ws == we)
                return;
            (sL, sC, eL, eC) = (_caretLine, ws, _caretLine, we);
        }

        string original = _document.GetTextRange(sL, sC, eL, eC);
        string transformed = casing switch
        {
            LetterCase.Upper => original.ToUpperInvariant(),
            LetterCase.Lower => original.ToLowerInvariant(),
            _ => ToTitleCase(original),
        };
        if (transformed == original)
            return;

        _coalesceBroken = true;
        _deferStateChanged = true;
        try
        {
            ApplyEdit(sL, sC, eL, eC, transformed, EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        // The transform preserves length and newlines, so the original range still bounds the new text.
        _anchorLine = sL;
        _anchorCol = sC;
        _caretLine = eL;
        _caretCol = eC;
        _hasSelection = sL != eL || sC != eC;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private static string ToTitleCase(string s)
    {
        var chars = s.ToCharArray();
        bool inWord = false;
        for (int i = 0; i < chars.Length; i++)
        {
            if (char.IsLetterOrDigit(chars[i]))
            {
                chars[i] = inWord ? char.ToLowerInvariant(chars[i]) : char.ToUpperInvariant(chars[i]);
                inWord = true;
            }
            else
            {
                inWord = false;
            }
        }
        return new string(chars);
    }

    /// <summary>
    /// Join the selected lines into one — or the caret's line with the line below when nothing is selected —
    /// collapsing the whitespace between them to a single space. One undoable edit. No-op when read-only or
    /// when there is no following line to join.
    /// </summary>
    public void JoinLines()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();

        int sL,
            lastLine;
        if (_hasSelection)
        {
            var (a, _, b, _) = OrderedSelection();
            sL = a;
            lastLine = BlockEndLine(a, b);
            if (lastLine == sL)
                lastLine = Math.Min(sL + 1, _document.LineCount - 1); // a single-line selection still joins the next line
        }
        else
        {
            sL = _caretLine;
            lastLine = Math.Min(_caretLine + 1, _document.LineCount - 1);
        }
        if (lastLine <= sL)
            return; // already the last line — nothing below to join

        var sb = new StringBuilder(_document.GetLine(sL).TrimEnd());
        for (int i = sL + 1; i <= lastLine; i++)
        {
            string next = _document.GetLine(i).TrimStart();
            if (sb.Length > 0 && next.Length > 0)
                sb.Append(' ');
            sb.Append(next);
        }
        int caretCol = _document.GetLine(sL).TrimEnd().Length; // caret lands at the first join boundary

        _coalesceBroken = true;
        _deferStateChanged = true;
        try
        {
            ApplyEdit(sL, 0, lastLine, _document.GetLine(lastLine).Length, sb.ToString(), EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        MoveCaret(sL, Math.Min(caretCol, _document.GetLine(sL).Length), false);
    }

    /// <summary>
    /// Remove trailing spaces and tabs from every line, as a single undoable edit. The caret stays on its
    /// line (clamped to the trimmed length). No-op when read-only or when there is nothing to trim.
    /// </summary>
    public void TrimTrailingWhitespace()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();

        int n = _document.LineCount;
        var sb = new StringBuilder();
        bool changed = false;
        for (int i = 0; i < n; i++)
        {
            string line = _document.GetLine(i);
            string trimmed = line.TrimEnd(' ', '\t');
            if (trimmed.Length != line.Length)
                changed = true;
            sb.Append(trimmed);
            if (i < n - 1)
                sb.Append('\n');
        }
        if (!changed)
            return;

        int caretLine = _caretLine,
            caretCol = _caretCol;
        int last = n - 1;
        _coalesceBroken = true;
        _deferStateChanged = true;
        try
        {
            ApplyEdit(0, 0, last, _document.GetLine(last).Length, sb.ToString(), EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        MoveCaret(
            caretLine,
            Math.Min(caretCol, _document.GetLine(Math.Clamp(caretLine, 0, _document.LineCount - 1)).Length),
            false
        );
    }

    /// <summary>
    /// Move the caret to line <paramref name="lineNumber"/> (1-based; clamped to the document), at the first
    /// non-whitespace character, clear any selection, and centre the line in the viewport. Allowed while
    /// read-only (navigation only).
    /// </summary>
    public void GoToLine(int lineNumber)
    {
        EnsureInputLayout();
        int line = Math.Clamp(lineNumber - 1, 0, _document.LineCount - 1);
        string s = _document.GetLine(line);
        int col = LeadingWhitespace(s);
        if (col >= s.Length)
            col = 0; // a blank / whitespace-only line — sit at column 0
        _coalesceBroken = true;
        MoveCaret(line, col, false);

        // Centre the target line in the viewport when there is room to scroll.
        if (_viewTextH > 0 && _lineHeight > 0)
        {
            int maxY = Math.Max(0, _document.LineCount * _lineHeight - _viewTextH);
            _vScroller.SnapTo(Math.Clamp(line * _lineHeight - (_viewTextH - _lineHeight) / 2, 0, maxY));
            Invalidate();
        }
    }
}
