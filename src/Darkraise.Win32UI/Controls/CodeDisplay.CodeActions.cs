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
    // ── Shared multi-edit primitive ──

    /// <summary>
    /// Apply several text edits as a single undoable unit. Edits are committed bottom-to-top so an earlier
    /// edit never shifts the recorded position of a later one; the caret is left at the end of the top-most
    /// edit. Collapses any multi-cursor state. No-op when read-only or the set is empty.
    /// </summary>
    public void ApplyEdits(System.Collections.Generic.IReadOnlyList<CodeTextEdit> edits)
    {
        if (ReadOnly || edits is null || edits.Count == 0)
            return;
        EnsureInputLayout();
        _secondaryCarets.Clear();
        var ordered = new List<CodeTextEdit>(edits);
        ordered.Sort((a, b) => -ComparePos(a.StartLine, a.StartColumn, b.StartLine, b.StartColumn));
        using var unit = OpenEditUnit();
        BeginEditGroup();
        int caretL = _caretLine,
            caretC = _caretCol;
        foreach (var e in ordered)
        {
            var (l, c) = ApplyGroupedEdit(e.StartLine, e.StartColumn, e.ResolvedEndLine, e.ResolvedEndColumn, e.NewText ?? "");
            caretL = l; // the last applied edit is the top-most one, so the caret ends there
            caretC = c;
        }
        EndEditGroup();
        _hasSelection = false;
        _coalesceBroken = true;
        MoveCaret(caretL, caretC, false);
    }

    // ── Quick fixes / code actions (lightbulb, Ctrl+.) ──

    private readonly List<ICodeActionProvider> _codeActionProviders = [];
    private bool _codeActionMenuActive;
    private List<CodeAction> _codeActionItems = [];
    private int _codeActionIndex;
    private int _codeActionLine,
        _codeActionCol; // anchor (caret) the menu was opened for
    private readonly PopupMotion _codeActionMotion = new();
    private List<CodeAction> _lightbulbActions = [];
    private (int Line, int Col, int Gen, int Providers, int Diags) _codeActionsCacheKey = (-1, -1, -1, -1, -1);
    private bool _lightbulbHover;
    private const int LightbulbSize = 16;

    /// <summary>Register a quick-fix / refactor provider, queried for the caret position (lightbulb / Ctrl+.).</summary>
    public void AddCodeActionProvider(ICodeActionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _codeActionProviders.Add(provider);
        _codeActionsCacheKey = (-1, -1, -1, -1, -1);
        Invalidate();
    }

    /// <summary>Remove all code-action providers.</summary>
    public void ClearCodeActionProviders()
    {
        _codeActionProviders.Clear();
        DismissCodeActions();
        _lightbulbActions = [];
        _codeActionsCacheKey = (-1, -1, -1, -1, -1);
        Invalidate();
    }

    // Gather (and cache) the actions offered at the caret. Cheap to call repeatedly — only re-queries when the
    // caret, document, provider set, or diagnostics change.
    private void EnsureCodeActions()
    {
        var key = (_caretLine, _caretCol, _docGeneration, _codeActionProviders.Count, _diagnostics.Count);
        if (_codeActionsCacheKey == key)
            return;
        _codeActionsCacheKey = key;
        _lightbulbActions = GatherCodeActions();
    }

    private List<CodeAction> GatherCodeActions()
    {
        var result = new List<CodeAction>();
        if (_codeActionProviders.Count == 0 || ReadOnly)
            return result;
        var diagnostics = new List<Diagnostic>();
        for (int i = FirstDiagnosticIndex(_caretLine); i < _diagnostics.Count && _diagnostics[i].Line == _caretLine; i++)
            if (Covers(_diagnostics[i], _caretCol))
                diagnostics.Add(_diagnostics[i]);
        var (sL, sC, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        var ctx = new CodeActionContext
        {
            Line = _caretLine,
            Column = _caretCol,
            LineText = _document.GetLine(_caretLine),
            Language = _language,
            LineCount = _document.LineCount,
            GetLine = _document.GetLine,
            Diagnostics = diagnostics,
            HasSelection = _hasSelection,
            SelectionStartLine = sL,
            SelectionStartColumn = sC,
            SelectionEndLine = eL,
            SelectionEndColumn = eC,
        };
        foreach (var provider in _codeActionProviders)
        foreach (var action in provider.GetCodeActions(ctx))
            if (action is not null)
                result.Add(action);
        return result;
    }

    /// <summary>Whether a lightbulb is currently offered at the caret (test hook).</summary>
    internal bool DebugLightbulbVisible
    {
        get
        {
            EnsureCodeActions();
            return _lightbulbActions.Count > 0;
        }
    }

    /// <summary>The titles of the actions currently offered at the caret (test hook).</summary>
    internal IReadOnlyList<string> DebugCodeActions()
    {
        var menu = _codeActionMenuActive ? _codeActionItems : (EnsureCodeActionsAndReturn());
        var titles = new List<string>(menu.Count);
        foreach (var a in menu)
            titles.Add(a.Title);
        return titles;
    }

    private List<CodeAction> EnsureCodeActionsAndReturn()
    {
        EnsureCodeActions();
        return _lightbulbActions;
    }

    /// <summary>Whether the code-action menu is open (test hook).</summary>
    internal bool DebugCodeActionMenuActive => _codeActionMenuActive;

    /// <summary>The highlighted code-action index (test hook).</summary>
    internal int DebugCodeActionIndex => _codeActionIndex;

    /// <summary>Open the quick-fix / code-action menu for the caret (VS Code Ctrl+.). No-op with no actions.</summary>
    public void ShowCodeActions()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        EnsureCodeActions();
        if (_lightbulbActions.Count == 0)
        {
            DismissCodeActions();
            return;
        }
        DismissCompletion();
        _codeActionMenuActive = true;
        _codeActionItems = new List<CodeAction>(_lightbulbActions);
        _codeActionIndex = 0;
        _codeActionLine = _caretLine;
        _codeActionCol = _caretCol;
        OpenPopupMotion(_codeActionMotion);
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Dismiss the code-action menu.</summary>
    public void DismissCodeActions()
    {
        if (!_codeActionMenuActive)
            return;
        _codeActionMenuActive = false;
        ClosePopupMotion(_codeActionMotion); // _codeActionItems linger for PaintCodeActionMenu through the fade
        Invalidate();
        RaiseStateChanged();
    }

    private void MoveCodeActionSelection(int delta)
    {
        if (!_codeActionMenuActive || _codeActionItems.Count == 0)
            return;
        _codeActionIndex = (_codeActionIndex + delta + _codeActionItems.Count) % _codeActionItems.Count;
        Invalidate();
    }

    /// <summary>Apply the highlighted code action (its edits, then its command). No-op when the menu is closed.</summary>
    public void AcceptCodeAction()
    {
        if (!_codeActionMenuActive || _codeActionIndex < 0 || _codeActionIndex >= _codeActionItems.Count)
            return;
        var action = _codeActionItems[_codeActionIndex];
        DismissCodeActions();
        if (action.Edits.Count > 0)
            ApplyEdits(action.Edits);
        action.Invoke?.Invoke();
    }

    // The lightbulb glyph's rectangle: in the gutter at the caret line, or at the text left edge when the
    // gutter is hidden. Returns an empty rect when no lightbulb is shown.
    private Rectangle LightbulbRect()
    {
        if (!_lightbulbVisibleNow || !IsLineVisible(_caretLine))
            return new Rectangle(0, 0, 0, 0);
        int ly = LineYCol(_caretLine, 0) + (_lineHeight - LightbulbSize) / 2;
        int lx = _showLineNumbers && _gutterW > 0 ? _contentRect.X + 2 : _textX + 1;
        return new Rectangle(lx, ly, LightbulbSize, LightbulbSize);
    }

    private bool _lightbulbVisibleNow;

    private void PaintLightbulb(IDrawingContext ctx)
    {
        EnsureCodeActions();
        _lightbulbVisibleNow = !ReadOnly && IsFocused && _lightbulbActions.Count > 0 && !_codeActionMenuActive;
        if (!_lightbulbVisibleNow || !IsLineVisible(_caretLine))
            return;
        var r = LightbulbRect();
        if (r.Width <= 0)
            return;
        var color = _lightbulbHover ? Tokens.Warning.Base : Tokens.ForegroundMuted;
        IconPainter.Stroke(ctx, IconKind.Lightbulb, r.X, r.Y, LightbulbSize, color, 1.2f);
    }

    private void PaintCodeActionMenu(IDrawingContext ctx)
    {
        int count = _codeActionItems.Count;
        if (count == 0)
            return;
        const int maxVisible = 9;
        int itemH = _lineHeight + 2;
        int start = Math.Clamp(_codeActionIndex - maxVisible / 2, 0, Math.Max(0, count - maxVisible));
        int shown = Math.Min(maxVisible, count - start);

        int glyphW = (int)(_charWidth * 1.8f);
        int maxLabel = 1;
        for (int i = start; i < start + shown; i++)
            maxLabel = Math.Max(maxLabel, _codeActionItems[i].Title.Length);
        int boxW = Math.Clamp(glyphW + (int)(maxLabel * _charWidth) + 20, (int)(_charWidth * 16), 520);
        int boxH = shown * itemH + 4;

        int px = (int)ColX(_codeActionLine, _codeActionCol);
        int py = LineYCol(_codeActionLine, _codeActionCol) + _lineHeight;
        if (py + boxH > _contentRect.Y + _contentRect.Height)
            py = LineYCol(_codeActionLine, _codeActionCol) - boxH;
        ClampPopup(ref px, ref py, ref boxW, boxH);

        uint motionState = ctx.SaveState();
        ApplyPopupMotion(ctx, _codeActionMotion, px, py);
        // code.md is silent on the code-action menu's own radius; RadiusMd matches signature help /
        // hover / diff peek, the other popups without an explicit code.md radius row.
        PaintPopupChrome(ctx, px, py, boxW, boxH, Tokens.RadiusMd);
        int labelX = px + 6 + glyphW;
        int labelW = Math.Max(0, boxW - glyphW - 14);
        for (int i = 0; i < shown; i++)
        {
            int idx = start + i;
            var item = _codeActionItems[idx];
            int iy = py + 2 + i * itemH;
            if (idx == _codeActionIndex)
                ctx.FillRectangle(px + 2, iy, boxW - 4, itemH, Tokens.SelectionFill);
            ctx.DrawText("○", FontFamily, _fontSize, 0, CodeActionGlyphColor(item.Kind), px + 6, iy, glyphW, itemH, 0, 1);
            ctx.DrawText(item.Title, FontFamily, _fontSize, 0, Tokens.Foreground, labelX, iy, labelW, itemH, 0, 1);
        }
        ctx.RestoreState(motionState);
    }

    private static Color CodeActionGlyphColor(CodeActionKind kind) =>
        kind switch
        {
            CodeActionKind.QuickFix => Tokens.Warning.Base,
            CodeActionKind.Refactor => Tokens.Primary.Base,
            _ => Tokens.ForegroundMuted,
        };

    /// <summary>The code-action menu's Pop motion state (test hook).</summary>
    internal PopupMotion.MotionState DebugCodeActionMotionState => _codeActionMotion.State;
}
