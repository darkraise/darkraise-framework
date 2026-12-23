namespace Darkraise.Win32UI.Controls;

using System;
using System.Globalization;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Multi-line text input — mirrors the web template's <c>&lt;Textarea&gt;</c>. Hosts an offscreen
/// native multi-line EDIT (subclass of <see cref="TextBox"/>) that owns all text layout — wrap,
/// caret, and selection — while Direct2D paints the visible lines on top so theming stays in our
/// control. The EDIT is queried for layout via <c>EM_*</c> messages, so wrapping and hit-testing
/// stay in sync without re-implementing the wrap algorithm.
/// </summary>
/// <remarks>
/// Features: word wrap, top-aligned multi-line rendering, per-line caret and selection, vertical
/// scroll (mouse wheel + shared <see cref="ScrollbarPainter"/> thumb), auto-grow rows, an optional
/// character counter, a drag-resize grip, and Ctrl+Enter submit (plain Enter inserts a newline).
/// </remarks>
public class Textarea : TextBox, IScrollable
{
    private readonly ScrollbarPainter _vbar = new(horizontal: false);

    private int _rows = 3;
    private int _minRows = 2;
    private int _maxRows = 10;
    private bool _autoGrow;
    private bool _showCounter;
    private TextareaResize _resize = TextareaResize.None;

    private float _lineHeight;
    private int _arrangedRows = -1;

    // Drag state — at most one of these is active at a time.
    private bool _scrollDragging;
    private bool _resizing;
    private int _resizeStartCursorY;
    private int _resizeStartHeight;

    public Textarea()
    {
        // No explicit Height: the Rows-based default (3 rows) drives MeasureOverride.
    }

    /// <summary>Initial visible rows when no explicit <see cref="Control.Height"/> is set. Default 3.</summary>
    public int Rows
    {
        get => _rows;
        set
        {
            _rows = Math.Max(1, value);
            RequestHostLayout();
        }
    }

    /// <summary>Grow the height to fit content between <see cref="MinRows"/> and <see cref="MaxRows"/>.</summary>
    public bool AutoGrow
    {
        get => _autoGrow;
        set
        {
            if (_autoGrow == value)
                return;
            _autoGrow = value;
            RequestHostLayout();
        }
    }

    /// <summary>Lower bound for <see cref="AutoGrow"/>. Default 2.</summary>
    public int MinRows
    {
        get => _minRows;
        set
        {
            _minRows = Math.Max(1, value);
            if (_maxRows < _minRows)
                _maxRows = _minRows;
            RequestHostLayout();
        }
    }

    /// <summary>Upper bound for <see cref="AutoGrow"/>; content past it scrolls. Default 10.</summary>
    public int MaxRows
    {
        get => _maxRows;
        set
        {
            _maxRows = Math.Max(_minRows, value);
            RequestHostLayout();
        }
    }

    /// <summary>Show an inline character counter (<c>n</c> or <c>n / max</c> when MaxLength is set).</summary>
    public bool ShowCounter
    {
        get => _showCounter;
        set
        {
            if (_showCounter == value)
                return;
            _showCounter = value;
            RequestHostLayout();
        }
    }

    /// <summary>
    /// Whether a bottom-right grip lets the user drag the height. Ignored while
    /// <see cref="AutoGrow"/> is on — a self-sizing field cannot be manually resized.
    /// </summary>
    public TextareaResize Resize
    {
        get => _resize;
        set
        {
            if (_resize == value)
                return;
            _resize = value;
            Invalidate();
        }
    }

    /// <summary>Number of display lines (wrapped), as the native EDIT counts them.</summary>
    public int LineCount
    {
        get
        {
            if (NativeEditHandle != IntPtr.Zero)
                return Math.Max(
                    1,
                    (int)NativeMethods.SendMessage(NativeEditHandle, NativeConstants.EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero)
                );
            var t = Text;
            if (string.IsNullOrEmpty(t))
                return 1;
            int n = 1;
            foreach (var c in t)
                if (c == '\n')
                    n++;
            return n;
        }
    }

