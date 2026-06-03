namespace Darkraise.Win32UI.Controls;

using System.Text;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A syntax-highlighted source-code viewer and lightweight editor. Renders monospace text on a sunken
/// code surface with a pinned line-number gutter, a caret, mouse text selection, a copy button, and its
/// own virtualized vertical + horizontal scrolling. Read-only by default; set <see cref="ReadOnly"/> to
/// <c>false</c> to enable editing (typing, insert/delete, Enter).
/// </summary>
/// <remarks>
/// The control owns its viewport (rather than relying on an outer <see cref="ScrollViewer"/>) so it can
/// pin the gutter, paint only the visible lines, and host a caret that follows the scroll offset. The
/// text lives in a <see cref="CodeDocument"/> (edited via <see cref="CodeDocument.ReplaceRange"/>) and is
/// tokenized one line at a time via an <see cref="ISyntaxTokenizer"/>, with each line's end-state cached
/// — the seam for future incremental re-tokenization. Editing currently re-tokenizes the whole document
/// per change; undo/redo and incremental re-tokenization are not yet implemented.
/// </remarks>
public class CodeDisplay : Control, IScrollable
{
    // ── Layout constants ──
    private const int BorderW = 1;
    private const int TopPad = 6;
    private const int BottomPad = 6;
    private const int GutterLeftPad = 10;
    private const int GutterRightPad = 12;
    private const int TextLeftPad = 10;
    private const int ScrollbarSize = 10;
    private const int ScrollbarMinThumb = 24;
    private const int CopyBtnSize = 28;
    private const int CopyBtnMargin = 8;
    private const int CopyIconSize = 16;
    private const int CaretWidth = 2;

    private readonly CodeDocument _document = new();
    private CodeLanguage _language = CodeLanguage.PlainText;
    private SyntaxTheme? _customTheme;
    private string _fontFamily = "Consolas";
    private float _fontSize = 13f;
    private int _tabSize = 4;
    private bool _showLineNumbers = true;

    // Per-line cache. _lineEndStates[i] is the tokenizer carry-state AFTER line i — the seam an
    // editor uses to re-tokenize only from the first line whose start-state changed.
    private List<CodeToken>[] _lineTokens = [];
    private TokenizerState[] _lineEndStates = [];
    private int _maxLineCols;
    private bool _tokensDirty = true;

    // Metrics (monospace).
    private float _charWidth;
    private int _lineHeight;
    private bool _metricsDirty = true;

    // Scroll offsets (pixels).
    private int _scrollX;
    private int _scrollY;

    // Resolved layout from the last paint (shared with input handlers so coordinates match).
    private Rectangle _contentRect;
    private int _gutterW;
    private int _textX;
    private int _textTop;
    private int _viewTextW;
    private int _viewTextH;
    private bool _vbar;
    private bool _hbar;
    private int _maxScrollX;
    private int _maxScrollY;

    // Selection (raw line/column).
    private int _anchorLine,
        _anchorCol,
        _caretLine,
        _caretCol;
    private bool _hasSelection;
    private bool _selecting;

    // Sticky visual column for vertical caret movement (Up/Down/PageUp/PageDown preserve it).
    private int _desiredCol;

    // True while CodeDisplay is editing its own document, so OnDocumentChanged keeps the caret/scroll
    // (the reset there is only for an external full-text replacement via Code/SetText).
    private bool _editing;

    // Scrollbar drag.
    private bool _draggingV,
        _draggingH;
    private int _dragStart,
        _dragStartScroll;

    // Copy button.
    private bool _copyHover;
    private bool _copied;

