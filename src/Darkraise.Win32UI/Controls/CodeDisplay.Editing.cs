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
    /// <summary>
    /// Counts the document's changes: every edit, undo, redo or replacement adds one, so a result computed for one
    /// version can tell it is stale.
    /// </summary>
    public long DocumentVersion { get; private set; }

    /// <summary>
    /// Raised when the editor is <see cref="ReadOnly"/> and refuses an edit: a typed character, Backspace, Delete or
    /// Enter with any modifier, or a chord bound to Paste or Cut. Tab moves focus and raises nothing.
    /// </summary>
    public event Action? EditRefused;

    /// <summary>
    /// Dims the editor through the shared read-only opacity layer. Separate from <see cref="ReadOnly"/>, so a
    /// display-only editor stays undimmed while a host can grey out one it has locked.
    /// </summary>
    public bool ReadOnlyCue
    {
        get => _readOnlyCue;
        set
        {
            if (_readOnlyCue == value)
                return;
            _readOnlyCue = value;
            Invalidate();
        }
    }

    private bool _readOnlyCue;

    protected internal override bool IsReadOnlyVisual => _readOnlyCue;

    private bool RefuseEdit()
    {
        if (!ReadOnly)
            return false;
        EditRefused?.Invoke();
        return true;
    }

    // ── Editing core (every mutation flows through ApplyEdit so undo/redo stays consistent) ──

    private enum EditKind
    {
        Other,
        Typing,
        DeleteBack,
        DeleteForward,
    }

    private sealed class EditRecord
    {
        public int StartLine,
            StartCol;
        public int AfterLine,
            AfterCol;
        public string Removed = "";
        public string Inserted = "";
        public int SelAnchorLine,
            SelAnchorCol,
            SelCaretLine,
            SelCaretCol;
        public bool HadSelection;
        public EditKind Kind;
        public bool Coalescable;

        // When set, this is a composite (multi-caret) edit: a list of child edits applied as one unit.
        // Undo replays the children's inverses in reverse order; redo replays them forward.
        public List<EditRecord>? Children;
    }

    // Multi-caret edit grouping. While _group is non-null, ApplyGroupedEdit appends to it instead of pushing
    // an individual undo record; EndEditGroup wraps the lot into one composite EditRecord.
    private List<EditRecord>? _group;
    private int _grpAnchorLine,
        _grpAnchorCol,
        _grpCaretLine,
        _grpCaretCol;
    private bool _grpHadSelection;

    private int _unitDepth;
    private readonly List<TextChange> _unitChanges = [];
    private bool _maxColsStale,
        _matchesStale,
        _hostLayoutStale;

    internal int UndoLimitForTest { get; set; } = MaxUndo;

    private readonly struct EditUnit(CodeDisplay owner) : IDisposable
    {
        public void Dispose() => owner.CloseEditUnit();
    }

    // Holds EditApplied back until the edit has placed its caret. An edit group's caret is written after EndEditGroup,
    // so the group's callers open the unit, not the group. Nested units raise once, at the outermost close.
    private EditUnit OpenEditUnit()
    {
        _unitDepth++;
        return new EditUnit(this);
    }

    private void CloseEditUnit()
    {
        if (--_unitDepth > 0 || _unitChanges.Count == 0)
            return;
        RunStalePasses();
        TextChange[] changes = [.. _unitChanges];
        _unitChanges.Clear();
        EditApplied?.Invoke(changes);
    }

    // The passes that walk the whole document, once per unit: after its last document change, and before the caret is
    // placed, because placing it clamps the scroll to the widest line and Undo and Redo index the match list. The host
    // layout measures with the widest line, so it runs last.
    private void RunStalePasses()
    {
        if (_maxColsStale)
        {
            _maxColsStale = false;
            RecomputeMaxCols();
        }
        if (_matchesStale)
        {
            _matchesStale = false;
            RecomputeMatches();
        }
        if (_hostLayoutStale)
        {
            _hostLayoutStale = false;
            using var pass = PassTimingsForTest?.Measure("HostLayout");
            RequestHostLayout();
        }
    }

    private void BeginEditGroup()
    {
        _group = [];
        _grpAnchorLine = _anchorLine;
        _grpAnchorCol = _anchorCol;
        _grpCaretLine = _caretLine;
        _grpCaretCol = _caretCol;
        _grpHadSelection = _hasSelection;
    }

    private void EndEditGroup()
    {
        var children = _group;
        _group = null;
        RunStalePasses();
        if (children is null || children.Count == 0)
            return;
        _undo.Add(
            new EditRecord
            {
                Children = children,
                SelAnchorLine = _grpAnchorLine,
                SelAnchorCol = _grpAnchorCol,
                SelCaretLine = _grpCaretLine,
                SelCaretCol = _grpCaretCol,
                HadSelection = _grpHadSelection,
                Kind = EditKind.Other,
            }
        );
        if (_undo.Count > UndoLimitForTest)
            _undo.RemoveAt(0);
        _redo.Clear();
        _coalesceBroken = true;
    }

    // A single edit performed as part of a multi-caret group: mutates the document and records the edit into
    // the current group without touching carets or the undo coalescing logic. Returns the after-position.
    private (int Line, int Col) ApplyGroupedEdit(int sL, int sC, int eL, int eC, string insert)
    {
        var record = new EditRecord
        {
            StartLine = sL,
            StartCol = sC,
            Removed = _document.GetTextRange(sL, sC, eL, eC),
            Inserted = insert,
            Kind = EditKind.Other,
        };
        if (sL > eL || (sL == eL && sC > eC))
        {
            record.StartLine = eL;
            record.StartCol = eC;
        }
        _editing = true;
        var (l, c) = _document.ReplaceRange(sL, sC, eL, eC, insert);
        _editing = false;
        record.AfterLine = l;
        record.AfterCol = c;
        _group!.Add(record);
        return (l, c);
    }

    // Insert text at every caret as one undo unit. Carets are edited bottom-to-top so an edit never shifts the
    // recorded position of a not-yet-applied caret above it; each caret collapses to just after its insertion.
    private void InsertAtAllCarets(string text)
    {
        var all = AllCarets();
        var primary = all[0];
        var ordered = new List<Caret>(all);
        ordered.Sort(
            (x, y) =>
            {
                var (xs, xsc, _, _) = x.Ordered();
                var (ys, ysc, _, _) = y.Ordered();
                return -ComparePos(xs, xsc, ys, ysc); // descending (bottom first)
            }
        );

        using var unit = OpenEditUnit();
        BeginEditGroup();
        foreach (var caret in ordered)
        {
            var (sL, sC, eL, eC) = caret.Ordered();
            var (l, c) = ApplyGroupedEdit(sL, sC, eL, eC, text);
            caret.AnchorLine = caret.CaretLine = l;
            caret.AnchorCol = caret.CaretCol = c;
            caret.DesiredCol = VisualColumn(_document.GetLine(l), c);
        }
        EndEditGroup();
        WriteCaretsBack(all, primary);
    }

    // Delete at every caret (selection, or one char/step before/after) as one undo unit; bottom-to-top.
    private void DeleteAtAllCarets(bool forward)
    {
        var all = AllCarets();
        var primary = all[0];
        var ordered = new List<Caret>(all);
        ordered.Sort(
            (x, y) =>
            {
                var (xs, xsc, _, _) = x.Ordered();
                var (ys, ysc, _, _) = y.Ordered();
                return -ComparePos(xs, xsc, ys, ysc);
            }
        );

        using var unit = OpenEditUnit();
        BeginEditGroup();
        foreach (var caret in ordered)
        {
            int sL,
                sC,
                eL,
                eC;
            if (caret.HasSelection)
            {
                (sL, sC, eL, eC) = caret.Ordered();
            }
            else if (forward)
            {
                (sL, sC) = (caret.CaretLine, caret.CaretCol);
                (eL, eC) = StepRight(caret.CaretLine, caret.CaretCol);
                if (sL == eL && sC == eC)
                    continue; // at document end
            }
            else
            {
                (eL, eC) = (caret.CaretLine, caret.CaretCol);
                (sL, sC) = StepLeft(caret.CaretLine, caret.CaretCol);
                if (sL == eL && sC == eC)
                    continue; // at document start
            }
            var (l, c) = ApplyGroupedEdit(sL, sC, eL, eC, "");
            caret.AnchorLine = caret.CaretLine = l;
            caret.AnchorCol = caret.CaretCol = c;
            caret.DesiredCol = VisualColumn(_document.GetLine(l), c);
        }
        EndEditGroup();
        WriteCaretsBack(all, primary);
    }

    private void WriteCaretsBack(List<Caret> all, Caret primary)
    {
        WritePrimary(primary);
        _secondaryCarets.Clear();
        foreach (var c in all)
            if (!ReferenceEquals(c, primary))
                _secondaryCarets.Add(c);
        _coalesceBroken = true;
        MergeCarets();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>
    /// Replace the whole lines <c>[startLine, startLine + lineCount)</c> with <paramref name="lines"/> as one undoable
    /// edit. A <paramref name="lineCount"/> of 0 inserts before <paramref name="startLine"/>, or appends when it equals
    /// the line count. Works on a read-only editor, since the host, not the user, changes the text. The caret goes to
    /// the start of the range.
    /// </summary>
    public void ReplaceLines(int startLine, int lineCount, IReadOnlyList<string> lines)
    {
        if (LinesEdit(startLine, lineCount, lines) is not { } edit)
            return;
        EnsureInputLayout();
        using var unit = OpenEditUnit();
        _coalesceBroken = true;
        _deferStateChanged = true;
        try
        {
            ApplyEdit(edit.StartLine, edit.StartCol, edit.EndLine, edit.EndCol, edit.Insert, EditKind.Other);
            MoveCaret(startLine, 0, false);
        }
        finally
        {
            _deferStateChanged = false;
        }
        RaiseStateChanged();
    }

    /// <summary>
    /// Replace several ranges of whole lines as one undoable edit; each item means what <see cref="ReplaceLines"/> means
    /// for it, and every <see cref="LineReplacement.Start"/> is a line number from before the call. The items must be in
    /// ascending order and must not overlap. Works on a read-only editor. The caret goes to the start of the first item.
    /// No-op when no item changes the text.
    /// </summary>
    /// <exception cref="ArgumentException">An item is out of order, overlaps the one before it, or starts outside the
    /// document; nothing has changed.</exception>
    public void ReplaceLinesBatch(IReadOnlyList<LineReplacement> replacements)
    {
        ArgumentNullException.ThrowIfNull(replacements);
        long end = 0;
        foreach (var item in replacements)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(replacements));
            ArgumentNullException.ThrowIfNull(item.Lines, nameof(replacements));
            if (item.Count < 0 || item.Start < end || item.Start > _document.LineCount)
                throw new ArgumentException(
                    $"Lines {item.Start} + {item.Count} are out of order, overlap or lie outside the document.",
                    nameof(replacements)
                );
            end = (long)item.Start + item.Count;
        }
        if (replacements.Count == 0)
            return;

        EnsureInputLayout();
        using var unit = OpenEditUnit();
        BeginEditGroup();
        bool changed;
        try
        {
            for (int i = replacements.Count - 1; i >= 0; i--)
            {
                if (
                    LinesEdit(replacements[i].Start, replacements[i].Count, replacements[i].Lines) is { } edit
                    && _document.GetTextRange(edit.StartLine, edit.StartCol, edit.EndLine, edit.EndCol) != edit.Insert
                )
                    ApplyGroupedEdit(edit.StartLine, edit.StartCol, edit.EndLine, edit.EndCol, edit.Insert);
            }
        }
        finally
        {
            changed = _group!.Count > 0;
            EndEditGroup();
        }
        if (!changed)
            return;
        _secondaryCarets.Clear();
        MoveCaret(replacements[0].Start, 0, false);
    }

    // The text edit that replaces whole lines, or null when there is nothing to do.
    private (int StartLine, int StartCol, int EndLine, int EndCol, string Insert)? LinesEdit(
        int startLine,
        int lineCount,
        IReadOnlyList<string> lines
    )
    {
        int total = _document.LineCount;
        startLine = Math.Clamp(startLine, 0, total);
        lineCount = Math.Clamp(lineCount, 0, total - startLine);
        if (lineCount == 0 && lines.Count == 0)
            return null;
        string joined = string.Join('\n', lines);
        int sL,
            sC,
            eL,
            eC;
        string insert;
        if (lineCount > 0 && lines.Count > 0)
        {
            // Within the lines, so the line breaks around the range stay where they are.
            (sL, sC, eL, eC) = (startLine, 0, startLine + lineCount - 1, LineLength(startLine + lineCount - 1));
            insert = joined;
        }
        else if (lineCount > 0 && startLine + lineCount < total)
        {
            (sL, sC, eL, eC) = (startLine, 0, startLine + lineCount, 0);
            insert = "";
        }
        else if (lineCount > 0 && startLine > 0)
        {
            // Removing the last lines also removes the break before them.
            (sL, sC, eL, eC) = (startLine - 1, LineLength(startLine - 1), total - 1, LineLength(total - 1));
            insert = "";
        }
        else if (lineCount > 0)
        {
            (sL, sC, eL, eC) = (0, 0, total - 1, LineLength(total - 1));
            insert = "";
        }
        else if (startLine < total)
        {
            (sL, sC, eL, eC) = (startLine, 0, startLine, 0);
            insert = joined + "\n";
        }
        else
        {
            (sL, sC, eL, eC) = (total - 1, LineLength(total - 1), total - 1, LineLength(total - 1));
            insert = "\n" + joined;
        }
        return (sL, sC, eL, eC, insert);
    }

    private int LineLength(int line) => _document.GetLine(line).Length;

    private (int Line, int Col) ApplyEdit(int sL, int sC, int eL, int eC, string insert, EditKind kind)
    {
        // A normal single-caret edit collapses any multi-cursor state: commands that aren't multi-caret-aware
        // (indent, comment, line ops, etc.) run on the primary caret only. Multi-caret edits use the grouped
        // path (ApplyGroupedEdit) instead, which leaves _group non-null and skips this.
        if (_group is null && _secondaryCarets.Count > 0)
            _secondaryCarets.Clear();

        EnsureMetrics();
        EnsureTokens();
        using var unit = OpenEditUnit();

        // Snapshot pre-edit selection so undo can restore the caret/selection exactly.
        var record = new EditRecord
        {
            StartLine = sL,
            StartCol = sC,
            Removed = _document.GetTextRange(sL, sC, eL, eC),
            Inserted = insert,
            SelAnchorLine = _anchorLine,
            SelAnchorCol = _anchorCol,
            SelCaretLine = _caretLine,
            SelCaretCol = _caretCol,
            HadSelection = _hasSelection,
            Kind = kind,
            Coalescable = kind != EditKind.Other && !_hasSelection,
        };

        // Normalize the record start to the ordered range so undo math is unambiguous.
        if (sL > eL || (sL == eL && sC > eC))
        {
            record.StartLine = eL;
            record.StartCol = eC;
        }

        _editing = true;
        var (l, c) = _document.ReplaceRange(sL, sC, eL, eC, insert);
        _editing = false;
        RunStalePasses();
        record.AfterLine = l;
        record.AfterCol = c;

        PushUndo(record);
        _redo.Clear();

        _hasSelection = false;
        MoveCaret(l, c, false);
        return (l, c);
    }

    private void PushUndo(EditRecord record)
    {
        bool merge = record.Coalescable && !_coalesceBroken && _undo.Count > 0;
        _coalesceBroken = false;

        if (merge)
        {
            var top = _undo[^1];
            if (top.Coalescable && top.Kind == record.Kind && TryCoalesce(top, record))
                return;
        }

        _undo.Add(record);
        if (_undo.Count > UndoLimitForTest)
            _undo.RemoveAt(0);
    }

    private static bool TryCoalesce(EditRecord top, EditRecord next)
    {
        switch (next.Kind)
        {
            case EditKind.Typing when top.AfterLine == next.StartLine && top.AfterCol == next.StartCol:
                top.Inserted += next.Inserted;
                top.AfterLine = next.AfterLine;
                top.AfterCol = next.AfterCol;
                return true;

            case EditKind.DeleteBack:
            {
                var (endL, endC) = EndOfText(next.StartLine, next.StartCol, next.Removed);
                if (top.StartLine == endL && top.StartCol == endC)
                {
                    top.Removed = next.Removed + top.Removed;
                    top.StartLine = next.StartLine;
                    top.StartCol = next.StartCol;
                    top.AfterLine = next.StartLine;
                    top.AfterCol = next.StartCol;
                    return true;
                }
                return false;
            }

            case EditKind.DeleteForward when top.StartLine == next.StartLine && top.StartCol == next.StartCol:
                top.Removed += next.Removed;
                return true;

            default:
                return false;
        }
    }

    private static (int Line, int Col) EndOfText(int startLine, int startCol, string text)
    {
        int nl = 0;
        int lastNl = -1;
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\n')
            {
                nl++;
                lastNl = i;
            }
        return nl == 0 ? (startLine, startCol + text.Length) : (startLine + nl, text.Length - lastNl - 1);
    }

    /// <summary>Undo the most recent edit, restoring the caret/selection that preceded it.</summary>
    public void Undo()
    {
        if (_snippetActive)
            EndSnippetSession(); // the snippet's live stop positions don't survive an undo
        DismissCompletion(); // the list was for text the undo stack is about to change
        if (_undo.Count == 0)
            return;
        var r = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        using var unit = OpenEditUnit();

        _editing = true;
        if (r.Children is { } children)
        {
            // Composite (multi-caret) edit: undo each child's inverse in reverse application order.
            for (int i = children.Count - 1; i >= 0; i--)
            {
                var ch = children[i];
                _document.ReplaceRange(ch.StartLine, ch.StartCol, ch.AfterLine, ch.AfterCol, ch.Removed);
            }
        }
        else
        {
            _document.ReplaceRange(r.StartLine, r.StartCol, r.AfterLine, r.AfterCol, r.Removed);
        }
        _editing = false;
        RunStalePasses();
        _redo.Add(r);
        _secondaryCarets.Clear(); // undo collapses multi-cursor back to a single caret

        _anchorLine = Math.Clamp(r.SelAnchorLine, 0, _document.LineCount - 1);
        _anchorCol = Math.Clamp(r.SelAnchorCol, 0, _document.GetLine(_anchorLine).Length);
        _caretLine = Math.Clamp(r.SelCaretLine, 0, _document.LineCount - 1);
        _caretCol = Math.Clamp(r.SelCaretCol, 0, _document.GetLine(_caretLine).Length);
        _hasSelection = r.HadSelection && (_anchorLine != _caretLine || _anchorCol != _caretCol);
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _coalesceBroken = true;
        ReanchorCurrentMatch();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Redo the most recently undone edit.</summary>
    public void Redo()
    {
        if (_snippetActive)
            EndSnippetSession();
        DismissCompletion(); // the list was for text the undo stack is about to change
        if (_redo.Count == 0)
            return;
        var r = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        using var unit = OpenEditUnit();

        int l,
            c;
        _editing = true;
        if (r.Children is { } children)
        {
            // Composite (multi-caret) edit: redo each child forward.
            (l, c) = (children[^1].AfterLine, children[^1].AfterCol);
            foreach (var ch in children)
            {
                var (cEndL, cEndC) = EndOfText(ch.StartLine, ch.StartCol, ch.Removed);
                (l, c) = _document.ReplaceRange(ch.StartLine, ch.StartCol, cEndL, cEndC, ch.Inserted);
            }
        }
        else
        {
            var (endL, endC) = EndOfText(r.StartLine, r.StartCol, r.Removed);
            (l, c) = _document.ReplaceRange(r.StartLine, r.StartCol, endL, endC, r.Inserted);
        }
        _editing = false;
        RunStalePasses();
        _undo.Add(r);
        _secondaryCarets.Clear();

        _hasSelection = false;
        _coalesceBroken = true;
        MoveCaret(l, c, false);
        ReanchorCurrentMatch();
    }

    // After an undo/redo recomputed the match list, point the active-match highlight at the match
    // nearest the restored caret (the list was rebuilt during the edit, before the caret was final).
    private void ReanchorCurrentMatch()
    {
        if (_searchQuery.Length > 0 && _matches.Count > 0)
            _currentMatch = MatchIndexAtOrAfter(_caretLine, _caretCol);
    }

    /// <summary>Indent the selected lines, or insert one indent unit at the caret. No-op when read-only.</summary>
    public void Indent()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        if (_hasSelection && OrderedSelection() is var (s0, _, e0, _) && s0 != BlockEndLine(s0, e0))
            ReindentBlock(indent: true);
        else
            InsertIndentAtCaret();
    }

    /// <summary>Outdent the selected lines (or the caret's line). No-op when read-only.</summary>
    public void Outdent()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        ReindentBlock(indent: false);
    }

    /// <summary>
    /// Duplicate the selection, or the caret's line when nothing is selected. No-op when read-only.
    /// <para>
    /// A selection is copied in place rather than by whole lines, which is what separates this from
    /// <see cref="CodeEditorCommand.DuplicateLinesBelow"/> and what Visual Studio's Edit.Duplicate does. With no
    /// selection the two agree, which is every use a toolbar button makes of it.
    /// </para>
    /// </summary>
    public void DuplicateLine()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        if (!_hasSelection)
        {
            DuplicateLines(below: true);
            return;
        }

        var (_, _, eL, eC) = OrderedSelection();
        string selected = ExtractSelection();
        _coalesceBroken = true;
        ApplyEdit(eL, eC, eL, eC, selected, EditKind.Other); // the copy lands directly after the original
    }

    /// <summary>Move the selected lines (or the caret's line) up by one. No-op when read-only.</summary>
    public void MoveLineUp()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        MoveLines(down: false);
    }

    /// <summary>Move the selected lines (or the caret's line) down by one. No-op when read-only.</summary>
    public void MoveLineDown()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        MoveLines(down: true);
    }

    /// <summary>Delete the selected lines (or the caret's line). No-op when read-only.</summary>
    public void DeleteLine()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        DeleteLines();
    }

    /// <summary>Give this editor keyboard focus so the caret shows and typing is routed here.</summary>
    public void Focus() => (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this, focusVisible: true);

    // code.md: the Ctrl+0 zoom-reset target is the Body 13px editor size.
    private static float DefaultFontSize => Tokens.FontSizeBody;

    /// <summary>
    /// Raised instead of a font-size change while anything subscribes. A host that keeps one size for
    /// every editor owns the step: one editor resizing itself would drift from the others and from the
    /// saved setting. With no subscriber the editor zooms itself.
    /// </summary>
    public event Action<CodeZoomRequest>? ZoomRequested;

    /// <summary>One DIP larger, clamped to the valid range, or <see cref="ZoomRequested"/> when handled.</summary>
    public void ZoomIn() => Zoom(CodeZoomRequest.In);

    /// <summary>One DIP smaller, clamped to the valid range, or <see cref="ZoomRequested"/> when handled.</summary>
    public void ZoomOut() => Zoom(CodeZoomRequest.Out);

    /// <summary>Back to the Body size, or <see cref="ZoomRequested"/> when handled.</summary>
    public void ResetZoom() => Zoom(CodeZoomRequest.Reset);

    private void Zoom(CodeZoomRequest request)
    {
        if (ZoomRequested is { } handler)
        {
            handler(request);
            return;
        }

        FontSize = request switch
        {
            CodeZoomRequest.In => FontSize + 1f,
            CodeZoomRequest.Out => FontSize - 1f,
            _ => DefaultFontSize,
        };
        if (request == CodeZoomRequest.Reset)
            _fontSizeIsSet = false;
    }

    /// <summary>Select the caret's whole line (VS Code Ctrl+L). Collapses any multi-cursor state.</summary>
    public void SelectCurrentLine()
    {
        EnsureInputLayout();
        _secondaryCarets.Clear();
        SelectLineAt(_caretLine);
    }

    /// <summary>
    /// Grow the selection one step up the ladder caret→word→line→document (VS Code Shift+Alt+Right), pushing
    /// the prior selection so <see cref="ShrinkSelection"/> can step back. Allowed while read-only.
    /// </summary>
    public void ExpandSelection()
    {
        EnsureInputLayout();
        _secondaryCarets.Clear();

        // If the current selection isn't the one we last produced, the user changed it manually — reset.
        var ordered = OrderedSelection();
        if (_lastExpand is not { } le || le != ordered)
            _expandStack.Clear();

        (int sL, int sC, int eL, int eC) next;
        if (!_hasSelection)
        {
            var (ws, we) = WordRangeAt(_caretLine, _caretCol);
            next = ws != we ? (_caretLine, ws, _caretLine, we) : FullLineRange(_caretLine, _caretLine);
        }
        else
        {
            var (sL, sC, eL, eC) = ordered;
            var lineRange = FullLineRange(sL, eL);
            if ((sL, sC, eL, eC) != lineRange)
                next = lineRange; // word/partial → whole line(s)
            else
            {
                int last = _document.LineCount - 1;
                next = (0, 0, last, _document.GetLine(last).Length); // whole line(s) → whole document
            }
        }

        if (_hasSelection && next == ordered)
            return; // nothing larger to select

        _expandStack.Add((_anchorLine, _anchorCol, _caretLine, _caretCol, _hasSelection));
        ApplyExpandRange(next);
    }

    /// <summary>Step the selection back to the previous expand level (VS Code Shift+Alt+Left).</summary>
    public void ShrinkSelection()
    {
        if (_expandStack.Count == 0)
            return;
        EnsureInputLayout();
        var prev = _expandStack[^1];
        _expandStack.RemoveAt(_expandStack.Count - 1);
        _anchorLine = Math.Clamp(prev.AnchorLine, 0, _document.LineCount - 1);
        _anchorCol = Math.Clamp(prev.AnchorCol, 0, _document.GetLine(_anchorLine).Length);
        _caretLine = Math.Clamp(prev.CaretLine, 0, _document.LineCount - 1);
        _caretCol = Math.Clamp(prev.CaretCol, 0, _document.GetLine(_caretLine).Length);
        _hasSelection = prev.HadSelection && (_anchorLine != _caretLine || _anchorCol != _caretCol);
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _lastExpand = OrderedSelection();
        _coalesceBroken = true;
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private (int sL, int sC, int eL, int eC) FullLineRange(int sL, int eL) => (sL, 0, eL, _document.GetLine(eL).Length);

    private void ApplyExpandRange((int sL, int sC, int eL, int eC) r)
    {
        _anchorLine = r.sL;
        _anchorCol = r.sC;
        _caretLine = r.eL;
        _caretCol = r.eC;
        _hasSelection = r.sL != r.eL || r.sC != r.eC;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _lastExpand = r;
        _coalesceBroken = true;
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }
}

/// <summary>
/// One item of <see cref="CodeDisplay.ReplaceLinesBatch"/>: the <paramref name="Count"/> lines from
/// <paramref name="Start"/> become <paramref name="Lines"/>.
/// </summary>
public sealed record LineReplacement(int Start, int Count, IReadOnlyList<string> Lines);
