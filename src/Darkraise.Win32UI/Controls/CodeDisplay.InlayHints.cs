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
    // ── Inlay hints (inline annotations between tokens) ──

    private readonly List<IInlayHintProvider> _inlayProviders = [];
    private readonly Dictionary<int, List<InlayHint>> _inlayByLine = [];
    private bool _inlayDirty = true;

    /// <summary>Register an inlay-hint provider (inferred types, parameter names). Recomputed on edit.</summary>
    public void AddInlayHintProvider(IInlayHintProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _inlayProviders.Add(provider);
        _inlayDirty = true;
        Invalidate();
    }

    /// <summary>Remove all inlay-hint providers.</summary>
    public void ClearInlayHintProviders()
    {
        _inlayProviders.Clear();
        _inlayByLine.Clear();
        _inlayDirty = true;
        // Now, not at the next paint: until then the tooltip would keep the gone chip's anchor offset.
        FollowHoverHint();
        Invalidate();
    }

    /// <summary>Ask every inlay provider again on the next paint — for hints whose content changed while the text
    /// did not.</summary>
    public void InvalidateInlayHints()
    {
        _inlayDirty = true;
        Invalidate();
    }

    private void EnsureInlayHints()
    {
        if (!_inlayDirty)
            return;
        _inlayDirty = false;
        _inlayByLine.Clear();
        if (_inlayProviders.Count == 0)
        {
            FollowHoverHint();
            return;
        }
        int n = _document.LineCount;
        var ctx = new InlayHintContext
        {
            FirstLine = 0,
            LastLine = n - 1,
            Language = _language,
            LineCount = n,
            GetLine = _document.GetLine,
        };
        foreach (var provider in _inlayProviders)
        foreach (var hint in provider.GetInlayHints(ctx))
        {
            if (hint is null || (uint)hint.Line >= (uint)n)
                continue;
            if (!_inlayByLine.TryGetValue(hint.Line, out var list))
                _inlayByLine[hint.Line] = list = [];
            list.Add(hint);
        }
        // Stable: chips that share a column keep their provider order on every rebuild, which the hover relies on.
        foreach (int key in _inlayByLine.Keys.ToList())
            _inlayByLine[key] = [.. _inlayByLine[key].OrderBy(h => h.Column)];
        FollowHoverHint();
    }

    // The reserved pixel width of an inlay-hint chip (text plus optional half-cell of padding on each side).
    private float InlayWidth(InlayHint h) =>
        (h.Text.Length + (h.PaddingLeft ? 0.5f : 0f) + (h.PaddingRight ? 0.5f : 0f)) * _charWidth;

    // Extra horizontal pixels inlay hints insert before raw column `col` on `line` — added to every column→x
    // mapping so the text reflows around the chips. Returns 0 (the original behaviour) when the line has none.
    private float InlayShift(int line, int col)
    {
        if (_inlayProviders.Count == 0)
            return 0f;
        EnsureInlayHints();
        if (_inlayByLine.Count == 0 || !_inlayByLine.TryGetValue(line, out var hints))
            return 0f;
        float shift = 0f;
        foreach (var h in hints)
        {
            if (h.Column <= col)
                shift += InlayWidth(h);
            else
                break;
        }
        return shift;
    }

    private void PaintInlayHints(IDrawingContext ctx, int line, int y, int segStart, int segEnd, int segBase)
    {
        EnsureInlayHints();
        if (_inlayByLine.Count == 0 || !_inlayByLine.TryGetValue(line, out var hints))
            return;
        float right = _textX + _viewTextW;
        foreach (var (h, x, w) in ChipsOnSegment(_document.GetLine(line), hints, segStart, segEnd, segBase))
        {
            if (x + w < _textX || x > right)
                continue;
            float padL = h.PaddingLeft ? _charWidth * 0.5f : 0f;
            var (fill, ink) = InlayColors(h.Tone);
            ctx.FillRoundedRect(x + padL * 0.4f, y + 2.5f, w - padL * 0.6f, _lineHeight - 5, Tokens.RadiusSm, fill);
            ctx.DrawText(h.Text, FontFamily, _fontSize, 0, ink, x + padL, y, w, _lineHeight, 0, 1);
        }
    }

    // Each chip of one wrap segment with its screen left and reserved width. Painting and hit-testing share it, so a
    // chip is clicked and hovered exactly where it is drawn.
    private IEnumerable<(InlayHint Hint, float Left, float Width)> ChipsOnSegment(
        string s,
        List<InlayHint> hints,
        int segStart,
        int segEnd,
        int segBase
    )
    {
        float cum = 0f;
        foreach (var h in hints)
        {
            float w = InlayWidth(h);
            if (h.Column >= segStart && h.Column <= segEnd)
            {
                int visCol = VisualColumn(s, Math.Clamp(h.Column, 0, s.Length));
                yield return (h, _textX - _scrollX + (visCol - segBase) * _charWidth + cum, w);
            }
            cum += w;
        }
    }

    // A toned chip is its family's base colour on a 14% wash of the same colour (the bracket-match strength), so the
    // state reads at a glance without a second hue; the default chip keeps the muted surface it always had.
    private static (Color Fill, Color Ink) InlayColors(InlayHintTone tone)
    {
        var set = tone switch
        {
            InlayHintTone.Success => Tokens.Success,
            InlayHintTone.Warning => Tokens.Warning,
            InlayHintTone.Destructive => Tokens.Destructive,
            _ => null,
        };
        return set is null ? (Tokens.Surface3, Tokens.ForegroundMuted) : (set.Base.WithAlpha(36), set.Base);
    }

    // The hover target while the pointer rests on a chip with a tooltip; cleared by DismissHover.
    private InlayHint? _hoverHint;

    // Which of the chips sharing the hovered chip's line and column it is: several providers can put chips there.
    private int _hoverHintOrdinal;

    // How far the hover's anchor column sits right of the hovered chip's left edge; 0 for a word hover.
    private float _hoverAnchorBack;

    private int OrdinalAtColumn(InlayHint hint)
    {
        if (!_inlayByLine.TryGetValue(hint.Line, out var hints))
            return 0;
        int ordinal = 0;
        foreach (var h in hints)
        {
            if (ReferenceEquals(h, hint))
                return ordinal;
            if (h.Column == hint.Column)
                ordinal++;
        }
        return 0;
    }

    // A refresh rebuilds the hint objects under a resting pointer: follow the chip at the same position (line, column
    // and place among that column's chips), so a shown tooltip takes its new text, and drop the hover when the chip
    // or its tooltip is gone.
    private void FollowHoverHint()
    {
        if (_hoverHint is not { } old)
            return;
        InlayHint? now = null;
        if (_inlayByLine.TryGetValue(old.Line, out var list))
        {
            int seen = 0;
            foreach (var h in list)
            {
                if (h.Column != old.Column)
                    continue;
                if (seen++ == _hoverHintOrdinal)
                {
                    now = h;
                    break;
                }
            }
        }
        if (now?.Tooltip is null)
        {
            DismissHover();
            return;
        }
        _hoverHint = now;
        if (_hoverActive)
        {
            _hoverInfo = new HoverInfo { Content = now.Tooltip };
            _hoverAnchorBack = AnchorBack(now);
        }
    }

    // Column-to-x mapping counts every chip at or before the column, so the hovered chip and any later chip on the
    // same column are taken back off to put the popup at the chip's left edge.
    private float AnchorBack(InlayHint hint)
    {
        if (!_inlayByLine.TryGetValue(hint.Line, out var hints))
            return 0f;
        float back = 0f;
        bool reached = false;
        foreach (var h in hints)
        {
            if (ReferenceEquals(h, hint))
                reached = true;
            if (reached && h.Column == hint.Column)
                back += InlayWidth(h);
        }
        return back;
    }

    // Screen spans of the chips drawn on visual row `row`, with the same geometry PaintInlayHints uses.
    private List<(InlayHint Hint, float Left, float Width)> InlayHintSpans(int row)
    {
        var spans = new List<(InlayHint, float, float)>();
        if (_inlayProviders.Count == 0 || (uint)row >= (uint)VisibleRowCount() || IsLensRow(row))
            return spans;
        EnsureInlayHints();
        int line = RowToLine(row);
        if (!_inlayByLine.TryGetValue(line, out var hints))
            return spans;
        string s = _document.GetLine(line);
        int segStart = _rowStart[row];
        int segEnd = _rowEnd[row];
        int segBase = segStart == 0 ? 0 : VisualColumn(s, segStart);
        spans.AddRange(ChipsOnSegment(s, hints, segStart, segEnd, segBase));
        return spans;
    }

    private InlayHint? InlayHintAt(int x, int y)
    {
        if (_inlayProviders.Count == 0 || y < _textTop || y >= _textTop + _viewTextH || x < _textX || x >= _textX + _viewTextW)
            return null;
        int row = (y - _textTop + _scrollY) / Math.Max(1, _lineHeight);
        foreach (var (hint, left, width) in InlayHintSpans(row))
        {
            if (x >= left && x < left + width)
                return hint;
        }
        return null;
    }

    private void ShowHintHover(InlayHint hint)
    {
        if (hint.Tooltip is null || (uint)hint.Line >= (uint)_document.LineCount)
        {
            DismissHover();
            return;
        }
        _hoverActive = true;
        _hoverInfo = new HoverInfo { Content = hint.Tooltip };
        _hoverAnchorLine = hint.Line;
        _hoverAnchorStart = Math.Clamp(hint.Column, 0, _document.GetLine(hint.Line).Length);
        _hoverAnchorBack = AnchorBack(hint);
        OpenPopupMotion(_hoverMotion);
        Invalidate();
    }

    /// <summary>The chip spans on every visual row of a line, in paint order (test hook).</summary>
    internal IReadOnlyList<(float Left, float Width, int Row)> DebugInlayHintBounds(int line)
    {
        var result = new List<(float, float, int)>();
        for (int row = 0; row < VisibleRowCount(); row++)
        {
            if (RowToLine(row) != line)
                continue;
            foreach (var (_, left, width) in InlayHintSpans(row))
                result.Add((left, width, row));
        }
        return result;
    }

    /// <summary>The inlay hints on a line, in column order, as the editor holds them for painting: read through its own
    /// provider list and cache, so a provider that was never registered, or a refresh that never invalidated the cache,
    /// shows here.</summary>
    public IReadOnlyList<InlayHint> InlayHintsOn(int line)
    {
        EnsureInlayHints();
        return _inlayByLine.TryGetValue(line, out var list) ? [.. list] : [];
    }

    /// <summary>The framework suites' name for <see cref="InlayHintsOn"/> (test hook).</summary>
    internal IReadOnlyList<InlayHint> DebugInlayHints(int line) => InlayHintsOn(line);

    // ── Code lens (clickable annotation row above a line) ──

    private readonly List<ICodeLensProvider> _codeLensProviders = [];
    private readonly Dictionary<int, List<CodeLens>> _codeLensByLine = [];
    private bool _codeLensDirty = true;

    /// <summary>Register a code-lens provider; each lensed line gains a clickable annotation row above it.</summary>
    public void AddCodeLensProvider(ICodeLensProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _codeLensProviders.Add(provider);
        _codeLensDirty = true;
        _visibleDirty = true;
        Invalidate();
    }

    /// <summary>Remove all code-lens providers.</summary>
    public void ClearCodeLensProviders()
    {
        _codeLensProviders.Clear();
        _codeLensByLine.Clear();
        _codeLensDirty = true;
        _visibleDirty = true;
        Invalidate();
    }

    // Rebuild the per-line lens map. Called from EnsureVisibleLines (before the row map is built) so an added /
    // removed lens row forces a row-map rebuild. Inert — and leaves the row map untouched — with no providers.
    private void EnsureCodeLenses()
    {
        if (!_codeLensDirty)
            return;
        _codeLensDirty = false;
        bool had = _codeLensByLine.Count > 0;
        _codeLensByLine.Clear();
        if (_codeLensProviders.Count > 0)
        {
            int n = _document.LineCount;
            var ctx = new CodeLensContext
            {
                Language = _language,
                LineCount = n,
                GetLine = _document.GetLine,
            };
            foreach (var provider in _codeLensProviders)
            foreach (var lens in provider.GetCodeLenses(ctx))
            {
                if (lens is null || (uint)lens.Line >= (uint)n)
                    continue;
                if (!_codeLensByLine.TryGetValue(lens.Line, out var list))
                    _codeLensByLine[lens.Line] = list = [];
                list.Add(lens);
            }
        }
        if (had || _codeLensByLine.Count > 0)
            _visibleDirty = true; // the set of reserved annotation rows changed → rebuild the visual-row map
    }

    // A reserved code-lens annotation row is encoded in the visible-row arrays with a -1 segment start (a normal
    // text row's start is always >= 0). Such a row maps to its annotated line but holds no caret-addressable text.
    private bool IsLensRow(int row) => (uint)row < (uint)_rowStart.Count && _rowStart[row] < 0;

    private void PaintCodeLensRow(IDrawingContext ctx, int line, int y, SyntaxTheme palette)
    {
        if (!_codeLensByLine.TryGetValue(line, out var lenses) || lenses.Count == 0)
            return;
        string s = _document.GetLine(line);
        int indentCol = VisualColumn(s, LeadingWhitespace(s));
        float x = _textX - _scrollX + indentCol * _charWidth;
        float right = _textX + _viewTextW;
        for (int i = 0; i < lenses.Count; i++)
        {
            if (i > 0)
            {
                ctx.DrawText("·", FontFamily, _fontSize, 0, Tokens.ForegroundMuted, x, y, _charWidth * 2, _lineHeight, 1, 1);
                x += _charWidth * 2;
            }
            string text = lenses[i].Text;
            var color = lenses[i].Command is not null ? Tokens.Primary.Base : Tokens.ForegroundMuted;
            if (x <= right)
                ctx.DrawText(text, FontFamily, _fontSize, 2, color, x, y, right - x, _lineHeight, 0, 1);
            x += (text.Length + 1) * _charWidth;
        }
    }

    // Run the command of the lens under screen-x `x` on the annotation row for `line`.
    private void InvokeCodeLensAt(int line, int x)
    {
        if (!_codeLensByLine.TryGetValue(line, out var lenses) || lenses.Count == 0)
            return;
        string s = _document.GetLine(line);
        int indentCol = VisualColumn(s, LeadingWhitespace(s));
        float cx = _textX - _scrollX + indentCol * _charWidth;
        for (int i = 0; i < lenses.Count; i++)
        {
            if (i > 0)
                cx += _charWidth * 2;
            float w = lenses[i].Text.Length * _charWidth;
            if (x >= cx && x <= cx + w)
            {
                lenses[i].Command?.Invoke();
                return;
            }
            cx += (lenses[i].Text.Length + 1) * _charWidth;
        }
    }

    /// <summary>The code-lens labels on a line (test hook).</summary>
    internal IReadOnlyList<string> DebugCodeLenses(int line)
    {
        EnsureCodeLenses();
        if (!_codeLensByLine.TryGetValue(line, out var lenses))
            return [];
        var labels = new List<string>(lenses.Count);
        foreach (var l in lenses)
            labels.Add(l.Text);
        return labels;
    }

    /// <summary>Run the first code lens on a line, if any (test hook for the click path).</summary>
    internal void DebugInvokeCodeLens(int line)
    {
        EnsureCodeLenses();
        if (_codeLensByLine.TryGetValue(line, out var lenses) && lenses.Count > 0)
            lenses[0].Command?.Invoke();
    }
}
