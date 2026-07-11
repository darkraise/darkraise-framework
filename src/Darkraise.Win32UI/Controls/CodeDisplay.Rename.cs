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
    // ── Rename symbol (F2) ──

    private readonly List<IRenameProvider> _renameProviders = [];
    private bool _renameActive;
    private string _renameText = "";
    private int _renameCaret; // caret offset within _renameText
    private int _renameLine,
        _renameStart,
        _renameEnd; // identifier span being renamed
    private string _renameOriginal = "";

    /// <summary>Whether the inline rename box is open (test hook).</summary>
    internal bool DebugRenameActive => _renameActive;

    /// <summary>The text currently in the rename box (test hook).</summary>
    internal string DebugRenameText => _renameText;

    /// <summary>Register a rename provider; the first to return edits wins over the whole-word fallback.</summary>
    public void AddRenameProvider(IRenameProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _renameProviders.Add(provider);
    }

    /// <summary>Remove all rename providers (the built-in whole-word fallback still applies).</summary>
    public void ClearRenameProviders() => _renameProviders.Clear();

    /// <summary>
    /// Begin an in-place rename of the identifier under the caret (VS Code F2): an inline box opens pre-filled
    /// with the name; typing edits it; Enter commits the rename across all occurrences as one undo; Esc cancels.
    /// No-op when read-only or the caret is not on an identifier.
    /// </summary>
    public void BeginRename()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        var (s, e) = WordRangeAt(_caretLine, _caretCol);
        if (e <= s)
            return;
        string line = _document.GetLine(_caretLine);
        if (!IsWordChar(line[s]) || char.IsDigit(line[s]))
            return; // an identifier starts with a letter or underscore, not a digit
        DismissCompletion();
        DismissCodeActions();
        EndSnippetSession();
        _renameActive = true;
        _renameLine = _caretLine;
        _renameStart = s;
        _renameEnd = e;
        _renameOriginal = line[s..e];
        _renameText = _renameOriginal;
        _renameCaret = _renameText.Length;
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Commit the rename in the inline box across all occurrences. No-op when the box is closed.</summary>
    public void CommitRename()
    {
        if (!_renameActive)
            return;
        string newName = _renameText;
        string old = _renameOriginal;
        int line = _renameLine,
            start = _renameStart,
            end = _renameEnd;
        _renameActive = false;
        if (newName.Length == 0 || newName == old)
        {
            Invalidate();
            RaiseStateChanged();
            return;
        }
        ApplyEdits(ResolveRenameEdits(line, start, end, old, newName));
    }

    /// <summary>Close the rename box without applying it (Esc).</summary>
    public void CancelRename()
    {
        if (!_renameActive)
            return;
        _renameActive = false;
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>
    /// Rename the identifier under the caret to <paramref name="newName"/> directly (no inline box) — the
    /// programmatic form of <see cref="BeginRename"/>. No-op when read-only or not on an identifier.
    /// </summary>
    public void RenameSymbol(string newName)
    {
        if (ReadOnly || string.IsNullOrEmpty(newName))
            return;
        EnsureInputLayout();
        var (s, e) = WordRangeAt(_caretLine, _caretCol);
        if (e <= s)
            return;
        string old = _document.GetLine(_caretLine)[s..e];
        if (newName == old)
            return;
        ApplyEdits(ResolveRenameEdits(_caretLine, s, e, old, newName));
    }

    // The edits that rename `old` → `newName`: a provider's locations if one answers, else every whole-word
    // occurrence of `old` in the document.
    private List<CodeTextEdit> ResolveRenameEdits(int line, int start, int end, string old, string newName)
    {
        var ctx = new RenameContext
        {
            Line = line,
            Column = start,
            Identifier = old,
            LineText = _document.GetLine(line),
            Language = _language,
            LineCount = _document.LineCount,
            GetLine = _document.GetLine,
        };
        foreach (var provider in _renameProviders)
        {
            var edits = provider.GetRenameEdits(ctx, newName);
            if (edits is not null)
                return new List<CodeTextEdit>(edits);
        }
        var result = new List<CodeTextEdit>();
        foreach (var (occLine, occCol) in FindLiteral(old))
            if (IsWholeWord(_document.GetLine(occLine), occCol, old.Length))
                result.Add(
                    new CodeTextEdit
                    {
                        StartLine = occLine,
                        StartColumn = occCol,
                        EndLine = occLine,
                        EndColumn = occCol + old.Length,
                        NewText = newName,
                    }
                );
        return result;
    }

    // Editing keys routed to the inline rename box (printable chars arrive via OnChar). Returns true when handled.
    private bool HandleRenameKey(int keyCode)
    {
        switch (keyCode)
        {
            case 0x0D: // Enter — commit
                CommitRename();
                return true;
            case 0x1B: // Esc — cancel
                CancelRename();
                return true;
            case 0x08: // Backspace
                if (_renameCaret > 0)
                {
                    _renameText = _renameText.Remove(_renameCaret - 1, 1);
                    _renameCaret--;
                    Invalidate();
                }
                return true;
            case 0x2E: // Delete
                if (_renameCaret < _renameText.Length)
                {
                    _renameText = _renameText.Remove(_renameCaret, 1);
                    Invalidate();
                }
                return true;
            case 0x25: // Left
                if (_renameCaret > 0)
                {
                    _renameCaret--;
                    Invalidate();
                }
                return true;
            case 0x27: // Right
                if (_renameCaret < _renameText.Length)
                {
                    _renameCaret++;
                    Invalidate();
                }
                return true;
            case 0x24: // Home
                _renameCaret = 0;
                Invalidate();
                return true;
            case 0x23: // End
                _renameCaret = _renameText.Length;
                Invalidate();
                return true;
        }
        return true; // swallow every other key while the box is open
    }

    private void RenameTypeChar(char c)
    {
        if (!IsWordChar(c))
            return; // identifiers are word characters only
        _renameText = _renameText.Insert(_renameCaret, c.ToString());
        _renameCaret++;
        Invalidate();
    }

    private void PaintRenameBox(IDrawingContext ctx)
    {
        if (!_renameActive || !IsLineVisible(_renameLine))
            return;
        int textW = (int)((Math.Max(_renameText.Length, _renameOriginal.Length) + 2) * _charWidth);
        int boxW = Math.Clamp(textW + 12, (int)(_charWidth * 6), 360);
        int boxH = _lineHeight + 6;
        int px = (int)ColX(_renameLine, _renameStart) - 4;
        int py = LineYCol(_renameLine, _renameStart) - 3;
        ClampPopup(ref px, ref py, ref boxW, boxH);

        // code.md is silent on the inline rename box's own radius; RadiusMd matches signature help /
        // hover / diff peek, the other popups without an explicit code.md radius row.
        PaintPopupChrome(ctx, px, py, boxW, boxH, Tokens.RadiusMd);
        int tx = px + 6;
        int ty = py + 3;
        ctx.DrawText(_renameText, FontFamily, _fontSize, 0, Tokens.Foreground, tx, ty, boxW - 12, _lineHeight, 0, 1);
        if (IsFocused && _caretBlinkOn)
        {
            float cx = tx + _renameCaret * _charWidth;
            ctx.FillRectangle(cx, ty, CaretWidth, _lineHeight, Tokens.Foreground);
        }
    }
}
