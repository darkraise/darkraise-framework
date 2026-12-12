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
    // ── Search / replace ──

    /// <summary>The number of matches for the active search query (0 when none / no query).</summary>
    public int MatchCount => _matches.Count;

    /// <summary>The 0-based index of the active match, or -1 when there is none.</summary>
    public int CurrentMatchIndex => _currentMatch;

    /// <summary>The active search query (empty when search is cleared).</summary>
    public string SearchQuery => _searchQuery;

    /// <summary>
    /// Search the document for <paramref name="query"/>, highlight every match, and select the first
    /// match at or after the caret. An empty query clears the search. Matches never span a newline; an
    /// invalid regex yields no matches.
    /// </summary>
    public void Find(string query, bool caseSensitive = false, bool wholeWord = false, bool regex = false)
    {
        _searchQuery = query ?? "";
        _searchCaseSensitive = caseSensitive;
        _searchWholeWord = wholeWord;
        _searchRegex = regex;

        if (_searchQuery.Length == 0)
        {
            ClearSearch();
            return;
        }

        EnsureInputLayout();
        SearchWholeDocument();
        if (_matches.Count > 0)
        {
            _currentMatch = MatchIndexAtOrAfter(_caretLine, _caretCol);
            SelectMatch(_currentMatch);
        }
        else
        {
            _currentMatch = -1;
            Invalidate();
            RaiseStateChanged();
        }
    }

    /// <summary>Select the next match after the current one, wrapping around.</summary>
    public void FindNext() => StepMatch(+1);

    /// <summary>Select the previous match before the current one, wrapping around.</summary>
    public void FindPrevious() => StepMatch(-1);

    /// <summary>Clear the active search: drop the query, matches, and highlights.</summary>
    public void ClearSearch()
    {
        _searchQuery = "";
        if (_matches.Count == 0 && _currentMatch < 0)
            return;
        _matches.Clear();
        _currentMatch = -1;
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>
    /// Replace the active match with <paramref name="replacement"/> (literal text), then advance to the
    /// next match. No-op when read-only or when there is no active match.
    /// </summary>
    public void Replace(string replacement)
    {
        if (ReadOnly || _currentMatch < 0 || _currentMatch >= _matches.Count)
            return;
        EnsureInputLayout();
        var m = _matches[_currentMatch];
        _deferStateChanged = true;
        try
        {
            ApplyEdit(m.Line, m.Col, m.Line, m.Col + m.Length, replacement ?? "", EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        // The edit recomputed matches (via OnDocumentChanged). Move to the next match at/after the caret,
        // which sits just past the inserted replacement — so a replacement that itself matches is skipped.
        if (_matches.Count > 0)
        {
            _currentMatch = MatchIndexAtOrAfter(_caretLine, _caretCol);
            SelectMatch(_currentMatch);
        }
        else
        {
            _currentMatch = -1;
            Invalidate();
            RaiseStateChanged();
        }
    }

    /// <summary>
    /// Replace every match with <paramref name="replacement"/> as a single undoable edit. Returns the
    /// number of matches replaced. No-op (returns 0) when read-only or when there are no matches.
    /// </summary>
    public int ReplaceAll(string replacement)
    {
        if (ReadOnly || _matches.Count == 0)
            return 0;
        EnsureInputLayout();
        replacement ??= "";
        int count = _matches.Count;

        // Rebuild the whole document with every match replaced, then apply it as one edit so the entire
        // operation is a single undo unit. _matches is sorted by (line, col).
        var sb = new StringBuilder();
        int mi = 0;
        int lineCount = _document.LineCount;
        for (int line = 0; line < lineCount; line++)
        {
            string text = _document.GetLine(line);
            int pos = 0;
            while (mi < _matches.Count && _matches[mi].Line == line)
            {
                var m = _matches[mi];
                sb.Append(text, pos, m.Col - pos);
                sb.Append(replacement);
                pos = m.Col + m.Length;
                mi++;
            }
            sb.Append(text, pos, text.Length - pos);
            if (line < lineCount - 1)
                sb.Append('\n');
        }

        int lastLine = lineCount - 1;
        _coalesceBroken = true;
        _deferStateChanged = true;
        try
        {
            ApplyEdit(0, 0, lastLine, _document.GetLine(lastLine).Length, sb.ToString(), EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }

        _currentMatch = _matches.Count > 0 ? 0 : -1;
        if (_currentMatch >= 0)
            SelectMatch(_currentMatch);
        else
        {
            Invalidate();
            RaiseStateChanged();
        }
        return count;
    }

    internal IReadOnlyList<(int Line, int Col, int Length)> MatchesForTest => _matches;

    private void SearchWholeDocument()
    {
        _searchPattern = null;
        if (_searchRegex)
            try
            {
                _searchPattern = new Regex(_searchQuery, _searchCaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
            }
            catch (ArgumentException) { }

        _matches.Clear();
        _matchChanges.Clear();
        _matchChanges.Add(new TextChange(0, _document.LineCount, _document.LineCount, false));
        RecomputeMatches();
    }

    // Applies _matchChanges: drops the matches of the lines each change replaced, moves the ones below it, then searches
    // the lines the changes left behind, once each.
    private void RecomputeMatches()
    {
        using var pass = PassTimingsForTest?.Measure("SearchMatches");
        if (_searchQuery.Length == 0)
        {
            _matchChanges.Clear();
            _matches.Clear();
            _currentMatch = -1;
            return;
        }

        List<(int Start, int End)> edited = [];
        foreach (var change in _matchChanges)
        {
            int oldEnd = change.StartLine + change.OldLineCount;
            int delta = change.NewLineCount - change.OldLineCount;
            int from = FirstMatchInLine(change.StartLine);
            _matches.RemoveRange(from, FirstMatchInLine(oldEnd) - from);
            if (delta != 0)
                for (int i = from; i < _matches.Count; i++)
                    _matches[i] = _matches[i] with { Line = _matches[i].Line + delta };
            AddEditedLines(edited, change.StartLine, oldEnd, delta);
        }
        _matchChanges.Clear();

        List<(int Line, int Col, int Length)> found = [];
        foreach (var (start, end) in edited)
        {
            found.Clear();
            PassTimingsForTest?.Visited("SearchMatches", end - start);
            for (int line = start; line < end; line++)
                FindInLine(line, found);
            _matches.InsertRange(FirstMatchInLine(start), found);
        }

        // Re-anchor the active match to the caret when the old index is no longer valid (an edit may
        // have removed matches), rather than clamping to the tail — keeps the highlight near the caret.
        if (_matches.Count == 0)
            _currentMatch = -1;
        else if (_currentMatch < 0 || _currentMatch >= _matches.Count)
            _currentMatch = MatchIndexAtOrAfter(_caretLine, _caretCol);
    }

    // Adds the lines a change left behind to the sorted, disjoint ranges of the changes before it, all in the
    // coordinates of the document after the change. Ranges it overlaps or touches become one with it.
    private static void AddEditedLines(List<(int Start, int End)> edited, int start, int oldEnd, int delta)
    {
        int first = 0;
        while (first < edited.Count && edited[first].End < start)
            first++;
        int next = first;
        for (; next < edited.Count && edited[next].Start <= oldEnd; next++)
        {
            start = Math.Min(start, edited[next].Start);
            oldEnd = Math.Max(oldEnd, edited[next].End);
        }
        edited.RemoveRange(first, next - first);
        for (int i = first; i < edited.Count; i++)
            edited[i] = (edited[i].Start + delta, edited[i].End + delta);
        edited.Insert(first, (start, oldEnd + delta));
    }

    private void FindInLine(int line, List<(int Line, int Col, int Length)> found)
    {
        string text = _document.GetLine(line);
        if (_searchRegex)
        {
            if (_searchPattern is null)
                return;
            foreach (Match m in _searchPattern.Matches(text))
                if (m.Length > 0) // skip zero-width matches (avoids overlap / non-advance)
                    found.Add((line, m.Index, m.Length));
            return;
        }

        var comparison = _searchCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int qlen = _searchQuery.Length;
        int from = 0;
        while (from <= text.Length - qlen)
        {
            int idx = text.IndexOf(_searchQuery, from, comparison);
            if (idx < 0)
                break;
            if (!_searchWholeWord || IsWholeWord(text, idx, qlen))
                found.Add((line, idx, qlen));
            from = idx + qlen;
        }
    }

    private static bool IsWholeWord(string text, int start, int length)
    {
        bool leftOk = start == 0 || !IsWordChar(text[start - 1]);
        int end = start + length;
        bool rightOk = end >= text.Length || !IsWordChar(text[end]);
        return leftOk && rightOk;
    }

    private int MatchIndexAtOrAfter(int line, int col)
    {
        for (int i = 0; i < _matches.Count; i++)
        {
            var m = _matches[i];
            if (m.Line > line || (m.Line == line && m.Col >= col))
                return i;
        }
        return 0; // wrap to the first match
    }

    private void StepMatch(int direction)
    {
        if (_matches.Count == 0)
            return;
        EnsureInputLayout();
        if (_currentMatch < 0)
            _currentMatch = direction > 0 ? 0 : _matches.Count - 1;
        else
            _currentMatch = (_currentMatch + direction + _matches.Count) % _matches.Count;
        SelectMatch(_currentMatch);
    }

    private void SelectMatch(int index)
    {
        if (index < 0 || index >= _matches.Count)
            return;
        var m = _matches[index];
        _currentMatch = index;
        _anchorLine = m.Line;
        _anchorCol = m.Col;
        _caretLine = m.Line;
        _caretCol = m.Col + m.Length;
        _hasSelection = m.Length > 0;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _coalesceBroken = true;
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private void TypeChar(char c)
    {
        if (AutoCloseBrackets && TryAutoClose(c))
            return;
        var (sL, sC, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        ApplyEdit(sL, sC, eL, eC, c.ToString(), EditKind.Typing);
    }

    // Bracket / quote pairs for auto-close.
    private static readonly (char Open, char Close)[] Pairs =
    [
        ('(', ')'),
        ('[', ']'),
        ('{', '}'),
        ('"', '"'),
        ('\'', '\''),
        ('`', '`'),
    ];

    private static bool IsBracketChar(char c) => c is '(' or ')' or '[' or ']' or '{' or '}';

    private static bool IsAutoPair(char open, char close)
    {
        foreach (var (o, c) in Pairs)
            if (o == open && c == close)
                return true;
        return false;
    }

    /// <summary>Handle a typed bracket/quote: wrap a selection, insert a pair, or type over. Returns true if handled.</summary>
    private bool TryAutoClose(char c)
    {
        // A selection plus an opener wraps the selection.
        if (_hasSelection)
        {
            foreach (var (open, close) in Pairs)
                if (c == open)
                {
                    WrapSelection(open, close);
                    return true;
                }
            return false;
        }

        string line = _document.GetLine(_caretLine);
        char next = _caretCol < line.Length ? line[_caretCol] : '\0';
        char prev = _caretCol > 0 ? line[_caretCol - 1] : '\0';

        // Type over a closer / quote that already sits just after the caret.
        foreach (var (_, close) in Pairs)
            if (c == close && next == close)
            {
                MoveCaret(_caretLine, _caretCol + 1, false);
                return true;
            }

        // Auto-dedent: typing a closing bracket on an otherwise-blank line re-aligns the line to the
        // indentation of the line that holds the matching opener. (Guard on the WHOLE line being
        // whitespace, not just up to the caret — at column 0 the prefix check is vacuously true.)
        if (c is ')' or ']' or '}' && IsLeadingWhitespaceOnly(line, line.Length) && TryDedentClosing(c))
            return true;

        foreach (var (open, close) in Pairs)
        {
            if (c != open)
                continue;
            if (open != close)
            {
                // Bracket: auto-close unless it would glue onto a following identifier.
                if (next == '\0' || !IsWordChar(next))
                {
                    InsertPair(open, close);
                    return true;
                }
                return false;
            }
            // Quote: only auto-close when starting a string (not inside or adjacent to a word/quote).
            if (!IsWordChar(prev) && !IsWordChar(next) && prev != open)
            {
                InsertPair(open, close);
                return true;
            }
            return false;
        }
        return false;
    }

    private void InsertPair(char open, char close)
    {
        _deferStateChanged = true;
        try
        {
            ApplyEdit(_caretLine, _caretCol, _caretLine, _caretCol, $"{open}{close}", EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        MoveCaret(_caretLine, _caretCol - 1, false); // place the caret between the pair
    }

    private void WrapSelection(char open, char close)
    {
        var (sL, sC, eL, eC) = OrderedSelection();
        string inner = ExtractSelection();
        _deferStateChanged = true;
        (int Line, int Col) after;
        try
        {
            after = ApplyEdit(sL, sC, eL, eC, open + inner + close, EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        // Re-select the wrapped text (between the inserted brackets).
        _anchorLine = sL;
        _anchorCol = sC + 1;
        _caretLine = after.Line;
        _caretCol = after.Col - 1;
        _hasSelection = inner.Length > 0;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private static bool IsLeadingWhitespaceOnly(string line, int upTo)
    {
        int end = Math.Min(upTo, line.Length);
        for (int i = 0; i < end; i++)
            if (line[i] != ' ' && line[i] != '\t')
                return false;
        return true;
    }

    /// <summary>
    /// Re-indent the current line (whose leading whitespace ends at the caret) so the closer
    /// <paramref name="closer"/> aligns with its matching opener's line, then insert the closer — as one
    /// edit. Returns false (and inserts nothing) when no opener is found or the indent already matches.
    /// </summary>
    private bool TryDedentClosing(char closer)
    {
        EnsureTokens(); // the backward scan is token-aware (skips brackets in strings/comments)
        // Treat the caret as the (not-yet-typed) closer position and scan back for its opener.
        if (!MatchBracket((_caretLine, _caretCol), closer, out var openPos))
            return false;
        string openerLine = _document.GetLine(openPos.Line);
        string targetIndent = openerLine[..LeadingWhitespace(openerLine)];
        string curLine = _document.GetLine(_caretLine);
        // Compare visual columns so the check is correct under mixed tabs/spaces.
        if (VisualColumn(targetIndent, targetIndent.Length) == VisualColumn(curLine, _caretCol))
            return false; // already aligned — fall through to a plain insert

        _deferStateChanged = true;
        try
        {
            ApplyEdit(_caretLine, 0, _caretLine, _caretCol, targetIndent + closer, EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        MoveCaret(_caretLine, targetIndent.Length + 1, false); // just after the closer
        return true;
    }

    /// <summary>Move the caret to just past the bracket matching the one adjacent to the caret.</summary>
    public void JumpToMatchingBracket()
    {
        EnsureInputLayout();
        if (TryGetBracketMatch(out _, out var b))
            MoveCaret(b.Line, b.Col + 1, false);
    }

    /// <summary>Extend the selection from the caret to just past the matching bracket.</summary>
    public void SelectToMatchingBracket()
    {
        EnsureInputLayout();
        if (!TryGetBracketMatch(out _, out var b))
            return;
        _anchorLine = _caretLine;
        _anchorCol = _caretCol;
        MoveCaret(b.Line, b.Col + 1, extend: true);
    }

    private void InsertText(string text, EditKind kind = EditKind.Other)
    {
        if (ReadOnly || string.IsNullOrEmpty(text))
            return;
        var (sL, sC, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        ApplyEdit(sL, sC, eL, eC, text, kind);
    }

    private void InsertNewLine()
    {
        if (HasMultipleCarets)
        {
            InsertAtAllCarets("\n"); // multi-caret newline (no smart-indent in multi mode)
            return;
        }
        // Auto-indent: carry the leading whitespace of the line where the break lands (the selection's
        // start line, or the caret line) onto the new line, trimmed to that position's column.
        var (sL, sC, _, _) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, 0, 0);
        string cur = _document.GetLine(sL);
        int ws = 0;
        while (ws < cur.Length && (cur[ws] == ' ' || cur[ws] == '\t'))
            ws++;
        string baseIndent = cur[..Math.Min(ws, sC)];

        // Smart indent: opening a block (caret right after a bracket) adds one indent level; pressing
        // Enter between a matched pair (e.g. {|}) splits it across three lines with the caret indented.
        char before = sC > 0 ? cur[sC - 1] : '\0';
        char after = sC < cur.Length ? cur[sC] : '\0';
        bool opener = before is '(' or '[' or '{';
        if (opener)
        {
            string unit = IndentWithSpaces ? new string(' ', _tabSize) : "\t";
            bool matched =
                !_hasSelection
                && ((before == '(' && after == ')') || (before == '[' && after == ']') || (before == '{' && after == '}'));
            if (matched)
            {
                _deferStateChanged = true;
                try
                {
                    InsertText("\n" + baseIndent + unit + "\n" + baseIndent);
                }
                finally
                {
                    _deferStateChanged = false;
                }
                MoveCaret(sL + 1, (baseIndent + unit).Length, false); // land on the indented middle line
                return;
            }
            InsertText("\n" + baseIndent + unit);
            return;
        }

        InsertText("\n" + baseIndent);
    }

    private void DeleteSelectionOrChar(bool forward)
    {
        if (ReadOnly)
            return;
        if (HasMultipleCarets)
        {
            DeleteAtAllCarets(forward);
            return;
        }
        if (_hasSelection)
        {
            var (sL, sC, eL, eC) = OrderedSelection();
            ApplyEdit(sL, sC, eL, eC, "", forward ? EditKind.DeleteForward : EditKind.DeleteBack);
            return;
        }
        if (forward)
        {
            var (eL, eC) = StepRight(_caretLine, _caretCol);
            if (eL == _caretLine && eC == _caretCol)
                return; // caret at end of document
            ApplyEdit(_caretLine, _caretCol, eL, eC, "", EditKind.DeleteForward);
        }
        else
        {
            // Backspace inside an empty auto-pair removes both characters.
            string line = _document.GetLine(_caretLine);
            if (AutoCloseBrackets && _caretCol > 0 && _caretCol < line.Length && IsAutoPair(line[_caretCol - 1], line[_caretCol]))
            {
                ApplyEdit(_caretLine, _caretCol - 1, _caretLine, _caretCol + 1, "", EditKind.Other);
                return;
            }
            var (sL, sC) = StepLeft(_caretLine, _caretCol);
            if (sL == _caretLine && sC == _caretCol)
                return; // caret at start of document
            ApplyEdit(sL, sC, _caretLine, _caretCol, "", EditKind.DeleteBack);
        }
    }

    /// <summary>
    /// Delete from the caret to the previous (or next) word boundary as one edit — Ctrl+Backspace /
    /// Ctrl+Delete. A selection deletes as normal. No-op when read-only or already at the document edge.
    /// </summary>
    private void DeleteWord(bool forward)
    {
        if (ReadOnly)
            return;
        if (_hasSelection)
        {
            DeleteSelectionOrChar(forward);
            return;
        }
        if (forward)
        {
            var (eL, eC) = NextWord(_caretLine, _caretCol);
            if (eL == _caretLine && eC == _caretCol)
                return; // already at the end of the document
            ApplyEdit(_caretLine, _caretCol, eL, eC, "", EditKind.Other);
        }
        else
        {
            var (sL, sC) = PrevWord(_caretLine, _caretCol);
            if (sL == _caretLine && sC == _caretCol)
                return; // already at the start of the document
            ApplyEdit(sL, sC, _caretLine, _caretCol, "", EditKind.Other);
        }
    }

    private string IndentUnit(int visualCol) => IndentWithSpaces ? new string(' ', _tabSize - visualCol % _tabSize) : "\t";

    private void InsertIndentAtCaret()
    {
        if (_hasSelection)
        {
            var (sL, sC, _, _) = OrderedSelection();
            int vc = VisualColumn(_document.GetLine(sL), sC);
            InsertText(IndentUnit(vc));
        }
        else
        {
            int vc = VisualColumn(_document.GetLine(_caretLine), _caretCol);
            InsertText(IndentUnit(vc));
        }
    }

    private int BlockEndLine(int sL, int eL) => eL > sL && OrderedSelection().eC == 0 ? eL - 1 : eL;

    private void ReindentBlock(bool indent)
    {
        var (sL, sC, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        int lastLine = BlockEndLine(sL, eL);
        string unit = IndentWithSpaces ? new string(' ', _tabSize) : "\t";

        var sb = new StringBuilder();
        bool changed = false;
        for (int i = sL; i <= lastLine; i++)
        {
            string line = _document.GetLine(i);
            string before = line;
            if (indent)
            {
                if (line.Length > 0 || sL == lastLine)
                    line = unit + line;
            }
            else
            {
                line = Outdent(line);
            }
            changed |= line != before;
            sb.Append(line);
            if (i < lastLine)
                sb.Append('\n');
        }

        // Outdenting unindented lines changes nothing, so it records no edit, no version and no undo step.
        if (!changed)
            return;
        _coalesceBroken = true;
        ApplyEdit(sL, 0, lastLine, _document.GetLine(lastLine).Length, sb.ToString(), EditKind.Other);

        // Re-select the affected block so repeated Tab/Shift+Tab keeps working.
        _anchorLine = sL;
        _anchorCol = 0;
        _caretLine = lastLine;
        _caretCol = _document.GetLine(lastLine).Length;
        _hasSelection = _anchorLine != _caretLine || _anchorCol != _caretCol;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private string Outdent(string line)
    {
        if (line.StartsWith('\t'))
            return line[1..];
        int spaces = 0;
        while (spaces < line.Length && spaces < _tabSize && line[spaces] == ' ')
            spaces++;
        return line[spaces..];
    }

    /// <summary>Insert the clipboard's text at the caret, replacing any selection. No-op when read-only.</summary>
    public void Paste()
    {
        if (ReadOnly)
            return;
        string? text = ClipboardGet();
        if (string.IsNullOrEmpty(text))
            return;
        if (HasMultipleCarets)
            InsertAtAllCarets(text);
        else
            InsertText(text);
    }

    /// <summary>Copy the selection (or the whole document when nothing is selected) to the clipboard.</summary>
    public void Copy() => CopySelectionOrAll();

    /// <summary>Cut the selection — or the current line when nothing is selected — to the clipboard.</summary>
    public void Cut()
    {
        if (ReadOnly)
            return;
        // Only remove the source text once it is safely on the clipboard — a failed write must not
        // destroy the selection (that would lose the user's data silently).
        if (_hasSelection)
        {
            if (ClipboardSet(ExtractSelection()))
                DeleteSelectionOrChar(forward: true);
        }
        else
        {
            // No selection: cut the whole line (including its newline), VS Code style.
            if (!ClipboardSet(_document.GetLine(_caretLine) + "\n"))
                return;
            int line = _caretLine;
            if (line < _document.LineCount - 1)
                ApplyEdit(line, 0, line + 1, 0, "", EditKind.Other); // consume the trailing newline
            else if (line > 0)
                ApplyEdit(line - 1, _document.GetLine(line - 1).Length, line, _document.GetLine(line).Length, "", EditKind.Other); // consume the leading newline
            else
                ApplyEdit(line, 0, line, _document.GetLine(line).Length, "", EditKind.Other); // only line: clear it
        }
    }
}
