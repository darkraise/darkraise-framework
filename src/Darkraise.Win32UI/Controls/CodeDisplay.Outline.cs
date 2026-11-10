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
    // ── Outline & breadcrumbs ──

    /// <summary>Register a custom document-symbol provider (the first to return a non-empty outline wins).</summary>
    public void AddDocumentSymbolProvider(IDocumentSymbolProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _symbolProviders.Add(provider);
        MarkSymbolsDirty();
    }

    /// <summary>Remove all document-symbol providers (including the built-in indentation outline).</summary>
    public void ClearDocumentSymbolProviders()
    {
        _symbolProviders.Clear();
        MarkSymbolsDirty();
    }

    /// <summary>
    /// Raised when the outline goes stale: on every <see cref="InvalidateDocumentSymbols"/>, and when an edit, a
    /// language change or a provider change dirties an outline that has been read since it last went stale. It
    /// builds nothing; a handler reads <see cref="DocumentSymbols"/> or <see cref="SymbolsAt"/> when it wants
    /// the new tree.
    /// </summary>
    /// <remarks>
    /// Raised from inside an edit, before the edit has moved the caret, so a handler that rebuilds should defer
    /// its read. Until something reads the outline again, further edits raise nothing.
    /// </remarks>
    public event Action? DocumentSymbolsChanged;

    /// <summary>
    /// Mark the outline stale so the next read asks the providers again — for a provider whose answer changes
    /// without an edit, such as a background parse that has just landed. Repaints the breadcrumb bar and raises
    /// <see cref="DocumentSymbolsChanged"/>; the outline is rebuilt on the next read, not here.
    /// </summary>
    public void InvalidateDocumentSymbols()
    {
        _symbolsDirty = true;
        if (_showBreadcrumbs)
            Invalidate();
        DocumentSymbolsChanged?.Invoke();
    }

    // Edits arrive per keystroke, and per caret in a multi-caret edit; raising only on the clean-to-stale
    // transition tells a subscriber once per outline it has read instead of once per character.
    private void MarkSymbolsDirty()
    {
        if (_symbolsDirty)
            return;
        _symbolsDirty = true;
        DocumentSymbolsChanged?.Invoke();
    }

    /// <summary>The document outline (symbol tree) from the active provider.</summary>
    public IReadOnlyList<DocumentSymbol> DocumentSymbols
    {
        get
        {
            EnsureSymbols();
            return _symbols;
        }
    }

    /// <summary>Show a thin breadcrumb bar of the caret's enclosing scope at the top of the editor (default false).</summary>
    public bool ShowBreadcrumbs
    {
        get => _showBreadcrumbs;
        set
        {
            if (_showBreadcrumbs == value)
                return;
            _showBreadcrumbs = value;
            InvalidateAndRelayout();
        }
    }

    /// <summary>
    /// The enclosing scope chain (outermost → innermost) for a line — the breadcrumb path. At each level the
    /// symbol with the smallest span holding the line wins (the first of equal spans), because one symbol's span
    /// may overlap a sibling's: a class that runs to its last out-of-line method also covers a function declared
    /// between two of those methods, and on that function's lines the function is the scope.
    /// </summary>
    public IReadOnlyList<DocumentSymbol> SymbolsAt(int line)
    {
        EnsureSymbols();
        var chain = new List<DocumentSymbol>();
        var level = _symbols;
        while (level.Count > 0)
        {
            DocumentSymbol? pick = null;
            foreach (var sym in level)
                if (
                    line >= sym.Line
                    && line <= sym.EndLine
                    && (pick is null || sym.EndLine - sym.Line < pick.EndLine - pick.Line)
                )
                    pick = sym;
            if (pick is null)
                break;
            chain.Add(pick);
            level = pick.Children;
        }
        return chain;
    }

    private void EnsureSymbols()
    {
        if (!_symbolsDirty)
            return;
        _symbolsDirty = false;
        _symbols = [];
        if (_symbolProviders.Count == 0)
            return;
        var ctx = new SymbolContext
        {
            Language = _language,
            LineCount = _document.LineCount,
            GetLine = _document.GetLine,
        };
        foreach (var provider in _symbolProviders)
        {
            var syms = provider.GetSymbols(ctx);
            if (syms is { Count: > 0 })
            {
                _symbols = syms;
                break; // first non-empty outline wins
            }
        }
    }

    private static void FlattenSymbols(
        IReadOnlyList<DocumentSymbol> syms,
        int depth,
        List<(DocumentSymbol Symbol, int Depth)> output
    )
    {
        if (depth > 100)
            return; // guard against a cyclic / pathologically deep tree from a custom provider
        foreach (var s in syms)
        {
            output.Add((s, depth));
            FlattenSymbols(s.Children, depth + 1, output);
        }
    }

    /// <summary>Open the Go-to-Symbol quick-pick (VS Code Ctrl+Shift+O).</summary>
    public void ShowGoToSymbol()
    {
        EnsureInputLayout();
        DismissCompletion(); // only one overlay owns keyboard input at a time
        DismissHover();
        DismissSignature();
        EnsureSymbols();
        var flat = new List<(DocumentSymbol, int)>();
        FlattenSymbols(_symbols, 0, flat);
        if (flat.Count == 0)
            return;
        _symbolPickerActive = true;
        _symbolPickerFilter = "";
        _symbolPickerIndex = 0;
        RefreshSymbolPicker();
        OpenPopupMotion(_symbolPickerMotion);
        Invalidate();
        RaiseStateChanged();
    }

    private void RequestGoToSymbol()
    {
        if (GoToSymbolRequested is { } handler)
            handler();
        else
            ShowGoToSymbol();
    }

    private void RefreshSymbolPicker()
    {
        EnsureSymbols(); // use fresh symbols even if the document changed since the picker opened
        var flat = new List<(DocumentSymbol, int)>();
        FlattenSymbols(_symbols, 0, flat);
        if (_symbolPickerFilter.Length == 0)
        {
            _symbolPickerItems = flat;
        }
        else
        {
            _symbolPickerItems = [];
            foreach (var t in flat)
                if (t.Item1.Name.Contains(_symbolPickerFilter, StringComparison.OrdinalIgnoreCase))
                    _symbolPickerItems.Add(t);
        }
        if (_symbolPickerIndex >= _symbolPickerItems.Count)
            _symbolPickerIndex = 0;
    }

    private void MoveSymbolPicker(int delta)
    {
        if (_symbolPickerItems.Count == 0)
            return;
        _symbolPickerIndex = (_symbolPickerIndex + delta + _symbolPickerItems.Count) % _symbolPickerItems.Count;
        Invalidate();
    }

    private void AcceptSymbolPicker()
    {
        if (!_symbolPickerActive)
            return;
        bool valid = _symbolPickerIndex >= 0 && _symbolPickerIndex < _symbolPickerItems.Count;
        var picked = valid ? _symbolPickerItems[_symbolPickerIndex].Symbol : null;
        DismissSymbolPicker();
        if (picked is not null)
        {
            int line = Math.Clamp(picked.Line, 0, _document.LineCount - 1);
            MoveCaret(line, Math.Clamp(picked.Column, 0, _document.GetLine(line).Length), false);
        }
    }

    private void DismissSymbolPicker()
    {
        if (!_symbolPickerActive)
            return;
        _symbolPickerActive = false;
        ClosePopupMotion(_symbolPickerMotion); // _symbolPickerItems linger for PaintSymbolPicker through the fade
        Invalidate();
        RaiseStateChanged();
    }

    private static (string Glyph, ThemeColorRole Role) SymbolGlyphRole(SymbolKind kind) =>
        kind switch
        {
            SymbolKind.Namespace => ("N", ThemeColorRole.Type),
            SymbolKind.Class => ("C", ThemeColorRole.Type),
            SymbolKind.Interface => ("I", ThemeColorRole.Type),
            SymbolKind.Enum => ("E", ThemeColorRole.Constant),
            SymbolKind.Struct => ("S", ThemeColorRole.Type),
            SymbolKind.Method => ("M", ThemeColorRole.Function),
            SymbolKind.Function => ("F", ThemeColorRole.Function),
            SymbolKind.Constructor => ("C", ThemeColorRole.Function),
            SymbolKind.Property => ("P", ThemeColorRole.Property),
            SymbolKind.Field => ("F", ThemeColorRole.Variable),
            SymbolKind.Variable => ("V", ThemeColorRole.Variable),
            _ => ("·", ThemeColorRole.Muted),
        };

    private enum ThemeColorRole
    {
        Type,
        Function,
        Property,
        Variable,
        Constant,
        Muted,
    }

    private Color SymbolColor(ThemeColorRole role)
    {
        var p = Palette;
        return role switch
        {
            ThemeColorRole.Type => p.Type,
            ThemeColorRole.Function => p.Function,
            ThemeColorRole.Property => p.Function, // code.md nine-hue collapse: Property -> Function
            ThemeColorRole.Variable => p.Variable,
            ThemeColorRole.Constant => p.Number, // code.md nine-hue collapse: Constant -> Number
            _ => Tokens.ForegroundMuted,
        };
    }

    private void PaintSymbolPicker(IDrawingContext ctx)
    {
        const int maxVisible = 10;
        int count = _symbolPickerItems.Count;
        int listRows = Math.Min(maxVisible, Math.Max(1, count));
        int boxW = Math.Min((int)(_contentRect.Width * 0.7f), 540);
        int boxH = (listRows + 1) * _lineHeight + 8;
        int px = _contentRect.X + (_contentRect.Width - boxW) / 2;
        int py = _contentRect.Y + 8;

        uint motionState = ctx.SaveState();
        ApplyPopupMotion(ctx, _symbolPickerMotion, px, py);
        PaintPopupChrome(ctx, px, py, boxW, boxH, Tokens.RadiusLg);
        string filterText = _symbolPickerFilter.Length == 0 ? "Go to symbol…" : _symbolPickerFilter;
        ctx.DrawText(
            filterText,
            FontFamily,
            _fontSize,
            0,
            _symbolPickerFilter.Length == 0 ? Tokens.ForegroundMuted : Tokens.Foreground,
            px + 8,
            py + 4,
            boxW - 16,
            _lineHeight,
            0,
            1
        );
        ctx.FillRectangle(px + 4, py + _lineHeight + 2, boxW - 8, 1, Tokens.BorderSubtle);

        if (count == 0)
        {
            ctx.DrawText(
                "No symbols",
                FontFamily,
                _fontSize,
                0,
                Tokens.ForegroundMuted,
                px + 8,
                py + _lineHeight + 4,
                boxW - 16,
                _lineHeight,
                0,
                1
            );
            ctx.RestoreState(motionState);
            return;
        }
        int start = Math.Clamp(_symbolPickerIndex - maxVisible / 2, 0, Math.Max(0, count - maxVisible));
        int shown = Math.Min(maxVisible, count - start);
        for (int i = 0; i < shown; i++)
        {
            int idx = start + i;
            var (sym, depth) = _symbolPickerItems[idx];
            int iy = py + _lineHeight + 4 + i * _lineHeight;
            if (idx == _symbolPickerIndex)
                ctx.FillRectangle(px + 2, iy, boxW - 4, _lineHeight, Tokens.SelectionFill);
            int gx = px + 8 + depth * (int)(_charWidth * 1.5f);
            var (glyph, role) = SymbolGlyphRole(sym.Kind);
            ctx.DrawText(glyph, FontFamily, _fontSize, 0, SymbolColor(role), gx, iy, (int)(_charWidth * 1.8f), _lineHeight, 0, 1);
            int nameX = gx + (int)(_charWidth * 2);
            ctx.DrawText(
                sym.Name,
                FontFamily,
                _fontSize,
                0,
                Tokens.Foreground,
                nameX,
                iy,
                px + boxW - nameX - 8,
                _lineHeight,
                0,
                1
            );
        }
        ctx.RestoreState(motionState);
    }

    private void PaintBreadcrumbs(IDrawingContext ctx, Rectangle contentArea)
    {
        int barY = contentArea.Y;
        ctx.FillRectangle(contentArea.X, barY, contentArea.Width, BreadcrumbHeight, Tokens.Surface2);
        ctx.FillRectangle(contentArea.X, barY + BreadcrumbHeight - 1, contentArea.Width, 1, Tokens.BorderSubtle);
        var chain = SymbolsAt(_caretLine);
        int x = contentArea.X + 8;
        int ty = barY + (BreadcrumbHeight - _lineHeight) / 2;
        if (chain.Count == 0)
        {
            ctx.DrawText("—", FontFamily, _fontSize, 0, Tokens.ForegroundMuted, x, ty, 40, _lineHeight, 0, 1);
            return;
        }
        for (int i = 0; i < chain.Count; i++)
        {
            var (glyph, role) = SymbolGlyphRole(chain[i].Kind);
            ctx.DrawText(glyph, FontFamily, _fontSize, 0, SymbolColor(role), x, ty, (int)(_charWidth * 1.6f), _lineHeight, 0, 1);
            x += (int)(_charWidth * 1.8f);
            int nameW = (int)(chain[i].Name.Length * _charWidth);
            ctx.DrawText(chain[i].Name, FontFamily, _fontSize, 0, Tokens.Foreground, x, ty, nameW, _lineHeight, 0, 1);
            x += nameW + 4;
            if (i < chain.Count - 1)
            {
                ctx.DrawText(
                    "›",
                    FontFamily,
                    _fontSize,
                    0,
                    Tokens.ForegroundMuted,
                    x,
                    ty,
                    (int)(_charWidth * 1.5f),
                    _lineHeight,
                    0,
                    1
                );
                x += (int)(_charWidth * 1.5f) + 4;
            }
        }
    }

    private const int BreadcrumbHeight = 24;

    /// <summary>The flattened Go-to-Symbol items (test hook).</summary>
    internal IReadOnlyList<string> DebugSymbolPickerItems()
    {
        var names = new List<string>(_symbolPickerItems.Count);
        foreach (var t in _symbolPickerItems)
            names.Add(t.Symbol.Name);
        return names;
    }

    /// <summary>Whether the Go-to-Symbol quick-pick is shown (test hook).</summary>
    internal bool DebugSymbolPickerActive => _symbolPickerActive;

    /// <summary>The Go-to-Symbol picker's Pop motion state (test hook).</summary>
    internal PopupMotion.MotionState DebugSymbolPickerMotionState => _symbolPickerMotion.State;

    /// <summary>The breadcrumb scope-name chain for a line (test hook).</summary>
    internal IReadOnlyList<string> DebugBreadcrumb(int line)
    {
        var names = new List<string>();
        foreach (var s in SymbolsAt(line))
            names.Add(s.Name);
        return names;
    }
}