    protected override bool IsMultiline => true;

    protected override uint BuildEditStyle()
    {
        // Multi-line, word-wrapping (no ES_AUTOHSCROLL), vertically auto-scrolling. We paint our own
        // scrollbar, so no WS_VSCROLL. ES_WANTRETURN lets a plain Enter insert a newline.
        uint style =
            NativeConstants.WS_CHILD
            | NativeConstants.WS_VISIBLE
            | NativeConstants.ES_MULTILINE
            | NativeConstants.ES_LEFT
            | NativeConstants.ES_AUTOVSCROLL
            | NativeConstants.ES_WANTRETURN;
        if (IsReadOnly)
            style |= NativeConstants.ES_READONLY;
        return style;
    }

    // ── Public convenience API ──

    /// <summary>Append text to the end of the value and scroll it into view.</summary>
    public void AppendText(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;
        Text += text;
        ScrollToEnd();
    }

    /// <summary>Scroll so the last line is visible.</summary>
    public void ScrollToEnd()
    {
        if (NativeEditHandle == IntPtr.Zero)
            return;
        NativeMethods.SendMessage(NativeEditHandle, NativeConstants.EM_LINESCROLL, IntPtr.Zero, (IntPtr)LineCount);
        Invalidate();
    }

    /// <summary>Select the entire value.</summary>
    public void SelectAll()
    {
        if (NativeEditHandle == IntPtr.Zero)
            return;
        NativeMethods.SendMessage(NativeEditHandle, NativeConstants.EM_SETSEL, IntPtr.Zero, (IntPtr)(-1));
        Invalidate();
    }

    /// <summary>Clear the value.</summary>
    public void Clear() => Text = "";

    // ── Test seams (no HWND/message loop needed) ──

    internal float LineHeightOverrideForTest { get; set; }

    // Stands in for the first line a native EDIT shows, which a headless field has none to tell.
    internal int? FirstLineForTest { get; set; }

    // A never-shown EDIT keeps its native caret at 0,0 whatever the selection, so a headless test supplies the point.
    internal POINT? CaretPointForTest { get; set; }

    internal void SetTextForTest(string s) => Text = s;

    internal bool EffectiveResizeEnabledForTest => Resize == TextareaResize.Vertical && !AutoGrow;

    /// <summary>Test seam: whether the text overflows the region paint lays it out in (no EDIT is needed to read it).</summary>
    internal bool ContentOverflowsForTest => ContentOverflows();

    /// <summary>Test seam: the scrollbar track the paint and a press both read.</summary>
    internal Rectangle ScrollbarTrackForTest => ScrollbarTrack(PaintedArea());

    /// <summary>
    /// Test seam mirroring <see cref="Core.InputRouter.CursorWindowPositionForTests"/>: the resize
    /// drag reads the LIVE screen cursor via <c>GetCursorPos</c>, which a test cannot pin — a
    /// physical mouse move between OnMouseDown and OnMouseMove would shift the measured delta.
    /// </summary>
    internal int? CursorScreenYForTests { get; set; }

    private int CursorScreenY()
    {
        if (CursorScreenYForTests is { } forced)
            return forced;
        InputState.GetCursorPos(out var pt);
        return pt.Y;
    }

    /// <summary>Counter string: <c>n</c>, or <c>n / max</c> when a non-zero MaxLength is given.</summary>
    internal static string FormatCounter(int len, int maxLength) =>
        maxLength > 0 ? $"{len} / {maxLength}" : len.ToString(CultureInfo.CurrentCulture);

    // ── Geometry ──

    private int Border => HostText is null ? 1 : 0;
    private int PadX => HostText is null ? Tokens.SpacingSm + 1 : 0;
    private int PadTop => HostText is null ? Tokens.SpacingSm : 0;
    private int CounterStripHeight => ShowCounter ? (int)Tokens.FontSizeSm + 8 : 0;

