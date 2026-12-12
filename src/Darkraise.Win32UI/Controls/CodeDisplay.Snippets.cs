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
    // ── Snippets with tab stops ──

    private sealed class SnippetMirror
    {
        public int Line;
        public int Col;
        public int Length;
    }

    // A live tab stop: its navigation index and every mirror occurrence. All mirrors are kept the same text
    // and length (linked editing), so a relative offset is valid for them all.
    private sealed class SnippetStopRuntime
    {
        public int Index;
        public readonly List<SnippetMirror> Mirrors = [];
    }

    private bool _snippetActive;
    private readonly List<SnippetStopRuntime> _snippetStops = [];
    private int _snippetCurrent;

    /// <summary>Whether a snippet session (tab stops) is in progress (test hook).</summary>
    internal bool DebugSnippetActive => _snippetActive;

    /// <summary>The number of tab stops in the active snippet session, 0 when none (test hook).</summary>
    internal int DebugSnippetStopCount => _snippetActive ? _snippetStops.Count : 0;

    /// <summary>The navigation index of the current tab stop, -1 when no session (test hook).</summary>
    internal int DebugSnippetCurrentStop =>
        _snippetActive && _snippetCurrent < _snippetStops.Count ? _snippetStops[_snippetCurrent].Index : -1;

    /// <summary>
    /// Insert a snippet body at the caret (replacing any selection) and, if it has tab stops, start a session:
    /// the first stop is selected, Tab/Shift+Tab move between stops, and typing at a stop is mirrored to its
    /// linked placeholders. <c>$1</c>/<c>${2:default}</c>/<c>$0</c> are the supported placeholders. No-op when
    /// read-only.
    /// </summary>
    public void InsertSnippet(string body)
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        _secondaryCarets.Clear();
        var (sL, sC, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        InsertSnippetOver(sL, sC, eL, eC, SnippetParser.Parse(body));
    }

    private void InsertSnippetOver(int sL, int sC, int eL, int eC, ParsedSnippet parsed)
    {
        EndSnippetSession();
        // Order the start so offset→position maths is unambiguous; the insertion is one undo unit.
        if (sL > eL || (sL == eL && sC > eC))
            (sL, sC, eL, eC) = (eL, eC, sL, sC);
        ApplyEdit(sL, sC, eL, eC, parsed.Text, EditKind.Other);

        if (!parsed.HasStops)
            return;

        _snippetStops.Clear();
        foreach (var stop in parsed.Stops)
        {
            var runtime = new SnippetStopRuntime { Index = stop.Index };
            foreach (var span in stop.Spans)
            {
                var (l, c) = OffsetToPosition(sL, sC, parsed.Text, span.Start);
                runtime.Mirrors.Add(
                    new SnippetMirror
                    {
                        Line = l,
                        Col = c,
                        Length = span.Length,
                    }
                );
            }
            _snippetStops.Add(runtime);
        }
        _snippetActive = true;
        SelectSnippetStop(0);
    }

    // Convert a character offset in inserted text to a document position, given the insertion's start.
    private static (int Line, int Col) OffsetToPosition(int baseLine, int baseCol, string text, int offset)
    {
        int line = baseLine,
            col = baseCol;
        int limit = Math.Min(offset, text.Length);
        for (int i = 0; i < limit; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                col = 0;
            }
            else
            {
                col++;
            }
        }
        return (line, col);
    }

    private void SelectSnippetStop(int i)
    {
        _snippetCurrent = i;
        var primary = _snippetStops[i].Mirrors[0];
        _anchorLine = primary.Line;
        _anchorCol = primary.Col;
        _caretLine = primary.Line;
        _caretCol = primary.Col + primary.Length;
        _hasSelection = primary.Length > 0;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        RestartBlink();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Move to the next tab stop (Tab). Ends the session when the final ($0) stop is reached.</summary>
    public void SnippetNextStop()
    {
        if (!_snippetActive)
            return;
        if (_snippetCurrent + 1 >= _snippetStops.Count)
        {
            EndSnippetSession();
            return;
        }
        int next = _snippetCurrent + 1;
        if (_snippetStops[next].Index == 0)
        {
            // The final ($0) stop is an exit, not a navigable stop: place the caret there and end the session
            // (without ever materializing $0 as the active stop, so subscribers never see an active-$0 state).
            var exit = _snippetStops[next].Mirrors[0];
            int line = exit.Line,
                col = exit.Col;
            EndSnippetSession();
            MoveCaret(line, col, false);
            return;
        }
        SelectSnippetStop(next);
    }

    /// <summary>Move to the previous tab stop (Shift+Tab).</summary>
    public void SnippetPreviousStop()
    {
        if (!_snippetActive || _snippetCurrent <= 0)
            return;
        SelectSnippetStop(_snippetCurrent - 1);
    }

    /// <summary>End the snippet session, leaving the caret where it is.</summary>
    public void EndSnippetSession()
    {
        if (!_snippetActive)
            return;
        _snippetActive = false;
        _snippetStops.Clear();
        _snippetCurrent = 0;
        Invalidate();
        RaiseStateChanged();
    }

    // Whether the caret (or the current selection) lies within the active stop's primary mirror — the
    // precondition for mirroring an edit. Returns the relative [start,end) offsets to replace within each mirror.
    private bool SnippetEditRange(out int relStart, out int relEnd)
    {
        relStart = relEnd = 0;
        if (!_snippetActive || _snippetCurrent >= _snippetStops.Count)
            return false;
        var primary = _snippetStops[_snippetCurrent].Mirrors[0];
        int lo = primary.Col,
            hi = primary.Col + primary.Length;
        if (_hasSelection)
        {
            var (sL, sC, eL, eC) = OrderedSelection();
            if (sL != primary.Line || eL != primary.Line || sC < lo || eC > hi)
                return false;
            relStart = sC - lo;
            relEnd = eC - lo;
            return true;
        }
        if (_caretLine != primary.Line || _caretCol < lo || _caretCol > hi)
            return false;
        relStart = relEnd = _caretCol - lo;
        return true;
    }

    // Apply one linked edit (replace [relStart,relEnd) of every mirror with `insert`) as a single undo unit,
    // then update all mirror/stop positions. Returns false (caller should fall back to normal editing and end
    // the session) when the caret isn't inside the active stop.
    private bool ApplySnippetLinkedEdit(int relStart, int relEnd, string insert)
    {
        var stop = _snippetStops[_snippetCurrent];
        var mirrors = new List<SnippetMirror>(stop.Mirrors);
        // Bottom-to-top so an edit never shifts a not-yet-edited mirror's recorded position.
        mirrors.Sort((a, b) => a.Line != b.Line ? b.Line.CompareTo(a.Line) : b.Col.CompareTo(a.Col));

        using var unit = OpenEditUnit();
        BeginEditGroup();
        foreach (var m in mirrors)
        {
            int removed = relEnd - relStart;
            ApplyGroupedEdit(m.Line, m.Col + relStart, m.Line, m.Col + relEnd, insert);
            ShiftSnippetPositions(m.Line, m.Col + relStart, removed, insert.Length, m);
            m.Length = relStart + insert.Length + (m.Length - relEnd);
        }
        EndEditGroup();

        var primary = stop.Mirrors[0];
        _secondaryCarets.Clear();
        _anchorLine = _caretLine = primary.Line;
        _anchorCol = _caretCol = primary.Col + relStart + insert.Length;
        _hasSelection = false;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _coalesceBroken = true;
        RestartBlink();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
        return true;
    }

    // Shift every tracked mirror start that sits at/after an intra-line edit's removed region by the edit's
    // delta. The edited mirror itself (`edited`) starts before the edit point, so it is never shifted here.
    private void ShiftSnippetPositions(int line, int col, int removedLen, int insertedLen, SnippetMirror edited)
    {
        int delta = insertedLen - removedLen;
        if (delta == 0)
            return;
        foreach (var s in _snippetStops)
        foreach (var m in s.Mirrors)
            if (!ReferenceEquals(m, edited) && m.Line == line && m.Col >= col + removedLen)
                m.Col += delta;
    }

    // Handle a typed char while a snippet session is active: replace the active stop (and its mirrors) on the
    // first keystroke, then insert at the caret. Returns false when the caret left the stop (caller ends the
    // session and types normally).
    private bool SnippetTypeChar(char c)
    {
        if (!SnippetEditRange(out int relStart, out int relEnd))
            return false;
        return ApplySnippetLinkedEdit(relStart, relEnd, c.ToString());
    }

    // Handle backspace/delete while a snippet session is active (mirrored). Returns false when nothing in-stop
    // can be deleted (caller ends the session and deletes normally).
    private bool SnippetDelete(bool forward)
    {
        if (!SnippetEditRange(out int relStart, out int relEnd))
            return false;
        if (relStart == relEnd)
        {
            var primary = _snippetStops[_snippetCurrent].Mirrors[0];
            if (forward)
            {
                if (relStart >= primary.Length)
                    return false; // at the stop's end — let normal delete run and end the session
                relEnd = relStart + 1;
            }
            else
            {
                if (relStart == 0)
                    return false; // at the stop's start
                relStart -= 1;
            }
        }
        return ApplySnippetLinkedEdit(relStart, relEnd, "");
    }
}