    public CodeDisplay()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.IBeam;
        _document.Changed += OnDocumentChanged;
    }

    // ── Public API ──

    /// <summary>The source code shown. Replacing it resets scroll, selection, and re-tokenizes.</summary>
    public string Code
    {
        get => _document.Text;
        set => _document.SetText(value);
    }

    /// <summary>The language used for syntax highlighting.</summary>
    public CodeLanguage Language
    {
        get => _language;
        set
        {
            if (_language == value)
                return;
            _language = value;
            _tokensDirty = true;
            Invalidate();
        }
    }

    /// <summary>A custom palette, or <c>null</c> to follow the active light/dark theme.</summary>
    public SyntaxTheme? SyntaxTheme
    {
        get => _customTheme;
        set
        {
            _customTheme = value;
            Invalidate();
        }
    }

    /// <summary>Show the left line-number gutter (default true).</summary>
    public bool ShowLineNumbers
    {
        get => _showLineNumbers;
        set
        {
            if (_showLineNumbers == value)
                return;
            _showLineNumbers = value;
            Invalidate();
        }
    }

    /// <summary>Show the top-right copy-to-clipboard button (default true).</summary>
    public bool ShowCopyButton { get; set; } = true;

    /// <summary>
    /// When true (the default) the control is a read-only viewer. Set to false to enable editing:
    /// typing inserts text, Backspace/Delete remove it, and Enter splits the line.
    /// </summary>
    public bool ReadOnly { get; set; } = true;

    /// <summary>Number of spaces a tab character expands to (default 4).</summary>
    public int TabSize
    {
        get => _tabSize;
        set
        {
            value = Math.Max(1, value);
            if (_tabSize == value)
                return;
            _tabSize = value;
            _tokensDirty = true;
            Invalidate();
        }
    }

    /// <summary>Monospace font family (default <c>Consolas</c>).</summary>
    public string FontFamily
    {
        get => _fontFamily;
        set
        {
            value = string.IsNullOrWhiteSpace(value) ? "Consolas" : value;
            if (_fontFamily == value)
                return;
            _fontFamily = value;
            _metricsDirty = true;
            Invalidate();
        }
    }

    /// <summary>Font size in DIPs (default 13).</summary>
    public float FontSize
    {
        get => _fontSize;
        set
        {
            value = Math.Clamp(value, 6f, 96f);
            if (Math.Abs(_fontSize - value) < 0.01f)
                return;
            _fontSize = value;
            _metricsDirty = true;
            Invalidate();
        }
    }

    private SyntaxTheme Palette => _customTheme ?? SyntaxTheme.ForTheme(ThemeManager.Theme);

    // ── Box model ──

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceSunken,
            BorderColor = Tokens.Border,
            BorderWidth = BorderW,
            Radius = new CornerRadius(Tokens.RadiusMd),
            ClipChildren = true,
        };

    // ── Measurement / layout ──

    public override Size MeasureOverride(Size available)
    {
        EnsureMetrics();
        EnsureTokens();

        int gutterW = GutterWidth();
        int desiredW = gutterW + TextLeftPad + (int)Math.Ceiling(_maxLineCols * _charWidth) + ScrollbarSize + BorderW * 2;
        int desiredH = _document.LineCount * _lineHeight + TopPad + BottomPad + BorderW * 2;

        int w =
            HasExplicitWidth ? Width
            : available.Width is > 0 and < int.MaxValue / 2 ? Math.Min(desiredW, available.Width)
            : desiredW;
        int h =
            HasExplicitHeight ? Height
            : available.Height is > 0 and < int.MaxValue / 2 ? Math.Min(desiredH, available.Height)
            : desiredH;
        return new Size(w, h);
    }

    private int GutterWidth()
    {
        if (!_showLineNumbers)
            return 0;
        int digits = Math.Max(2, _document.LineCount.ToString().Length);
        return (int)Math.Ceiling(digits * _charWidth) + GutterLeftPad + GutterRightPad;
    }

    private Rectangle InnerBox() => new(BorderW, BorderW, Math.Max(0, Width - BorderW * 2), Math.Max(0, Height - BorderW * 2));

    private static bool Contains(Rectangle r, int x, int y) => x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    private void UpdateLayout(Rectangle content)
    {
        _contentRect = content;
        int lineCount = _document.LineCount;
        _gutterW = GutterWidth();
        _textX = content.X + _gutterW + TextLeftPad;
        _textTop = content.Y + TopPad;

        int contentPixelW = (int)Math.Ceiling(_maxLineCols * _charWidth);
        int contentPixelH = lineCount * _lineHeight;

        int viewW0 = content.X + content.Width - _textX;
        int viewH0 = content.Height - TopPad - BottomPad;

        _vbar = contentPixelH > viewH0;
        _hbar = contentPixelW > viewW0 - (_vbar ? ScrollbarSize : 0);
        _viewTextW = Math.Max(0, viewW0 - (_vbar ? ScrollbarSize : 0));
        _viewTextH = Math.Max(0, viewH0 - (_hbar ? ScrollbarSize : 0));
        if (!_vbar && contentPixelH > _viewTextH)
        {
            _vbar = true;
            _viewTextW = Math.Max(0, _viewTextW - ScrollbarSize);
        }

        _maxScrollX = Math.Max(0, contentPixelW - _viewTextW);
        _maxScrollY = Math.Max(0, contentPixelH - _viewTextH);
        _scrollX = Math.Clamp(_scrollX, 0, _maxScrollX);
        _scrollY = Math.Clamp(_scrollY, 0, _maxScrollY);
    }

    private void EnsureMetrics()
    {
        if (!_metricsDirty && _charWidth > 0)
            return;
        var (w, h) = DWriteTextMeasurer.Instance.MeasureText("0", _fontFamily, _fontSize, 0);
        _charWidth = w > 0 ? w : _fontSize * 0.6f;
        _lineHeight = Math.Max((int)Math.Ceiling(h), (int)Math.Ceiling(_fontSize * 1.3f));
        _metricsDirty = false;
    }

    private void EnsureTokens()
    {
        if (!_tokensDirty)
            return;

        var tokenizer = SyntaxTokenizers.For(_language);
        int n = _document.LineCount;
        _lineTokens = new List<CodeToken>[n];
        _lineEndStates = new TokenizerState[n];
        _maxLineCols = 1;

        var state = default(TokenizerState);
        for (int i = 0; i < n; i++)
        {
            string line = _document.GetLine(i);
            var list = new List<CodeToken>();
            try
            {
                tokenizer.Tokenize(line, ref state, list);
            }
            catch
            {
                // A misbehaving tokenizer must never break rendering — fall back to plain text.
                list.Clear();
                if (line.Length > 0)
                    list.Add(new CodeToken(0, line.Length, TokenKind.Default));
            }
            _lineTokens[i] = list;
            _lineEndStates[i] = state;
            _maxLineCols = Math.Max(_maxLineCols, VisualColumn(line, line.Length));
        }
        _tokensDirty = false;
    }

    // ── Tab-aware column math (monospace ⇒ exact, no DirectWrite hit-testing needed) ──

    private int VisualColumn(string line, int rawIndex)
    {
        int col = 0;
        int end = Math.Min(rawIndex, line.Length);
        for (int i = 0; i < end; i++)
            col += line[i] == '\t' ? _tabSize - col % _tabSize : 1;
        return col;
    }

    private int RawIndexFromVisualColumn(string line, int targetCol)
    {
        int col = 0;
        for (int i = 0; i < line.Length; i++)
        {
            if (col >= targetCol)
                return i;
            col += line[i] == '\t' ? _tabSize - col % _tabSize : 1;
        }
        return line.Length;
    }

    // ── Painting ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        EnsureMetrics();
        EnsureTokens();
        UpdateLayout(contentArea);

        int lineCount = _document.LineCount;
        var palette = Palette;

        int firstLine = Math.Max(0, _scrollY / _lineHeight);
        int lastLine = Math.Min(lineCount - 1, (_scrollY + _viewTextH) / _lineHeight);

        // Text region (clipped so long lines and selection never bleed into the gutter/scrollbars).
        if (_viewTextW > 0 && _viewTextH > 0)
        {
            ctx.SetClip(_textX, _textTop, _viewTextW, _viewTextH);
            for (int line = firstLine; line <= lastLine; line++)
            {
                int y = _textTop - _scrollY + line * _lineHeight;
                PaintSelection(ctx, line, y, palette);
                PaintLine(ctx, line, y, palette);
            }
            if (IsFocused && _caretLine >= firstLine && _caretLine <= lastLine)
            {
                int cy = _textTop - _scrollY + _caretLine * _lineHeight;
                float cx = _textX - _scrollX + VisualColumn(_document.GetLine(_caretLine), _caretCol) * _charWidth;
                ctx.FillRectangle(cx, cy, CaretWidth, _lineHeight, palette.Default);
            }
            ctx.ResetClip();
        }

        // Gutter (pinned — unaffected by horizontal scroll).
        if (_showLineNumbers && _gutterW > 0)
        {
            ctx.SetClip(contentArea.X, contentArea.Y, _gutterW, contentArea.Height);
            int numRight = contentArea.X + _gutterW - GutterRightPad;
            int numLeft = contentArea.X + GutterLeftPad;
            for (int line = firstLine; line <= lastLine; line++)
            {
                int y = _textTop - _scrollY + line * _lineHeight;
                bool active = _hasSelection && line == _caretLine;
                ctx.DrawText(
                    (line + 1).ToString(),
                    _fontFamily,
                    _fontSize,
                    0,
                    active ? palette.GutterActive : palette.Gutter,
                    numLeft,
                    y,
                    numRight - numLeft,
                    _lineHeight,
                    hAlign: 2,
                    vAlign: 1
                );
            }
            ctx.ResetClip();

            // Subtle separator between gutter and text.
            ctx.FillRectangle(contentArea.X + _gutterW, contentArea.Y, 1, contentArea.Height, Tokens.BorderSubtle);
        }
    }

    private void PaintLine(IDrawingContext ctx, int lineIndex, int y, SyntaxTheme palette)
    {
        string line = _document.GetLine(lineIndex);
        var tokens = _lineTokens[lineIndex];
        int rawPos = 0;
        int visCol = 0;
        float right = _textX + _viewTextW;

        foreach (var t in tokens)
        {
            for (int i = rawPos; i < t.Start && i < line.Length; i++)
                visCol += line[i] == '\t' ? _tabSize - visCol % _tabSize : 1;
            rawPos = t.Start;

            float x = _textX - _scrollX + visCol * _charWidth;
            int runCols = t.Length; // tokens never contain tabs (whitespace is not tokenized)
            float runW = runCols * _charWidth;

            if (x + runW >= _textX && x <= right && t.Start >= 0 && t.End <= line.Length && t.Length > 0)
            {
                string text = line.Substring(t.Start, t.Length);
                int style = t.Kind is TokenKind.Comment or TokenKind.DocComment ? 2 : 0; // italic comments
                ctx.DrawText(text, _fontFamily, _fontSize, style, palette.Resolve(t.Kind), x, y, right - x, _lineHeight, 0, 1);
            }

            visCol += runCols;
            rawPos = t.End;
        }
    }

    private void PaintSelection(IDrawingContext ctx, int lineIndex, int y, SyntaxTheme palette)
    {
        if (!_hasSelection)
            return;
        var (sL, sC, eL, eC) = OrderedSelection();
        if (lineIndex < sL || lineIndex > eL)
            return;

        string line = _document.GetLine(lineIndex);
        int startCol = lineIndex == sL ? sC : 0;
        int endCol = lineIndex == eL ? eC : line.Length;
        int vStart = VisualColumn(line, startCol);
        int vEnd = VisualColumn(line, endCol);

        float x = _textX - _scrollX + vStart * _charWidth;
        float w = (vEnd - vStart) * _charWidth;
        if (lineIndex < eL)
            w += _charWidth * 0.4f; // hint that the trailing newline is part of the selection
        ctx.FillRectangle(x, y, w, _lineHeight, palette.Selection);
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_vbar)
            PaintVScrollbar(ctx);
        if (_hbar)
            PaintHScrollbar(ctx);
        if (ShowCopyButton)
            PaintCopyButton(ctx);
    }

    private Color ThumbColor(bool dragging) =>
        dragging
            ? Tokens.ForegroundMuted
            : new Color(Tokens.ForegroundMuted.R, Tokens.ForegroundMuted.G, Tokens.ForegroundMuted.B, 150);

    private void PaintVScrollbar(IDrawingContext ctx)
    {
        int contentH = _document.LineCount * _lineHeight;
        if (contentH <= _viewTextH)
            return;
        int trackX = _contentRect.X + _contentRect.Width - ScrollbarSize;
        int trackY = _textTop;
        int thumbH = Math.Max(ScrollbarMinThumb, (int)((double)_viewTextH * _viewTextH / contentH));
        int space = _viewTextH - thumbH;
        int thumbY = _maxScrollY > 0 ? trackY + (int)((double)_scrollY / _maxScrollY * space) : trackY;
        ctx.FillRoundedRect(trackX + 1, thumbY, ScrollbarSize - 2, thumbH, (ScrollbarSize - 2) / 2f, ThumbColor(_draggingV));
    }

    private void PaintHScrollbar(IDrawingContext ctx)
    {
        int contentW = (int)Math.Ceiling(_maxLineCols * _charWidth);
        if (contentW <= _viewTextW)
            return;
        int trackY = _contentRect.Y + _contentRect.Height - ScrollbarSize;
        int trackX = _textX;
        int thumbW = Math.Max(ScrollbarMinThumb, (int)((double)_viewTextW * _viewTextW / contentW));
        int space = _viewTextW - thumbW;
        int thumbX = _maxScrollX > 0 ? trackX + (int)((double)_scrollX / _maxScrollX * space) : trackX;
        ctx.FillRoundedRect(thumbX, trackY + 1, thumbW, ScrollbarSize - 2, (ScrollbarSize - 2) / 2f, ThumbColor(_draggingH));
    }

    private Rectangle CopyButtonRect()
    {
        int bx = _contentRect.X + _contentRect.Width - CopyBtnSize - CopyBtnMargin - (_vbar ? ScrollbarSize : 0);
        int by = _contentRect.Y + CopyBtnMargin;
        return new Rectangle(bx, by, CopyBtnSize, CopyBtnSize);
    }

    private void PaintCopyButton(IDrawingContext ctx)
    {
        var r = CopyButtonRect();
        var bg = _copyHover ? Tokens.Surface3 : Tokens.Surface2;
        ctx.FillRoundedRectWithBorder(r.X, r.Y, r.Width, r.Height, Tokens.RadiusSm, bg, Tokens.Border, 1f);

        var kind = _copied ? IconKind.Check : IconKind.Copy;
        var color =
            _copied ? Tokens.Success.Base
            : _copyHover ? Tokens.Foreground
            : Tokens.ForegroundMuted;
        float ix = r.X + (r.Width - CopyIconSize) / 2f;
        float iy = r.Y + (r.Height - CopyIconSize) / 2f;
        IconPainter.Stroke(ctx, kind, ix, iy, CopyIconSize, color, 2f);
    }

    // ── Input ──

    private void EnsureInputLayout()
    {
        EnsureMetrics();
        EnsureTokens();
        if (_contentRect.Width <= 0 || _contentRect.Height <= 0)
            UpdateLayout(InnerBox());
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        EnsureInputLayout();

        if (_selecting)
        {
            (_caretLine, _caretCol) = PositionFromPoint(x, y);
            _hasSelection = _caretLine != _anchorLine || _caretCol != _anchorCol;
            _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
            Invalidate();
            return;
        }
        if (_draggingV)
        {
            DragVTo(y);
            return;
        }
        if (_draggingH)
        {
            DragHTo(x);
            return;
        }

        bool overCopy = ShowCopyButton && Contains(CopyButtonRect(), x, y);
        if (overCopy != _copyHover)
        {
            _copyHover = overCopy;
            if (!overCopy)
                _copied = false;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;
        EnsureInputLayout();

        if (ShowCopyButton && Contains(CopyButtonRect(), x, y))
        {
            CopyAll();
            return;
        }

        if (_vbar && x >= _contentRect.X + _contentRect.Width - ScrollbarSize && y >= _textTop && y <= _textTop + _viewTextH)
        {
            _draggingV = true;
            _dragStart = y;
            _dragStartScroll = _scrollY;
            CaptureMouse();
            return;
        }
        if (_hbar && y >= _contentRect.Y + _contentRect.Height - ScrollbarSize && x >= _textX && x <= _textX + _viewTextW)
        {
            _draggingH = true;
            _dragStart = x;
            _dragStartScroll = _scrollX;
            CaptureMouse();
            return;
        }

        (_anchorLine, _anchorCol) = PositionFromPoint(x, y);
        (_caretLine, _caretCol) = (_anchorLine, _anchorCol);
        _hasSelection = false;
        _selecting = true;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        CaptureMouse();
        Invalidate();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;
        if (_selecting || _draggingV || _draggingH)
            ReleaseMouseCapture();
        _selecting = false;
        _draggingV = false;
        _draggingH = false;
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_copyHover || _copied)
        {
            _copyHover = false;
            _copied = false;
            Invalidate();
        }
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        Invalidate(); // show the caret
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        Invalidate(); // hide the caret
    }

    protected internal override void OnChar(char c)
    {
        // Printable text only; editing keys (backspace, delete, enter) are handled in HandleKey.
        if (ReadOnly || c < ' ' || c == (char)127)
            return;
        InsertText(c.ToString());
    }

    protected internal override void OnKeyDown(int keyCode)
    {
        bool ctrl = (NativeMethods.GetKeyState(0x11) & 0x8000) != 0;
        bool shift = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0;
        HandleKey(keyCode, ctrl, shift);
    }

    /// <summary>Key handling split from the Win32 modifier read so caret navigation is unit-testable.</summary>
    internal void HandleKey(int keyCode, bool ctrl, bool shift)
    {
        EnsureInputLayout();
        int last = _document.LineCount - 1;

        switch (keyCode)
        {
            case 0x43 when ctrl: // Ctrl+C — copy
                CopySelectionOrAll();
                return;
            case 0x41 when ctrl: // Ctrl+A — select all
                SelectAll();
                return;

            case 0x08 when !ReadOnly: // Backspace
                DeleteSelectionOrChar(forward: false);
                return;
            case 0x2E when !ReadOnly: // Delete
                DeleteSelectionOrChar(forward: true);
                return;
            case 0x0D when !ReadOnly: // Enter
                InsertText("\n");
                return;

            case 0x25: // Left
                if (ctrl)
                {
                    var (l, c) = PrevWord(_caretLine, _caretCol);
                    MoveCaret(l, c, shift);
                }
                else if (!shift && _hasSelection)
                {
                    var (sL, sC, _, _) = OrderedSelection();
                    MoveCaret(sL, sC, false);
                }
                else
                {
                    var (l, c) = StepLeft(_caretLine, _caretCol);
                    MoveCaret(l, c, shift);
                }
                return;

            case 0x27: // Right
                if (ctrl)
                {
                    var (l, c) = NextWord(_caretLine, _caretCol);
                    MoveCaret(l, c, shift);
                }
                else if (!shift && _hasSelection)
                {
                    var (_, _, eL, eC) = OrderedSelection();
                    MoveCaret(eL, eC, false);
                }
                else
                {
                    var (l, c) = StepRight(_caretLine, _caretCol);
                    MoveCaret(l, c, shift);
                }
                return;

            case 0x26: // Up
                MoveVertical(-1, shift);
                return;
            case 0x28: // Down
                MoveVertical(1, shift);
                return;
            case 0x21: // PageUp
                MoveVertical(-VisibleLineCount(), shift);
                return;
            case 0x22: // PageDown
                MoveVertical(VisibleLineCount(), shift);
                return;

            case 0x24: // Home
                MoveCaret(ctrl ? 0 : _caretLine, 0, shift);
                return;
            case 0x23: // End
                if (ctrl)
                    MoveCaret(last, _document.GetLine(last).Length, shift);
                else
                    MoveCaret(_caretLine, _document.GetLine(_caretLine).Length, shift);
                return;
        }
    }

    // ── Scrolling ──

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        EnsureInputLayout();
        if (horizontal)
        {
            if (_maxScrollX <= 0)
                return false;
            int amt = (int)Math.Round((double)delta / 120 * 3 * _charWidth);
            int next = Math.Clamp(_scrollX - amt, 0, _maxScrollX);
            if (next == _scrollX)
                return false;
            _scrollX = next;
            Invalidate();
            return true;
        }
        if (_maxScrollY <= 0)
            return false;
        int amtY = (int)Math.Round((double)delta / 120 * 3 * _lineHeight);
        int nextY = Math.Clamp(_scrollY - amtY, 0, _maxScrollY);
        if (nextY == _scrollY)
            return false;
        _scrollY = nextY;
        Invalidate();
        return true;
    }

    // ── Caret navigation ──

    /// <summary>Current caret line (0-based). Read-only introspection for tests and future editor APIs.</summary>
    internal int CaretLine => _caretLine;

    /// <summary>Current caret column (0-based raw character index).</summary>
    internal int CaretColumn => _caretCol;

    /// <summary>Whether a non-empty selection currently exists.</summary>
    internal bool HasSelection => _hasSelection;

    /// <summary>The selected text, or empty when there is no selection.</summary>
    internal string SelectedText => _hasSelection ? ExtractSelection() : string.Empty;

    private int VisibleLineCount() => Math.Max(1, _viewTextH / Math.Max(1, _lineHeight));

    private void MoveCaret(int line, int col, bool extend, bool updateDesired = true)
    {
        int lc = _document.LineCount;
        _caretLine = Math.Clamp(line, 0, lc - 1);
        _caretCol = Math.Clamp(col, 0, _document.GetLine(_caretLine).Length);
        if (!extend)
        {
            _anchorLine = _caretLine;
            _anchorCol = _caretCol;
        }
        _hasSelection = _anchorLine != _caretLine || _anchorCol != _caretCol;
        if (updateDesired)
            _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
    }

    private void MoveVertical(int deltaLines, bool extend)
    {
        int target = Math.Clamp(_caretLine + deltaLines, 0, _document.LineCount - 1);
        int col = RawIndexFromVisualColumn(_document.GetLine(target), _desiredCol);
        MoveCaret(target, col, extend, updateDesired: false);
    }

    private (int Line, int Col) StepLeft(int line, int col)
    {
        if (col > 0)
            return (line, col - 1);
        if (line > 0)
            return (line - 1, _document.GetLine(line - 1).Length);
        return (0, 0);
    }

    private (int Line, int Col) StepRight(int line, int col)
    {
        int len = _document.GetLine(line).Length;
        if (col < len)
            return (line, col + 1);
        if (line < _document.LineCount - 1)
            return (line + 1, 0);
        return (line, len);
    }

    private (int Line, int Col) PrevWord(int line, int col)
    {
        if (col == 0)
            return StepLeft(line, col);
        string s = _document.GetLine(line);
        int i = col;
        while (i > 0 && char.IsWhiteSpace(s[i - 1]))
            i--;
        while (i > 0 && IsWordChar(s[i - 1]))
            i--;
        return (line, i == col ? Math.Max(0, col - 1) : i);
    }

    private (int Line, int Col) NextWord(int line, int col)
    {
        string s = _document.GetLine(line);
        if (col >= s.Length)
            return StepRight(line, col);
        int i = col;
        while (i < s.Length && IsWordChar(s[i]))
            i++;
        while (i < s.Length && char.IsWhiteSpace(s[i]))
            i++;
        return (line, i == col ? Math.Min(s.Length, col + 1) : i);
    }

    private static bool IsWordChar(char ch) => char.IsLetterOrDigit(ch) || ch == '_';

    private void EnsureCaretVisible()
    {
        if (_lineHeight <= 0 || _charWidth <= 0)
            return;

        int top = _caretLine * _lineHeight;
        if (top < _scrollY)
            _scrollY = top;
        else if (top + _lineHeight > _scrollY + _viewTextH)
            _scrollY = top + _lineHeight - _viewTextH;

        int cx = (int)(VisualColumn(_document.GetLine(_caretLine), _caretCol) * _charWidth);
        int margin = (int)(_charWidth * 2);
        if (cx - margin < _scrollX)
            _scrollX = cx - margin;
        else if (cx + margin > _scrollX + _viewTextW)
            _scrollX = cx + margin - _viewTextW;

        // Clamp against freshly-computed content extents (an edit may have changed line count / width).
        int maxY = Math.Max(0, _document.LineCount * _lineHeight - _viewTextH);
        int maxX = Math.Max(0, (int)Math.Ceiling(_maxLineCols * _charWidth) - _viewTextW);
        _scrollX = Math.Clamp(_scrollX, 0, maxX);
        _scrollY = Math.Clamp(_scrollY, 0, maxY);
    }

    // ── Editing ──

    private void InsertText(string text)
    {
        if (ReadOnly || string.IsNullOrEmpty(text))
            return;
        var (sL, sC, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        _editing = true;
        var (l, c) = _document.ReplaceRange(sL, sC, eL, eC, text);
        _editing = false;
        _hasSelection = false;
        EnsureMetrics();
        EnsureTokens();
        MoveCaret(l, c, false);
    }

    private void DeleteSelectionOrChar(bool forward)
    {
        if (ReadOnly)
            return;
        int sL,
            sC,
            eL,
            eC;
        if (_hasSelection)
        {
            (sL, sC, eL, eC) = OrderedSelection();
        }
        else if (forward)
        {
            (sL, sC) = (_caretLine, _caretCol);
            (eL, eC) = StepRight(_caretLine, _caretCol);
            if (sL == eL && sC == eC)
                return; // caret at end of document
        }
        else
        {
            (eL, eC) = (_caretLine, _caretCol);
            (sL, sC) = StepLeft(_caretLine, _caretCol);
            if (sL == eL && sC == eC)
                return; // caret at start of document
        }
        _editing = true;
        var (l, c) = _document.ReplaceRange(sL, sC, eL, eC, "");
        _editing = false;
        _hasSelection = false;
        EnsureMetrics();
        EnsureTokens();
        MoveCaret(l, c, false);
    }

    private void DragVTo(int y)
    {
        int contentH = _document.LineCount * _lineHeight;
        int thumbH = Math.Max(ScrollbarMinThumb, (int)((double)_viewTextH * _viewTextH / Math.Max(1, contentH)));
        int space = _viewTextH - thumbH;
        if (space > 0 && _maxScrollY > 0)
        {
            double ratio = (double)_maxScrollY / space;
            _scrollY = Math.Clamp(_dragStartScroll + (int)((y - _dragStart) * ratio), 0, _maxScrollY);
            Invalidate();
        }
    }

    private void DragHTo(int x)
    {
        int contentW = (int)Math.Ceiling(_maxLineCols * _charWidth);
        int thumbW = Math.Max(ScrollbarMinThumb, (int)((double)_viewTextW * _viewTextW / Math.Max(1, contentW)));
        int space = _viewTextW - thumbW;
        if (space > 0 && _maxScrollX > 0)
        {
            double ratio = (double)_maxScrollX / space;
            _scrollX = Math.Clamp(_dragStartScroll + (int)((x - _dragStart) * ratio), 0, _maxScrollX);
            Invalidate();
        }
    }

    // ── Selection helpers ──

    private (int Line, int Col) PositionFromPoint(int x, int y)
    {
        int lineCount = _document.LineCount;
        int line = Math.Clamp((y - _textTop + _scrollY) / Math.Max(1, _lineHeight), 0, lineCount - 1);
        float relX = x - _textX + _scrollX;
        int visCol = relX <= 0 ? 0 : (int)Math.Round(relX / _charWidth);
        int col = RawIndexFromVisualColumn(_document.GetLine(line), visCol);
        return (line, col);
    }

    private (int sL, int sC, int eL, int eC) OrderedSelection()
    {
        if (_anchorLine < _caretLine || (_anchorLine == _caretLine && _anchorCol <= _caretCol))
            return (_anchorLine, _anchorCol, _caretLine, _caretCol);
        return (_caretLine, _caretCol, _anchorLine, _anchorCol);
    }

    private void SelectAll()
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
    }

    private string ExtractSelection()
    {
        var (sL, sC, eL, eC) = OrderedSelection();
        if (sL == eL)
            return Clamp(_document.GetLine(sL), sC, eC);

        var sb = new StringBuilder();
        string first = _document.GetLine(sL);
        sb.Append(first[Math.Min(sC, first.Length)..]);
        sb.Append('\n');
        for (int i = sL + 1; i < eL; i++)
        {
            sb.Append(_document.GetLine(i));
            sb.Append('\n');
        }
        string lastLine = _document.GetLine(eL);
        sb.Append(lastLine[..Math.Min(eC, lastLine.Length)]);
        return sb.ToString();

        static string Clamp(string s, int a, int b)
        {
            a = Math.Clamp(a, 0, s.Length);
            b = Math.Clamp(b, 0, s.Length);
            return s[a..b];
        }
    }

    // ── Copy ──

    private void CopyAll()
    {
        CodeClipboard.SetText(_document.Text);
        _copied = true;
        Invalidate();
    }

    private void CopySelectionOrAll() => CodeClipboard.SetText(_hasSelection ? ExtractSelection() : _document.Text);

    // ── Capture ──

    private void CaptureMouse()
    {
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
        else
            NativeMethods.SetCapture(Handle);
    }

    private void ReleaseMouseCapture()
    {
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        else
            NativeMethods.ReleaseCapture();
    }

    // ── Lifecycle ──

    private void OnDocumentChanged()
    {
        _tokensDirty = true;
        if (!_editing)
        {
            // External full-text replacement (Code/SetText): reset the view and caret.
            _scrollX = 0;
            _scrollY = 0;
            _hasSelection = false;
            _anchorLine = _anchorCol = _caretLine = _caretCol = 0;
            _desiredCol = 0;
        }
        if (!HasExplicitWidth || !HasExplicitHeight)
            RequestHostLayout();
        Invalidate();
    }

    protected internal override void OnResize()
    {
        base.OnResize();
        Invalidate();
    }

    private void RequestHostLayout()
    {
        Control? current = Parent;
        while (current is not null)
        {
            if (!current.IsVisualNode)
            {
                if (current is ContainerControl host)
                    host.PerformLayout();
                return;
            }
            current = current.Parent;
        }
        OwnerWindow?.PerformLayout();
    }

    protected override void OnDisposing()
    {
        _document.Changed -= OnDocumentChanged;
        base.OnDisposing();
    }
}