    private float LineHeight =>
        LineHeightOverrideForTest > 0 ? LineHeightOverrideForTest
        : HostText is { LineHeight: > 0 } host ? host.LineHeight
        : TextHeight;

    // The height of a line of the font itself.
    private float TextHeight
    {
        get
        {
            if (_lineHeight <= 0)
            {
                float h = ThemeRenderer.MeasureText("Mg", TextFontFamily, TextFontSize).Height;
                _lineHeight = h > 0 ? h : TextFontSize * 1.4f;
            }
            return _lineHeight;
        }
    }

    /// <summary>
    /// The box <see cref="OnPaintContent"/> receives: the content box, which the renderer hands a visual node and
    /// <see cref="TextBox"/>'s own HWND paint path now paints into as well.
    /// </summary>
    private Rectangle PaintedArea() => LocalContentBox();

    /// <summary>The text region inside border/padding, above the counter strip.</summary>
    private (float X, float Y, float W, float H) TextRegion(Rectangle area)
    {
        float x = area.X + Border + PadX;
        float y = area.Y + Border + PadTop;
        float w = area.Width - 2 * (Border + PadX);
        int bottomInset = Border + (ShowCounter ? CounterStripHeight : PadTop);
        float h = area.Height - (Border + PadTop) - bottomInset;
        return (x, y, Math.Max(0, w), Math.Max(0, h));
    }

    private Rectangle ScrollbarTrack(Rectangle area)
    {
        var (_, ty, _, th) = TextRegion(area);
        return new Rectangle(area.Right - ScrollbarPainter.StripWidth, (int)ty, ScrollbarPainter.StripWidth, (int)th);
    }

    private static Rectangle ResizeGripRect(Rectangle area) => new(area.Right - 16, area.Bottom - 16, 16, 16);

    private bool ContentOverflows()
    {
        var (_, _, _, th) = TextRegion(PaintedArea());
        return LineCount * LineHeight > th + 0.5f;
    }

    // ── Sizing ──

    public override Size MeasureOverride(Size available)
    {
        // 360 is the bordered default width; Padding widens it rather than narrowing the text.
        int w = HasExplicitWidth ? AuthoredWidth : Math.Min(360 + Padding.Horizontal, available.Width);
        if (HasExplicitHeight)
            return new Size(w, AuthoredHeight);

        int rows = Math.Max(1, AutoGrow ? Math.Clamp(LineCount, MinRows, MaxRows) : Rows);
        _arrangedRows = rows;
        // The border is already counted by Border (TextRegion insets it), so only Padding is added here.
        float h = rows * LineHeight + 2 * Border + 2 * PadTop + CounterStripHeight + Padding.Vertical;
        return new Size(w, (int)Math.Ceiling(h));
    }

    private void MaybeAutoGrow()
    {
        if (!AutoGrow)
            return;
        int rows = Math.Clamp(LineCount, MinRows, MaxRows);
        if (rows != _arrangedRows)
        {
            _arrangedRows = rows;
            RequestHostLayout();
        }
    }

    protected override void RepositionEditInWindow()
    {
        if (NativeEditHandle == IntPtr.Zero || Width <= 0 || Height <= 0)
            return;

        var (_, _, w, h) = TextRegion(PaintedArea());
        // Size the EDIT a hair narrower than the painted text width so its wrap never produces a
        // line that the D2D draw would clip on the trailing edge. Kept offscreen — D2D paints it.
        // Its font has a whole pixel size, which wraps like a host's fractional one at a width in proportion.
        float scale = HostText is null ? 1 : MathF.Round(TextFontSize) / TextFontSize;
        int innerW = Math.Max(1, (int)(w * scale) - 2);
        // It scrolls by its own font's lines: as many of them fit as a host's do, and half a one to spare.
        if (HostText is not null)
            h = (RowsThatFit + 0.5f) * ThemeRenderer.MeasureText("Mg", TextFontFamily, MathF.Round(TextFontSize)).Height;
        int innerH = Math.Max(1, (int)h);
        NativeMethods.MoveWindow(NativeEditHandle, -9999, -9999, innerW, innerH, false);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        _lineHeight = 0;
        RequestHostLayout();
    }

    private protected override void OnTextFontChanged()
    {
        base.OnTextFontChanged();
        _lineHeight = 0;
        RequestHostLayout();
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        var result = base.HandleMessage(msg, wParam, lParam);
        if (msg == NativeConstants.WM_COMMAND && unchecked((short)((long)wParam >> 16)) == NativeConstants.EN_CHANGE)
            MaybeAutoGrow();
        return result;
    }

    // ── Rendering ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var (x, y, width, height) = TextRegion(contentArea);
        ctx.SetClip(x, y, width, height);
        try
        {
            PaintText(ctx, contentArea);
        }
        finally
        {
            ctx.ResetClip();
        }

        PaintScrollbar(ctx, contentArea, LineCount, LineHeight);
        PaintCounter(ctx, contentArea);
        PaintResizeGrip(ctx, contentArea);
    }

    private void PaintText(IDrawingContext ctx, Rectangle contentArea)
    {
        float fontSize = TextFontSize;
        int fontStyle = TextFontStyle;
        float lineH = LineHeight;
        var (tx, ty, tw, th) = TextRegion(contentArea);

        // Placeholder — top-left, multi-line.
        if (string.IsNullOrEmpty(Text) && !IsFocused && !string.IsNullOrEmpty(Placeholder))
        {
            ThemeRenderer.DrawText(
                ctx,
                Placeholder,
                Tokens.ForegroundSubtle,
                tx,
                ty,
                tw,
                th,
                fontSize,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 0,
                wordWrap: true
            );
            return;
        }

        var edit = NativeEditHandle;
        if (edit == IntPtr.Zero)
        {
            // Pre-handle fallback: wrap the raw value so something sensible shows before the EDIT exists.
            int align = HostText is { } look ? (int)(look.Align * 2) : 0;
            ctx.DrawText(Text, TextFontFamily, fontSize, fontStyle, TextColor, tx, ty, tw, th, align, 0, wordWrap: true);
            return;
        }

        int first = FirstVisibleLine(edit);
        int lineCount = LineCount;

        // Selection — the caret rides the moving end.
        int selStart = 0,
            selEnd = 0;
        bool hasSel = false;
        int caretChar = 0;
        if (IsFocused)
        {
            unsafe
            {
                int s = 0,
                    e = 0;
                NativeMethods.SendMessage(edit, NativeConstants.EM_GETSEL, (IntPtr)(&s), (IntPtr)(&e));
                selStart = s;
                selEnd = e;
            }
            hasSel = selStart != selEnd;
            caretChar = hasSel ? MovingSelectionEnd(edit, selStart, selEnd) : selEnd;
        }
        int lo = Math.Min(selStart, selEnd);
        int hi = Math.Max(selStart, selEnd);

        // Draw visible lines: of a field over a host's text, as tall as a web page makes it, only those the host shows.
        (float above, float below) = HostText is not null && Parent is { } parent ? (-Y, parent.Height - Y) : (ty, ty + th);
        (int start, int end) = VisibleRows(lineCount - first, lineH, ty, Math.Max(ty, above), Math.Min(ty + th, below));
        for (int row = first + start; row < first + end; row++)
        {
            float ly = ty + (row - first) * lineH;

            int lineStart = (int)NativeMethods.SendMessage(edit, NativeConstants.EM_LINEINDEX, (IntPtr)row, IntPtr.Zero);
            if (lineStart < 0)
                break;
            int lineLen = (int)NativeMethods.SendMessage(edit, NativeConstants.EM_LINELENGTH, (IntPtr)lineStart, IntPtr.Zero);
            string line = GetEditLine(row, lineLen);
            float lx = tx + AlignOffset(ctx, line, tw);

            // Selection fill is a translucent rectangle drawn BEHIND the text in one pass — never
            // redraw a recolored substring on top (that double-draws the glyphs and ghosts).
            if (hasSel)
                PaintLineSelection(ctx, line, lineStart, lineLen, lo, hi, lx, ly, lineH, fontSize, TextFontFamily, fontStyle);

            // A host's line height leaves its space half above and half below the text, as CSS does.
            int vAlign = HostText is null ? 0 : 1;
            ctx.DrawText(line, TextFontFamily, fontSize, fontStyle, TextColor, lx, ly, tw, lineH, 0, vAlign);
        }

        // Caret. Its position is kept even while the blink hides it or a selection replaces it: the IME anchors there.
        if (IsFocused && CaretRect(ctx, edit, caretChar, first, tx, ty, tw, th, lineH, fontSize) is { } caret)
        {
            UpdateImeCaret(caret);
            if (!hasSel && (OwnerWindow?.CaretBlinkVisible ?? true))
                ctx.FillRectangle(caret.X, caret.Y, caret.Width, caret.Height, TextColor);
        }
    }

    /// <summary>
    /// Paints the <see cref="Darkraise.Win32UI.Theming.ThemeTokens.TextSelectionFill"/> rectangle for one visual line's
    /// selected run, behind the glyphs — the caller draws the line's text exactly once, on top.
    /// </summary>
    internal static void PaintLineSelection(
        IDrawingContext ctx,
        string line,
        int lineStart,
        int lineLen,
        int lo,
        int hi,
        float tx,
        float ly,
        float lineH,
        float fontSize,
        string? fontFamily = null,
        int fontStyle = 0
    )
    {
        fontFamily ??= Tokens.FontFamily;
        int lineEnd = lineStart + lineLen;
        if (hi <= lineStart || lo > lineEnd)
            return;

        int s = Math.Clamp(lo - lineStart, 0, line.Length);
        int e = Math.Clamp(hi - lineStart, 0, line.Length);

        float xs = s > 0 ? ctx.MeasureText(line[..s], fontFamily, fontSize, fontStyle).Width : 0;
        float xe = e > 0 ? ctx.MeasureText(line[..e], fontFamily, fontSize, fontStyle).Width : 0;
        // When the selection continues past this display line, extend the highlight a touch to show
        // the wrap/newline is included.
        float extra = hi > lineEnd ? fontSize * 0.4f : 0f;

        ctx.FillRectangle(tx + xs, ly, xe - xs + extra, lineH, Tokens.TextSelectionFill);
    }

    // How far a host's text-align moves a line; the spaces that end it hang.
    private float AlignOffset(IDrawingContext ctx, string line, float room) =>
        HostText is { Align: > 0 } host
            ? host.Offset(room, ctx.MeasureText(line.TrimEnd(' '), host.Family, host.Size, host.FontStyle).Width)
            : 0;

    private static int FirstVisibleLine(IntPtr edit) =>
        (int)NativeMethods.SendMessage(edit, NativeConstants.EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);

    private static int LineOf(IntPtr edit, int character) =>
        (int)NativeMethods.SendMessage(edit, NativeConstants.EM_LINEFROMCHAR, (IntPtr)character, IntPtr.Zero);

    private int RowsThatFit => RowsIn(TextRegion(PaintedArea()).H, LineHeight);

    // The rows that fit, one short of a sliver of its height included: a field made for three rows is a pixel under them once
    // its edges are whole pixels.
    internal static int RowsIn(float height, float rowHeight) => Math.Max(1, (int)(height / rowHeight + 0.15f));

    /// <summary>The rows of a height, the first one's top at <paramref name="origin"/>, that show between two edges.</summary>
    internal static (int Start, int End) VisibleRows(int count, float rowHeight, float origin, float top, float bottom)
    {
        if (count <= 0 || !(rowHeight > 0) || !(bottom > top))
            return (0, 0);
        int start = (int)Math.Clamp(Math.Floor((top - origin) / rowHeight), 0, count);
        int end = (int)Math.Clamp(Math.Ceiling((bottom - origin) / rowHeight), start, count);
        return (start, end);
    }

    // EM_GETSEL reports the selection sorted, so only the native caret shows which end moved, and the EDIT has
    // one only while it holds keyboard focus. Without it the higher end stands in.
    private int MovingSelectionEnd(IntPtr edit, int selStart, int selEnd)
    {
        POINT pt;
        if (CaretPointForTest is { } testPoint)
            pt = testPoint;
        else if (Window.NativeFocus() != edit || !NativeMethods.GetCaretPos(out pt))
            return selEnd;
        var point = (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
        int ch = (int)NativeMethods.SendMessage(edit, NativeConstants.EM_CHARFROMPOS, IntPtr.Zero, point) & 0xFFFF;
        return PickMovingEnd(ch, selStart, selEnd);
    }

    // EM_CHARFROMPOS carries the character index in the low 16 bits only, so an index is compared by its low 16 bits
    // and only a match with the lower end alone settles it; a collision with both ends falls back to the higher one.
    internal static int PickMovingEnd(int charLow16, int selStart, int selEnd) =>
        charLow16 == (selStart & 0xFFFF) && charLow16 != (selEnd & 0xFFFF) ? selStart : selEnd;

    private RectangleF? CaretRect(
        IDrawingContext ctx,
        IntPtr edit,
        int caretChar,
        int first,
        float tx,
        float ty,
        float tw,
        float th,
        float lineH,
        float fontSize
    )
    {
        int caretLine = LineOf(edit, caretChar);
        if (caretLine < first)
            return null;
        float cy = ty + (caretLine - first) * lineH;
        if (cy >= ty + th)
            return null;

        int lineStart = (int)NativeMethods.SendMessage(edit, NativeConstants.EM_LINEINDEX, (IntPtr)caretLine, IntPtr.Zero);
        int lineLen = (int)NativeMethods.SendMessage(edit, NativeConstants.EM_LINELENGTH, (IntPtr)lineStart, IntPtr.Zero);
        string line = GetEditLine(caretLine, lineLen);
        int col = Math.Clamp(caretChar - lineStart, 0, line.Length);
        float offset = AlignOffset(ctx, line, tw);
        float cx = tx + offset + (col > 0 ? ctx.MeasureText(line[..col], TextFontFamily, fontSize, TextFontStyle).Width : 0);
        if (offset > 0)
            cx = Math.Min(cx, tx + tw - 1.5f);
        // As tall as the font in a host's taller line, as a browser's caret is.
        float height = HostText is null ? lineH : Math.Min(lineH, TextHeight);
        return new RectangleF(cx, cy + (lineH - height) / 2, 1.5f, height);
    }

    private void PaintScrollbar(IDrawingContext ctx, Rectangle area, int lineCount, float lineH)
    {
        var (_, _, _, th) = TextRegion(area);
        int contentSize = (int)Math.Ceiling(lineCount * lineH);
        int viewport = (int)th;
        if (contentSize <= viewport)
            return;
        int first =
            NativeEditHandle != IntPtr.Zero
                ? (int)
                    NativeMethods.SendMessage(NativeEditHandle, NativeConstants.EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero)
                : 0;
        int offset = (int)(first * lineH);
        _vbar.Paint(ctx, ScrollbarTrack(area), offset, contentSize, viewport, Tokens);
    }

    private void PaintCounter(IDrawingContext ctx, Rectangle area)
    {
        if (!ShowCounter)
            return;
        string txt = FormatCounter(Text.Length, MaxLength);
        var color = MaxLength > 0 && Text.Length >= MaxLength ? Tokens.Destructive.Base : Tokens.ForegroundSubtle;
        float cw = area.Width - 2 * (Border + PadX);
        ThemeRenderer.DrawText(
            ctx,
            txt,
            color,
            area.X + Border + PadX,
            area.Bottom - Border - CounterStripHeight,
            cw,
            CounterStripHeight,
            Tokens.FontSizeSm,
            Tokens.FontWeightNormal,
            hAlign: 2,
            vAlign: 1
        );
    }

    private void PaintResizeGrip(IDrawingContext ctx, Rectangle area)
    {
        if (!EffectiveResizeEnabledForTest)
            return;
        float right = area.Right - 4;
        float bottom = area.Bottom - 4;
        var color = Tokens.ForegroundSubtle;
        for (int i = 0; i < 3; i++)
        {
            float off = 3 + i * 4;
            ctx.DrawLine(right - off, bottom, right, bottom - off, color, 1.5f);
        }
    }

    private string GetEditLine(int line, int len)
    {
        if (NativeEditHandle == IntPtr.Zero || len <= 0)
            return "";
        unsafe
        {
            int cap = Math.Max(len + 1, 2);
            char* buf = stackalloc char[cap];
            *(ushort*)buf = (ushort)cap; // EM_GETLINE expects the buffer capacity in the first word
            int n = (int)NativeMethods.SendMessage(NativeEditHandle, NativeConstants.EM_GETLINE, (IntPtr)line, (IntPtr)buf);
            return new string(buf, 0, Math.Min(Math.Max(n, 0), len));
        }
    }

    // ── Hit-testing ──

    protected override int CharIndexFromPoint(int x, int y)
    {
        var edit = NativeEditHandle;
        if (edit == IntPtr.Zero)
            return 0;
        var area = PaintedArea();
        var (tx, ty, tw, _) = TextRegion(area);
        float lineH = LineHeight;
        int first = (int)NativeMethods.SendMessage(edit, NativeConstants.EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
        int lineCount = LineCount;

        int row = first + (int)Math.Floor((y - ty) / lineH);
        row = Math.Clamp(row, 0, Math.Max(0, lineCount - 1));
        int lineStart = (int)NativeMethods.SendMessage(edit, NativeConstants.EM_LINEINDEX, (IntPtr)row, IntPtr.Zero);
        if (lineStart < 0)
            return Text.Length;
        int lineLen = (int)NativeMethods.SendMessage(edit, NativeConstants.EM_LINELENGTH, (IntPtr)lineStart, IntPtr.Zero);
        string line = GetEditLine(row, lineLen);

        float clickX = x - tx;
        if (HostText is { Align: > 0 } host)
        {
            int weight = host.FontStyle >> 16;
            bool italic = (host.FontStyle & 2) != 0;
            string solid = line.TrimEnd(' ');
            clickX -= host.Offset(
                tw,
                ThemeRenderer.MeasureText(solid, host.Family, host.Size, fontWeight: weight, italic: italic).Width
            );
        }
        int col =
            clickX <= 0
                ? 0
                : DWriteTextMeasurer.Instance.HitTestPoint(line, TextFontFamily, TextFontSize, TextFontStyle, clickX, 0f);
        col = Math.Clamp(col, 0, line.Length);
        return lineStart + col;
    }

    // ── Mouse: scrollbar + resize own the corners/strip; everything else falls through to
    //    TextBox's selection logic (which now uses our multi-line CharIndexFromPoint). ──

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button == MouseButton.Left)
        {
            var area = PaintedArea();

            if (EffectiveResizeEnabledForTest && Contains(ResizeGripRect(area), x, y))
            {
                _resizing = true;
                _resizeStartCursorY = CursorScreenY();
                _resizeStartHeight = Height;
                OwnerWindow?.InputRouter?.Capture(this);
                return;
            }

            if (ContentOverflows())
            {
                var track = ScrollbarTrack(area);
                int viewport = track.Height;
                int contentSize = (int)Math.Ceiling(LineCount * LineHeight);
                int first = (int)
                    NativeMethods.SendMessage(NativeEditHandle, NativeConstants.EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
                int offset = (int)(first * LineHeight);
                var target = _vbar.BeginDrag(track, x, y, offset, contentSize, viewport);
                if (target is { } newOffset)
                {
                    _scrollDragging = true;
                    OwnerWindow?.InputRouter?.Capture(this);
                    ScrollToPixelOffset(newOffset);
                    return;
                }
            }
        }

        base.OnMouseDown(button, x, y);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        if (_resizing)
        {
            int min = (int)(2 * LineHeight) + 2 * Border + 2 * PadTop + CounterStripHeight + Padding.Vertical;
            // The cursor delta is physical screen px; Height is logical.
            float scale = OwnerWindow?.DpiScale ?? 1f;
            int newHeight = Math.Max(min, _resizeStartHeight + DpiUtil.ToLogical(CursorScreenY() - _resizeStartCursorY, scale));
            if (newHeight == Height)
                return; // same clamped height (sub-pixel/horizontal/at-min move) — skip the relayout
            Height = newHeight;
            RequestHostLayout();
            UpdateRenderHostNow(); // paint this beat so the grip tracks the cursor instead of lagging
            return;
        }
        if (_scrollDragging)
        {
            var area = PaintedArea();
            var track = ScrollbarTrack(area);
            int contentSize = (int)Math.Ceiling(LineCount * LineHeight);
            ScrollToPixelOffset(_vbar.DragTo(track, x, y, contentSize, track.Height));
            return;
        }

        // Cursor affordance over the resize grip.
        var bounds = PaintedArea();
        if (EffectiveResizeEnabledForTest && Contains(ResizeGripRect(bounds), x, y))
        {
            if (Cursor != CursorType.SizeNS)
                Cursor = CursorType.SizeNS;
        }
        else if (Cursor != CursorType.IBeam)
        {
            Cursor = CursorType.IBeam;
        }

        if (ContentOverflows() && _vbar.UpdateHover(ScrollbarTrack(bounds), x, y))
            Invalidate();

        base.OnMouseMove(x, y);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (_resizing || _scrollDragging)
        {
            _resizing = false;
            _scrollDragging = false;
            _vbar.EndDrag();
            OwnerWindow?.InputRouter?.ReleaseCapture();
            Invalidate();
            return;
        }
        base.OnMouseUp(button, x, y);
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_vbar.ClearHover())
            Invalidate();
    }

    private void ScrollToPixelOffset(int offset)
    {
        if (NativeEditHandle == IntPtr.Zero)
            return;
        ScrollToLine((int)Math.Round(offset / LineHeight));
    }

    // The first line that shows, as the native EDIT counts them; 0 before it is made.
    internal int FirstLine => FirstLineForTest ?? (NativeEditHandle == IntPtr.Zero ? 0 : FirstVisibleLine(NativeEditHandle));

    internal void ScrollToLine(int line)
    {
        if (FirstLineForTest is not null)
            FirstLineForTest = line;
        if (NativeEditHandle == IntPtr.Zero)
            return;
        int delta = line - FirstVisibleLine(NativeEditHandle);
        if (delta != 0)
            NativeMethods.SendMessage(NativeEditHandle, NativeConstants.EM_LINESCROLL, IntPtr.Zero, (IntPtr)delta);
        Invalidate();
    }

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        if (horizontal || NativeEditHandle == IntPtr.Zero || !ContentOverflows())
            return false;
        int lines = delta > 0 ? -3 : 3; // wheel forward scrolls toward the top
        NativeMethods.SendMessage(NativeEditHandle, NativeConstants.EM_LINESCROLL, IntPtr.Zero, (IntPtr)lines);
        Invalidate();
        return true;
    }

    // Scrolls down by lines, at least one; false when the text is at its end already.
    internal bool ScrollByLines(float lines)
    {
        if (lines == 0 || NativeEditHandle == IntPtr.Zero || !ContentOverflows())
            return false;
        int before = FirstVisibleLine(NativeEditHandle);
        ScrollToLine(before + Math.Sign(lines) * Math.Max(1, (int)Math.Round(Math.Abs(lines))));
        return FirstVisibleLine(NativeEditHandle) != before;
    }

    private static bool Contains(Rectangle r, int x, int y) => x >= r.X && x < r.Right && y >= r.Y && y < r.Bottom;
}
