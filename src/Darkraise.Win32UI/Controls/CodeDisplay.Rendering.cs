namespace Darkraise.Win32UI.Controls;

using System.Globalization;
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
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Controls.Snippets;
using Darkraise.Win32UI.Controls.Symbols;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>A tick marker in a <see cref="CodeDisplay"/> gutter (<see cref="CodeDisplay.GutterMarkers"/>).</summary>
public enum GutterMarker
{
    None,
    Unticked,
    Ticked,
}

public partial class CodeDisplay
{
    // The 3px bookmark marker bar and its pill-cap radius: 1.5 = half the bar's own width — the
    // §5 min(w,h)/2 clamp value itself, derived from the marker's geometry.
    private const int BookmarkBarWidth = 3;

    [ThemeExempt("pill-cap geometry: 1.5 = half the 3px bookmark bar's width (the §5 min(w,h)/2 clamp value itself)")]
    private const float BookmarkCapRadius = 1.5f;

    // The rule bounding the current-line band, top and bottom. One device pixel, like every other
    // hairline this control draws (the gutter separator, the indent guides).
    private const int CurrentLineEdgeW = 1;

    // ── Painting ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        EnsureMetrics();
        EnsureTokens();
        UpdateLayout(contentArea);

        var palette = Palette;

        // Iterate VISUAL ROWS; map each to a document line (identity when nothing is folded). firstLine/lastLine
        // are the document-line range currently visible, used by the line-filtered painters.
        int rowCount = VisibleRowCount();
        int firstRow = Math.Max(0, _scrollY / _lineHeight);
        int lastRow = Math.Min(rowCount - 1, (_scrollY + _viewTextH) / _lineHeight);
        int firstLine = RowToLine(firstRow);
        int lastLine = RowToLine(lastRow);

        // Text region (clipped so long lines and selection never bleed into the gutter/scrollbars).
        if (_viewTextW > 0 && _viewTextH > 0)
        {
            ctx.SetClip(_textX, _textTop, _viewTextW, _viewTextH);

            // Multi-cursor: paint every caret and its selection. These single-caret affordances (current-line
            // glow, occurrence highlight, bracket match) are suppressed while multiple carets are active.
            var multiCarets = HasMultipleCarets ? AllCarets() : null;

            bool bracketColors = _bracketColorization && Palette.BracketColors is { Length: > 0 };
            if (bracketColors)
                EnsureBracketDepths(lastLine);

            // Host line tints go first, so the current-line band and the selection paint over them.
            if (_lineBackground is { } lineBackground)
                for (int row = firstRow; row <= lastRow; row++)
                    if (!IsLensRow(row) && lineBackground(RowToLine(row)) is { } tint)
                        ctx.FillRectangle(_textX, _textTop - _scrollY + row * _lineHeight, _viewTextW, _lineHeight, tint);

            if (
                HighlightCurrentLine
                && IsFocused
                && !_hasSelection
                && !HasMultipleCarets
                && _caretLine >= firstLine
                && _caretLine <= lastLine
            )
            {
                int hy = LineYCol(_caretLine, _caretCol);
                ctx.FillRectangle(_textX, hy, _viewTextW, _lineHeight, Tokens.Surface1);
                // Edges, not just a fill: against a busy line the band alone is easy to lose, and a
                // rule top and bottom is what makes the caret's row readable at a glance. Inside the
                // band's own height so the rows above and below keep their full leading.
                ctx.FillRectangle(_textX, hy, _viewTextW, CurrentLineEdgeW, Tokens.BorderHover);
                ctx.FillRectangle(_textX, hy + _lineHeight - CurrentLineEdgeW, _viewTextW, CurrentLineEdgeW, Tokens.BorderHover);
            }

            if (IsFocused && !HasMultipleCarets && GetOccurrences(firstLine, lastLine).Count > 0)
                PaintOccurrences(ctx, firstLine, lastLine, palette);

            PaintMatches(ctx, firstLine, lastLine);

            // code.md: bracket-match is a Primary @ 14% fill BEHIND the pair — painted before the
            // glyph loop below, like the current-line/occurrence highlights above.
            if (IsFocused && !_hasSelection && !HasMultipleCarets && GetBracketMatch(out var bracketA, out var bracketB))
            {
                PaintBracketMatchFill(ctx, bracketA, firstLine, lastLine);
                PaintBracketMatchFill(ctx, bracketB, firstLine, lastLine);
            }

            for (int row = firstRow; row <= lastRow; row++)
            {
                int line = RowToLine(row);
                int y = _textTop - _scrollY + row * _lineHeight;
                if (IsLensRow(row))
                {
                    PaintCodeLensRow(ctx, line, y, palette); // reserved annotation row above the line
                    continue;
                }
                int segStart = _rowStart[row];
                // Horizontal origin offset for a wrapped continuation row (0 for a normal/first-segment row).
                // The text clip then naturally shows only this segment's slice of the line.
                int segBase = segStart == 0 ? 0 : VisualColumn(_document.GetLine(line), segStart);
                if (multiCarets is null)
                {
                    PaintSelection(ctx, line, y, palette, segBase);
                }
                else
                {
                    foreach (var c in multiCarets)
                        if (c.HasSelection)
                        {
                            var (sL, sC, eL, eC) = c.Ordered();
                            PaintSelectionRange(ctx, line, y, palette, sL, sC, eL, eC, segBase);
                        }
                }
                if (_showIndentGuides && segStart == 0)
                    PaintIndentGuides(ctx, line, y, palette);
                PaintLine(ctx, line, y, palette, segBase, SegmentColumns(line, row, segBase));
                if (bracketColors)
                    PaintBracketColors(ctx, line, y, palette, segBase);
                if (_inlayProviders.Count > 0)
                    PaintInlayHints(ctx, line, y, segStart, _rowEnd[row], segBase);
                if (_showWhitespace)
                    PaintWhitespace(ctx, line, y, palette, segBase);
                if (_diagnostics.Count > 0)
                    PaintDiagnosticSquiggles(ctx, line, y, segStart, _rowEnd[row]);
                if (IsFolded(line))
                    PaintFoldIndicator(ctx, line, y);
            }
            if (_rulers.Length > 0)
                PaintRulers(ctx, palette);
            if (IsFocused && _caretBlinkOn)
            {
                if (multiCarets is null)
                {
                    DrawCaret(ctx, _caretLine, _caretCol, firstLine, lastLine, palette);
                }
                else
                {
                    foreach (var c in multiCarets)
                        DrawCaret(ctx, c.CaretLine, c.CaretCol, firstLine, lastLine, palette);
                }
            }
            ctx.ResetClip();
        }

        // Gutter (pinned — unaffected by horizontal scroll).
        if (_showLineNumbers && _gutterW > 0)
        {
            ctx.SetClip(contentArea.X, contentArea.Y, _gutterW, contentArea.Height);
            int numRight = contentArea.X + _gutterW - GutterRightPad;
            int numLeft = contentArea.X + GutterLeftPad;
            for (int row = firstRow; row <= lastRow; row++)
            {
                if (IsLensRow(row))
                    continue; // the annotation row borrows no gutter (no line number / marker)
                int line = RowToLine(row);
                int y = _textTop - _scrollY + row * _lineHeight;
                bool active = IsFocused && line == _caretLine;
                // A wrapped line owns ONE of everything the gutter says about it, on its first row —
                // repeating the number down its continuation rows is the thing every editor gets right
                // by leaving them blank. The change bar is the exception below: it is a bar spanning the
                // line, so drawing it on every row is what makes it continuous.
                bool ownsGutter = IsLineFirstRow(row, line);
                if (_baseline is not null)
                    PaintChangeGutter(ctx, line, y, contentArea, palette); // change bar first; markers draw on top
                if (!ownsGutter)
                    continue;
                if (_bookmarks.Count > 0 && _bookmarks.Contains(line))
                {
                    int mh = Math.Min(_lineHeight - 4, 12);
                    int my = y + (_lineHeight - mh) / 2;
                    ctx.FillRoundedRect(contentArea.X + 2, my, BookmarkBarWidth, mh, BookmarkCapRadius, Tokens.Primary.Base);
                }
                if (_diagnostics.Count > 0 && TryLineSeverity(line, out var lineSev))
                {
                    int dia = Math.Min(_lineHeight - 6, 8);
                    int dy = y + (_lineHeight - dia) / 2;
                    ctx.FillEllipse(contentArea.X + 5, dy, dia, dia, SeverityColor(lineSev));
                }
                if (GutterMarkerRect(line) is { } marker)
                {
                    PaintGutterMarker(ctx, marker, _gutterMarkers!(line));
                }
                else if (PaintsFoldChevron(line))
                {
                    const int chev = 14;
                    float fx = contentArea.X + _gutterW - GutterRightPad + (GutterRightPad - chev) / 2f;
                    float fy = y + (_lineHeight - chev) / 2f;
                    IconPainter.Stroke(
                        ctx,
                        IsFolded(line) ? IconKind.ChevronRight : IconKind.ChevronDown,
                        fx,
                        fy,
                        chev,
                        Tokens.ForegroundSubtle
                    );
                }
                // Bold as well as full-contrast on the caret's line: colour alone separates the two
                // states only as far as the theme's Foreground/ForegroundSubtle gap, which is narrow.
                // The weight bits are carried here too — the gutter width is measured with them
                // (EnsureMetrics), so a literal 0 made a non-default FontWeight paint narrower than
                // the space reserved for it. Monospace keeps the bold advance identical, so the
                // number stays on the same right edge.
                ctx.DrawText(
                    (line + 1).ToString(CultureInfo.CurrentCulture),
                    FontFamily,
                    _fontSize,
                    FontStyleBits(active ? 1 : 0),
                    active ? Tokens.Foreground : Tokens.ForegroundSubtle,
                    numLeft,
                    y,
                    numRight - numLeft,
                    _lineHeight,
                    hAlign: 2,
                    vAlign: 1
                );
            }
            ctx.ResetClip();

            // Separator between gutter and text (07-02 #32: BorderSubtle read as invisible in dark mode).
            ctx.FillRectangle(contentArea.X + _gutterW, contentArea.Y, 1, contentArea.Height, Tokens.Border);
        }

        if (_stickyScroll)
            PaintStickyHeaders(ctx, contentArea, palette);
        if (_showBreadcrumbs)
            PaintBreadcrumbs(ctx, contentArea);
    }

    private bool PaintsFoldChevron(int line)
    {
        using var pass = PassTimingsForTest?.Measure("FoldTest");
        int end = FoldableRegionEnd(line, out int visited);
        PassTimingsForTest?.Visited("FoldTest", visited);
        return end > line;
    }

    // ── Bracket-pair colorization ──

    private static bool IsOpenBracket(char c) => c is '(' or '[' or '{';

    private static bool IsCloseBracket(char c) => c is ')' or ']' or '}';

    // Brings _lineStartDepth up to lastLine, which paint passes as the last line it draws: the depths below it wait until
    // something reads them.
    private void EnsureBracketDepths(int lastLine)
    {
        if (_lineStartDepth.Count > lastLine)
            return;
        EnsureTokens();
        using var pass = PassTimingsForTest?.Measure("BracketDepths");
        if (_lineStartDepth.Count == 0)
            _lineStartDepth.Add(0);
        int first = _lineStartDepth.Count - 1;
        int depth = _lineStartDepth[first];
        PassTimingsForTest?.Visited("BracketDepths", lastLine - first);
        for (int line = first; line < lastLine; line++)
        {
            string s = _document.GetLine(line);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (IsOpenBracket(c) && IsCodePosition(line, i))
                    depth++;
                else if (IsCloseBracket(c) && IsCodePosition(line, i))
                    depth = Math.Max(0, depth - 1);
            }
            _lineStartDepth.Add(depth);
        }
    }

    // A line's own text does not change the depth at its start, so an edit keeps the depths down to its first line.
    private void DropBracketDepthsBelow(int line)
    {
        if (_lineStartDepth.Count > line + 1)
            _lineStartDepth.RemoveRange(line + 1, _lineStartDepth.Count - line - 1);
    }

    // Overdraw each code-position bracket on the line in its nesting-depth colour (matching opener/closer
    // share a colour). Drawn on top of the normal token glyph, so it never disturbs layout.
    private void PaintBracketColors(IDrawingContext ctx, int lineIndex, int y, SyntaxTheme palette, int segBase = 0)
    {
        var colors = palette.BracketColors;
        if (colors is null || colors.Length == 0 || (uint)lineIndex >= (uint)_lineStartDepth.Count)
            return;

        string s = _document.GetLine(lineIndex);
        float right = _textX + _viewTextW;
        int depth = _lineStartDepth[lineIndex];
        int visCol = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\t')
            {
                visCol += _tabSize - visCol % _tabSize;
                continue;
            }
            bool open = IsOpenBracket(c);
            bool close = IsCloseBracket(c);
            if ((open || close) && IsCodePosition(lineIndex, i))
            {
                int colorIdx;
                if (open)
                {
                    colorIdx = depth;
                    depth++;
                }
                else
                {
                    depth = Math.Max(0, depth - 1);
                    colorIdx = depth;
                }
                float x = _textX - _scrollX + (visCol - segBase) * _charWidth + InlayShift(lineIndex, i);
                if (x + _charWidth >= _textX && x <= right)
                    ctx.DrawText(
                        c.ToString(),
                        FontFamily,
                        _fontSize,
                        0,
                        colors[colorIdx % colors.Length],
                        x,
                        y,
                        _charWidth,
                        _lineHeight,
                        0,
                        1
                    );
            }
            visCol++;
        }
    }

    /// <summary>Bracket nesting depth at the start of each line (test hook for colorization).</summary>
    internal IReadOnlyList<int> DebugLineStartDepths()
    {
        EnsureBracketDepths(_document.LineCount - 1);
        return _lineStartDepth;
    }

    /// <summary>
    /// Paint one visual row of <c>lineIndex</c>.
    /// <para>
    /// A wrapped row is a SLICE of its line: the whole line is drawn shifted left by
    /// <c>segBase</c> columns and cut at the right. <c>segCols</c> is how
    /// many columns this row's own slice occupies — which is NOT the wrap width whenever the row
    /// ended on a word boundary, because a word break leaves the row short. Cutting at the wrap
    /// width instead let the first characters of the NEXT row's word paint in that leftover space,
    /// which is what a reader sees as a word being chopped. Zero means "no slice": draw to the
    /// viewport edge, which is what an unwrapped line and a fold header want.
    /// </para>
    /// </summary>
    /// <summary>
    /// How many visual columns the wrapped row <paramref name="row"/> actually holds, or 0 when the
    /// row is a whole line and needs no cut. Measured from the segment's own end, so a row that broke
    /// early on a space is cut where its last word ends rather than where the wrap width falls.
    /// </summary>
    /// <summary>Test hook: the column count a wrapped row is cut at, which must be the row's own
    /// segment and not the wrap width whenever the row ended on a word boundary.</summary>
    internal int DebugRowCutColumns(int row)
    {
        EnsureVisibleLines();
        if ((uint)row >= (uint)_visibleLines.Count)
            return 0;

        int line = _visibleLines[row];
        int segStart = _rowStart[row];
        int segBase = segStart <= 0 ? 0 : VisualColumn(_document.GetLine(line), segStart);
        return SegmentColumns(line, row, segBase);
    }

    private int SegmentColumns(int lineIndex, int row, int segBase)
    {
        if (!_wordWrap || (uint)row >= (uint)_rowEnd.Count)
            return 0;

        string line = _document.GetLine(lineIndex);
        int end = _rowEnd[row];
        if (end < 0 || end >= line.Length)
            return 0; // the last segment of a line has nothing after it to keep out

        return Math.Max(0, VisualColumn(line, end) - segBase);
    }

    private void PaintLine(IDrawingContext ctx, int lineIndex, int y, SyntaxTheme palette, int segBase = 0, int segCols = 0)
    {
        string line = _document.GetLine(lineIndex);
        var tokens = _lineTokens[lineIndex];
        int rawPos = 0;
        int visCol = 0;
        float right = _textX + _viewTextW;
        if (segCols > 0)
            right = MathF.Min(right, _textX - _scrollX + (segCols * _charWidth));

        foreach (var t in tokens)
        {
            for (int i = rawPos; i < t.Start && i < line.Length; i++)
                visCol += line[i] == '\t' ? _tabSize - visCol % _tabSize : 1;
            rawPos = t.Start;

            float x = _textX - _scrollX + (visCol - segBase) * _charWidth + InlayShift(lineIndex, t.Start);
            // Advance through the token's own characters, expanding any tabs — multi-line continuation
            // tokens (block comments, verbatim/triple-quoted strings) can legitimately contain them.
            int tokenVisStart = visCol;
            for (int i = t.Start; i < t.End && i < line.Length; i++)
                visCol += line[i] == '\t' ? _tabSize - visCol % _tabSize : 1;
            float runW = (visCol - tokenVisStart) * _charWidth;

            if (x + runW >= _textX && x <= right && t.Start >= 0 && t.End <= line.Length && t.Length > 0)
            {
                string text = line.Substring(t.Start, t.Length);
                int style = FontStyleBits(t.Kind is TokenKind.Comment or TokenKind.DocComment ? 2 : 0); // italic comments + weight
                var color = TokenForeground(lineIndex, t, palette);
                ctx.DrawText(text, FontFamily, _fontSize, style, color, x, y, right - x, _lineHeight, 0, 1);
            }

            rawPos = t.End;
        }
    }

    private Func<int, ThemeColor?>? _lineColor;

    /// <summary>Optional tick marker per document line, drawn in the fold-chevron slot of the line's first row in
    /// place of its chevron. Clicking one raises <see cref="GutterMarkerClicked"/>. Shown only with line numbers.</summary>
    public Func<int, GutterMarker>? GutterMarkers
    {
        get => _gutterMarkers;
        set
        {
            _gutterMarkers = value;
            Invalidate();
        }
    }

    private Func<int, GutterMarker>? _gutterMarkers;

    // The fold chevron's size, which a marker shares so the gutter keeps its width.
    private const int GutterMarkerSize = 14;

    // The marker's square in local coordinates, or null when the line shows none or its first row is off screen.
    internal Rectangle? GutterMarkerRect(int line)
    {
        if (_gutterMarkers is null || !_showLineNumbers)
            return null;
        EnsureInputLayout();
        if (_gutterW <= 0 || line < 0 || line >= _document.LineCount || _gutterMarkers(line) == GutterMarker.None)
            return null;
        int row = LineToRow(line);
        if (RowToLine(row) != line || IsLensRow(row))
            return null;
        int y = _textTop - _scrollY + row * _lineHeight;
        if (y + _lineHeight <= _textTop || y >= _textTop + _viewTextH)
            return null;
        int x = _contentRect.X + _gutterW - GutterRightPad + (GutterRightPad - GutterMarkerSize) / 2;
        return new Rectangle(x, y + (_lineHeight - GutterMarkerSize) / 2, GutterMarkerSize, GutterMarkerSize);
    }

    private static void PaintGutterMarker(IDrawingContext ctx, Rectangle rect, GutterMarker marker)
    {
        float radius = Tokens.RadiusSm;
        if (marker == GutterMarker.Ticked)
        {
            ctx.FillRoundedRect(rect.X, rect.Y, rect.Width, rect.Height, radius, Tokens.Primary.Base);
            IconPainter.Stroke(ctx, IconKind.Check, rect.X, rect.Y, rect.Width, Tokens.Primary.Foreground);
        }
        else
        {
            ctx.DrawRoundedRect(rect.X, rect.Y, rect.Width, rect.Height, radius, Tokens.Border);
        }
    }

    /// <summary>Optional foreground per document line: a non-null result replaces the syntax colour of that
    /// line's tokens. Selection, diagnostics, find matches, bracket colours and the gutter are not affected.</summary>
    public Func<int, ThemeColor?>? LineColor
    {
        get => _lineColor;
        set
        {
            _lineColor = value;
            Invalidate();
        }
    }

    // A token's own colour (e.g. SR colour tags) wins, then the host's line colour, then the syntax colour.
    private Color TokenForeground(int lineIndex, in CodeToken t, SyntaxTheme palette) =>
        t.Color ?? (_lineColor?.Invoke(lineIndex) is { } line ? ResolveColor(line) : palette.Resolve(t.Kind));

    internal Color DebugTokenForeground(int lineIndex, int tokenIndex)
    {
        EnsureTokens();
        return TokenForeground(lineIndex, _lineTokens[lineIndex][tokenIndex], Palette);
    }

    internal int DebugTokenCount(int lineIndex)
    {
        EnsureTokens();
        return _lineTokens[lineIndex].Length;
    }

    private void PaintSelection(IDrawingContext ctx, int lineIndex, int y, SyntaxTheme palette, int segBase = 0)
    {
        if (!_hasSelection)
            return;
        var (sL, sC, eL, eC) = OrderedSelection();
        PaintSelectionRange(ctx, lineIndex, y, palette, sL, sC, eL, eC, segBase);
    }

    private void PaintSelectionRange(
        IDrawingContext ctx,
        int lineIndex,
        int y,
        SyntaxTheme palette,
        int sL,
        int sC,
        int eL,
        int eC,
        int segBase = 0
    )
    {
        if (lineIndex < sL || lineIndex > eL)
            return;

        string line = _document.GetLine(lineIndex);
        int startCol = lineIndex == sL ? sC : 0;
        int endCol = lineIndex == eL ? eC : line.Length;
        int vStart = VisualColumn(line, startCol);
        int vEnd = VisualColumn(line, endCol);

        float x = _textX - _scrollX + (vStart - segBase) * _charWidth + InlayShift(lineIndex, startCol);
        float w = SpanWidth(lineIndex, startCol, endCol, vStart, vEnd);
        if (lineIndex < eL)
            w += _charWidth * 0.4f; // hint that the trailing newline is part of the selection
        // code.md: selection is TextSelectionFill (Primary @ 60%) — translucent and accent-reactive,
        // replacing the old opaque VS Code blue. On focus loss it drops to neutral Surface3.
        ctx.FillRectangle(x, y, w, _lineHeight, IsFocused ? Tokens.TextSelectionFill : Tokens.Surface3);
    }

    /// <summary>
    /// Pixel width of the span <c>[startCol, endCol)</c> on <paramref name="line"/>, whose visual columns are
    /// <paramref name="vStart"/>..<paramref name="vEnd"/>. Any inlay chip rendered inside the span reserves
    /// pixels the raw column count cannot see, so the highlight must grow by the shift accrued across it.
    /// </summary>
    private float SpanWidth(int line, int startCol, int endCol, int vStart, int vEnd) =>
        (vEnd - vStart) * _charWidth + (InlayShift(line, endCol) - InlayShift(line, startCol));

    private void DrawCaret(IDrawingContext ctx, int caretLine, int caretCol, int firstLine, int lastLine, SyntaxTheme palette)
    {
        if (caretLine < firstLine || caretLine > lastLine || !IsLineVisible(caretLine))
            return;
        int cy = LineYCol(caretLine, caretCol);
        float cx = ColX(caretLine, caretCol);
        ctx.FillRectangle(cx, cy, CaretWidth, _lineHeight, palette.Default);
    }

    // Draw a faint glyph in each whitespace cell: a centred middot for a space, a left-aligned arrow at the
    // start of a tab. Each glyph is positioned by exact column math (like the caret), so alignment holds
    // regardless of the marker glyph's own advance width.
    private void PaintWhitespace(IDrawingContext ctx, int lineIndex, int y, SyntaxTheme palette, int segBase = 0)
    {
        string line = _document.GetLine(lineIndex);
        float right = _textX + _viewTextW;
        int visCol = 0;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\t')
            {
                float x = _textX - _scrollX + (visCol - segBase) * _charWidth + InlayShift(lineIndex, i);
                if (x + _charWidth >= _textX && x <= right)
                    ctx.DrawText(
                        "→",
                        FontFamily,
                        _fontSize,
                        0,
                        Tokens.ForegroundSubtle.WithAlpha(128),
                        x,
                        y,
                        _charWidth,
                        _lineHeight,
                        0,
                        1
                    );
                visCol += _tabSize - visCol % _tabSize;
            }
            else if (c == ' ')
            {
                float x = _textX - _scrollX + (visCol - segBase) * _charWidth + InlayShift(lineIndex, i);
                if (x + _charWidth >= _textX && x <= right)
                    ctx.DrawText(
                        "·",
                        FontFamily,
                        _fontSize,
                        0,
                        Tokens.ForegroundSubtle.WithAlpha(128),
                        x,
                        y,
                        _charWidth,
                        _lineHeight,
                        1,
                        1
                    );
                visCol++;
            }
            else
            {
                visCol++;
            }
        }
    }

    private void PaintIndentGuides(IDrawingContext ctx, int lineIndex, int y, SyntaxTheme palette)
    {
        int width = IndentGuideWidth(lineIndex);
        float left = _textX;
        float right = _textX + _viewTextW;
        // A guide marks the start of each indent level: columns 0, tabSize, 2·tabSize, … up to (not
        // including) the content column, so a line indented k levels shows k guides.
        for (int col = 0; col < width; col += _tabSize)
        {
            float x = _textX - _scrollX + col * _charWidth;
            if (x >= left && x <= right)
                ctx.FillRectangle(x, y, 1f, _lineHeight, Tokens.BorderSubtle);
        }
    }

    // Indentation depth (in visual columns) used to draw a line's guides. A blank line continues the
    // indentation shared by its nearest non-blank neighbours above and below, so guides don't break across
    // empty lines inside a block.
    private int IndentGuideWidth(int lineIndex)
    {
        string line = _document.GetLine(lineIndex);
        if (!IsLeadingWhitespaceOnly(line, line.Length))
            return VisualColumn(line, LeadingWhitespace(line));

        // The scan is bounded so a pathological run of blank lines can't make every blank visible line
        // walk the whole region each paint; past the cap a blank line simply shows no continuing guides.
        int upW = NearestIndent(lineIndex, step: -1);
        int downW = NearestIndent(lineIndex, step: +1);
        return Math.Min(upW, downW);
    }

    private const int IndentGuideScanMaxLines = 500;

    // Leading visual width of the nearest non-blank line in the given direction, within the scan cap; 0 if
    // none is found in range.
    private int NearestIndent(int from, int step)
    {
        int n = _document.LineCount;
        for (int i = from + step, scanned = 0; i >= 0 && i < n && scanned < IndentGuideScanMaxLines; i += step, scanned++)
        {
            string s = _document.GetLine(i);
            if (!IsLeadingWhitespaceOnly(s, s.Length))
                return VisualColumn(s, LeadingWhitespace(s));
        }
        return 0;
    }

    /// <summary>The indentation depth (visual columns) used to draw a line's guides (test hook).</summary>
    internal int DebugIndentGuideWidth(int line) => IndentGuideWidth(line);

    private void PaintRulers(IDrawingContext ctx, SyntaxTheme palette)
    {
        float left = _textX;
        float right = _textX + _viewTextW;
        foreach (int col in _rulers)
        {
            float x = _textX - _scrollX + col * _charWidth;
            if (x >= left && x <= right)
                ctx.FillRectangle(x, _textTop, 1f, _viewTextH, palette.Ruler);
        }
    }

    private void PaintMatches(IDrawingContext ctx, int firstLine, int lastLine)
    {
        if (_matches.Count == 0)
            return;
        // _matches is sorted by (line, col); skip to the first one in view, then draw until past it.
        int i = FirstMatchInLine(firstLine);
        for (; i < _matches.Count; i++)
        {
            var m = _matches[i];
            if (m.Line > lastLine)
                break;
            if (!IsLineVisible(m.Line))
                continue;
            string line = _document.GetLine(m.Line);
            int vStart = VisualColumn(line, m.Col);
            int vEnd = VisualColumn(line, m.Col + m.Length);
            int my = LineYCol(m.Line, m.Col);
            float mx = ColX(m.Line, m.Col);
            float mw = SpanWidth(m.Line, m.Col, m.Col + m.Length, vStart, vEnd);
            if (i == _currentMatch)
            {
                // code.md find/replace: current match = Primary @ 25% (α = 64) fill + 1px Primary outline.
                ctx.FillRectangle(mx, my, mw, _lineHeight, Tokens.Primary.Base.WithAlpha(64));
                ctx.DrawRectangle(mx, my, mw, _lineHeight, Tokens.Primary.Base, 1f);
            }
            else
            {
                ctx.FillRectangle(mx, my, mw, _lineHeight, Tokens.HighlightFill);
            }
        }
    }

    private int FirstMatchInLine(int line)
    {
        int lo = 0,
            hi = _matches.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_matches[mid].Line < line)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }

    // ── Occurrence highlight ──

    /// <summary>The current occurrences (recomputed only when the caret/selection/document/search state
    /// changes). Empty when there is nothing to highlight or fewer than two instances exist.</summary>
    private (int First, int Last) _occurrenceRange;

    // Whether the query occurs at least twice in the document, once a search has settled it. It
    // depends on the signature alone, so scrolling never repeats the search outside the view.
    private bool? _occurrenceRepeats;

    private List<(int Line, int Col, int Length)> GetOccurrences(int first, int last)
    {
        var sig = (
            _caretLine,
            _caretCol,
            _anchorLine,
            _anchorCol,
            _hasSelection,
            _searchQuery.Length > 0,
            _docGeneration,
            _highlightOccurrences
        );
        if (sig != _occSig || _occurrenceRange != (first, last))
        {
            if (sig != _occSig)
                _occurrenceRepeats = null;
            _occSig = sig;
            _occurrenceRange = (first, last);
            ComputeOccurrences(first, last);
        }
        return _occurrences;
    }

    /// <summary>The text whose occurrences to highlight, and whether to require whole-word matches, or
    /// <c>null</c> when nothing should be highlighted (feature off, search active, multi-line/blank
    /// selection, or caret not on a word). Focus is checked by the caller, not here, so it stays testable.</summary>
    private (string Text, bool WholeWord)? OccurrenceQuery()
    {
        if (!_highlightOccurrences || _searchQuery.Length > 0)
            return null;

        if (_hasSelection)
        {
            var (sL, sC, eL, eC) = OrderedSelection();
            if (sL != eL)
                return null; // only single-line selections highlight
            string text = _document.GetLine(sL)[sC..eC];
            if (text.Length == 0 || IsAllWhitespace(text))
                return null;
            return (text, false); // exact substring, case-sensitive
        }

        var (ws, we) = WordRangeAt(_caretLine, _caretCol);
        if (ws == we)
            return null;
        return (_document.GetLine(_caretLine)[ws..we], true); // whole word, case-sensitive
    }

    private void ComputeOccurrences(int first, int last)
    {
        using var pass = PassTimingsForTest?.Measure("Occurrences");
        _occurrences.Clear();
        if (_occurrenceRepeats == false)
            return;
        var query = OccurrenceQuery();
        if (query is null)
            return;
        var (text, wholeWord) = query.Value;

        // Only visible matches need positions. A single match still needs one
        // witness anywhere else in the document, including inside a fold.
        for (int line = first; line <= last; line++)
            Scan(line, collect: true);
        if (_occurrences.Count > 1)
            _occurrenceRepeats = true;
        if (_occurrences.Count != 1 || _occurrenceRepeats == true)
            return;
        _occurrenceRepeats = Witness();
        if (_occurrenceRepeats == false)
            _occurrences.Clear();

        bool Witness()
        {
            for (int line = 0; line < first; line++)
                if (Scan(line, collect: false))
                    return true;
            for (int line = last + 1; line < _document.LineCount; line++)
                if (Scan(line, collect: false))
                    return true;
            return false;
        }

        bool Scan(int line, bool collect)
        {
            OccurrenceLinesScannedForTest++;
            PassTimingsForTest?.Visited("Occurrences", 1);
            string s = _document.GetLine(line);
            int from = 0;
            while (from <= s.Length - text.Length)
            {
                int idx = s.IndexOf(text, from, StringComparison.Ordinal);
                if (idx < 0)
                    break;
                if (!wholeWord || IsWholeWord(s, idx, text.Length))
                {
                    if (!collect)
                        return true;
                    _occurrences.Add((line, idx, text.Length));
                }
                from = idx + text.Length;
            }
            return false;
        }
    }

    private static bool IsAllWhitespace(string s)
    {
        foreach (char c in s)
            if (!char.IsWhiteSpace(c))
                return false;
        return true;
    }

    private void PaintOccurrences(IDrawingContext ctx, int firstLine, int lastLine, SyntaxTheme palette)
    {
        int i = FirstOccurrenceInLine(firstLine);
        for (; i < _occurrences.Count; i++)
        {
            var m = _occurrences[i];
            if (m.Line > lastLine)
                break;
            if (!IsLineVisible(m.Line))
                continue;
            string line = _document.GetLine(m.Line);
            int vStart = VisualColumn(line, m.Col);
            int vEnd = VisualColumn(line, m.Col + m.Length);
            int my = LineYCol(m.Line, m.Col);
            float mx = ColX(m.Line, m.Col);
            float mw = SpanWidth(m.Line, m.Col, m.Col + m.Length, vStart, vEnd);
            ctx.FillRectangle(mx, my, mw, _lineHeight, Tokens.Surface3);
        }
    }

    private int FirstOccurrenceInLine(int line)
    {
        int lo = 0,
            hi = _occurrences.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_occurrences[mid].Line < line)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }

    /// <summary>The current occurrence-highlight spans (test hook; ignores the focus gate).</summary>
    internal IReadOnlyList<(int Line, int Col, int Length)> DebugOccurrences()
    {
        EnsureTokens();
        return GetOccurrences(0, _document.LineCount - 1);
    }

    /// <summary>The spans a paint of lines <paramref name="first"/> to <paramref name="last"/> would highlight (test hook).</summary>
    internal IReadOnlyList<(int Line, int Col, int Length)> DebugOccurrences(int first, int last)
    {
        EnsureTokens();
        return GetOccurrences(first, last);
    }

    /// <summary>Lines searched for occurrences so far (test hook).</summary>
    internal int OccurrenceLinesScannedForTest { get; private set; }

    // code.md: bracket-match is a Primary @ 14% (α = 36) fill behind the pair — reuses the same
    // SelectionFill token as every other "current / selected" item (design-system.md §3.6).
    private void PaintBracketMatchFill(IDrawingContext ctx, (int Line, int Col) pos, int firstLine, int lastLine)
    {
        if (pos.Line < firstLine || pos.Line > lastLine || !IsLineVisible(pos.Line))
            return;
        float x = ColX(pos.Line, pos.Col);
        int by = LineYCol(pos.Line, pos.Col);
        ctx.FillRectangle(x, by, _charWidth, _lineHeight, Tokens.SelectionFill);
    }

    // ── Bracket matching ──

    private const int BracketScanMaxLines = 5000;

    // The match is recomputed only when the caret position or the document changes, not on every repaint
    // (a repaint with the caret next to an unmatched bracket would otherwise re-scan up to 5000 lines).
    private bool _bracketCacheValid;
    private int _bracketCacheLine = -1,
        _bracketCacheCol = -1,
        _bracketCacheGen = -1;
    private int _docGeneration;
    private bool _bracketHasMatch;
    private (int Line, int Col) _bracketA,
        _bracketB;

    private bool GetBracketMatch(out (int Line, int Col) a, out (int Line, int Col) b)
    {
        if (
            !_bracketCacheValid
            || _bracketCacheLine != _caretLine
            || _bracketCacheCol != _caretCol
            || _bracketCacheGen != _docGeneration
        )
        {
            _bracketHasMatch = TryGetBracketMatch(out _bracketA, out _bracketB);
            _bracketCacheValid = true;
            _bracketCacheLine = _caretLine;
            _bracketCacheCol = _caretCol;
            _bracketCacheGen = _docGeneration;
        }
        a = _bracketA;
        b = _bracketB;
        return _bracketHasMatch;
    }

    /// <summary>
    /// When the caret is adjacent to a bracket, find that bracket and its match (skipping brackets inside
    /// strings/comments). Prefers the bracket immediately before the caret, then the one at the caret.
    /// </summary>
    private bool TryGetBracketMatch(out (int Line, int Col) a, out (int Line, int Col) b)
    {
        using var pass = PassTimingsForTest?.Measure("BracketMatch");
        a = default;
        b = default;
        string line = _document.GetLine(_caretLine);

        if (_caretCol > 0 && IsBracketChar(line[_caretCol - 1]) && IsCodePosition(_caretLine, _caretCol - 1))
        {
            a = (_caretLine, _caretCol - 1);
            return MatchBracket(a, line[_caretCol - 1], out b);
        }
        if (_caretCol < line.Length && IsBracketChar(line[_caretCol]) && IsCodePosition(_caretLine, _caretCol))
        {
            a = (_caretLine, _caretCol);
            return MatchBracket(a, line[_caretCol], out b);
        }
        return false;
    }

    private bool MatchBracket((int Line, int Col) start, char bracket, out (int Line, int Col) match)
    {
        bool found = TryMatchBracket(start, bracket, out match, out int visited);
        PassTimingsForTest?.Visited("BracketMatch", visited);
        return found;
    }

    private bool TryMatchBracket((int Line, int Col) start, char bracket, out (int Line, int Col) match, out int visited)
    {
        match = default;
        visited = 0;
        (char open, char close, int dir) = bracket switch
        {
            '(' => ('(', ')', 1),
            '[' => ('[', ']', 1),
            '{' => ('{', '}', 1),
            ')' => ('(', ')', -1),
            ']' => ('[', ']', -1),
            '}' => ('{', '}', -1),
            _ => ('\0', '\0', 0),
        };
        if (dir == 0)
            return false;

        int depth = 1;
        if (dir > 0)
        {
            int limit = Math.Min(_document.LineCount, start.Line + BracketScanMaxLines);
            for (int ln = start.Line; ln < limit; ln++)
            {
                visited++;
                string s = _document.GetLine(ln);
                for (int c = ln == start.Line ? start.Col + 1 : 0; c < s.Length; c++)
                {
                    char ch = s[c];
                    if ((ch != open && ch != close) || !IsCodePosition(ln, c))
                        continue;
                    if (ch == open)
                        depth++;
                    else if (--depth == 0)
                    {
                        match = (ln, c);
                        return true;
                    }
                }
            }
        }
        else
        {
            int limit = Math.Max(-1, start.Line - BracketScanMaxLines);
            for (int ln = start.Line; ln > limit; ln--)
            {
                visited++;
                string s = _document.GetLine(ln);
                for (int c = ln == start.Line ? start.Col - 1 : s.Length - 1; c >= 0; c--)
                {
                    char ch = s[c];
                    if ((ch != open && ch != close) || !IsCodePosition(ln, c))
                        continue;
                    if (ch == close)
                        depth++;
                    else if (--depth == 0)
                    {
                        match = (ln, c);
                        return true;
                    }
                }
            }
        }
        return false;
    }

    /// <summary>True unless the position falls inside a string or comment token (where brackets are literal).</summary>
    private bool IsCodePosition(int line, int col)
    {
        if ((uint)line >= (uint)_lineTokens.Count)
            return true;
        foreach (var t in _lineTokens[line])
        {
            if (t.Start > col)
                break;
            if (col < t.End)
                return t.Kind
                    is not (
                        TokenKind.StringLiteral
                        or TokenKind.StringEscape
                        or TokenKind.Comment
                        or TokenKind.DocComment
                        or TokenKind.Regex
                    );
        }
        return true;
    }

    // ── Intelligence popup chrome (code.md popup anatomy) ──

    /// <summary>
    /// Paints the shared chrome behind every intelligence popup — completion, hover tooltip,
    /// signature help, code-action menu, Go-to-Symbol picker, diff peek, and the inline rename box:
    /// <c>SurfaceOverlay</c> fill, 1px <c>Border</c>, and a Raise 2 shadow, at the caller's radius (each
    /// popup's own code.md anatomy row, or <c>RadiusMd</c> where code.md is silent). One helper keeps
    /// all seven visually identical apart from size/radius. The six intelligence popups (not the rename
    /// box, which stays instant) wrap this call in <see cref="ApplyPopupMotion"/> for the §7 Pop fade/scale.
    /// </summary>
    private static void PaintPopupChrome(
        IDrawingContext ctx,
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color? border = null
    )
    {
        var shadows = Tokens.Raise2.Span;
        for (int i = shadows.Length - 1; i >= 0; i--)
            if (!shadows[i].Inset)
                ctx.DrawBoxShadow(x, y, w, h, radius, shadows[i]);
        ctx.FillRoundedRectWithBorder(x, y, w, h, radius, Tokens.SurfaceOverlay, border ?? Tokens.Border, 1f);
    }

    /// <summary>
    /// Apply a popup's Pop motion (code.md: "fade + 0.98→1 scale from the caret") around its entire paint
    /// call — chrome and content both. Fade is an opacity layer; scale is a zoom about the popup's own
    /// anchor corner (<paramref name="pivotX"/>/<paramref name="pivotY"/>), which the caller must already
    /// have clamped into the viewport. D2D composes Translate/Scale in world space (post-multiply), so the
    /// pivot is mapped to world space first — the same pattern as <c>OverlayMotion.Apply</c> / Viewbox.
    /// Callers pair this with <c>ctx.SaveState()</c>/<c>ctx.RestoreState(...)</c> to unwind both the opacity
    /// layer and the transform.
    /// </summary>
    private static void ApplyPopupMotion(IDrawingContext ctx, PopupMotion motion, float pivotX, float pivotY)
    {
        ctx.PushOpacity(motion.Opacity);
        float scale = motion.Scale;
        if (scale == 1f)
            return;
        var (wx, wy) = ctx.TransformPoint(pivotX, pivotY);
        ctx.Translate(-wx, -wy);
        ctx.Scale(scale, scale);
        ctx.Translate(wx, wy);
    }

    private bool _popupPaintedLastFrame;

    private bool AnyPopupShown() =>
        _diffPeekMotion.IsVisible
        || _hoverMotion.IsVisible
        || _signatureMotion.IsVisible
        || _completionMotion.IsVisible
        || _codeActionMotion.IsVisible
        || _renameActive
        || _symbolPickerMotion.IsVisible;

    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        if (!OffscreenRenderScope.IsGating)
            _popupPaintedLastFrame = AnyPopupShown();
        if (_showMinimap)
            PaintMinimap(ctx);
        if (_vbar)
            PaintVScrollbar(ctx);
        if (_hbar)
            PaintHScrollbar(ctx);
        if (_vScrollbarPainter.IsAnimating || _hScrollbarPainter.IsAnimating || _vScroller.IsAnimating || _hScroller.IsAnimating)
            Invalidate();
        if (ShowCopyButton)
            PaintCopyButton(ctx);
        _lightbulbVisibleNow = false;
        if (_codeActionProviders.Count > 0)
            PaintLightbulb(ctx); // sits under the popups; self-gates on whether actions exist at the caret
        // Gated on the shared motion's visibility (Entering/Shown/Leaving), not the logical *Active flag —
        // paint lingers through the leave fade after a popup's logical/input-facing flag has already cleared.
        if (_diffPeekMotion.IsVisible)
            PaintDiffPeek(ctx);
        if (_hoverMotion.IsVisible)
            PaintHover(ctx);
        if (_signatureMotion.IsVisible)
            PaintSignature(ctx);
        if (_completionMotion.IsVisible)
            PaintCompletion(ctx); // completion takes visual precedence over hover/signature
        if (_codeActionMotion.IsVisible)
            PaintCodeActionMenu(ctx);
        if (_renameActive)
            PaintRenameBox(ctx);
        if (_symbolPickerMotion.IsVisible)
            PaintSymbolPicker(ctx);
        // Find bar paints last — topmost, above every other overlay (CodeDisplay.FindBar.cs). Gated on
        // the motion (not IsFindBarVisible) so painting lingers through the close slide's leave fade.
        if (_findBarMotion.IsVisible)
            RenderFindBar(ctx);
    }

    private Rectangle MinimapRect() => new(_contentRect.X + _contentRect.Width - _minimapW, _textTop, _minimapW, _viewTextH);

    private float MinimapScale() => Math.Min(3f, (float)_viewTextH / Math.Max(1, _document.LineCount));

    // A scaled overview: one faint bar per line (length ∝ content, offset ∝ indent), plus a viewport box.
    private void PaintMinimap(IDrawingContext ctx)
    {
        var r = MinimapRect();
        if (r.Width <= 2 || r.Height <= 0)
            return;
        ctx.FillRectangle(r.X, r.Y, r.Width, r.Height, Tokens.SurfaceSunken);

        int total = _document.LineCount;
        float scale = MinimapScale();
        var bar = Tokens.ForegroundMuted;
        int stride = Math.Max(1, (int)(total / Math.Max(1f, r.Height)));
        for (int line = 0; line < total; line += stride)
        {
            string s = _document.GetLine(line);
            int lead = LeadingWhitespace(s);
            int len = s.Length - lead;
            float by = r.Y + line * scale;
            if (by >= r.Y + r.Height)
                break;
            if (len <= 0)
                continue;
            float indent = Math.Min(r.Width * 0.4f, VisualColumn(s, lead) * 0.7f);
            float bw = Math.Min(r.Width - 3 - indent, len * 0.7f);
            ctx.FillRectangle(r.X + 2 + indent, by, Math.Max(1f, bw), Math.Max(1f, scale * 0.8f), bar);
        }

        int topRow = _scrollY / Math.Max(1, _lineHeight);
        int topLine = RowToLine(topRow);
        int botLine = RowToLine(Math.Min(VisibleRowCount() - 1, topRow + _viewTextH / Math.Max(1, _lineHeight)));
        float vy = r.Y + topLine * scale;
        float vh = Math.Max(6f, (botLine - topLine + 1) * scale);
        // code.md minimap: viewport lens = Surface3 @ 50% (α = 128).
        ctx.FillRectangle(r.X, vy, r.Width, vh, Tokens.Surface3.WithAlpha(128));
    }

    private void MinimapScrollTo(int y)
    {
        var r = MinimapRect();
        int total = Math.Max(1, _document.LineCount);
        float scale = MinimapScale();
        int targetLine = Math.Clamp((int)((y - r.Y) / Math.Max(0.001f, scale)), 0, total - 1);
        _vScroller.SnapTo(Math.Clamp(LineToRow(targetLine) * _lineHeight - _viewTextH / 2, 0, _maxScrollY));
        Invalidate();
    }

    /// <summary>The document line the minimap maps a y-coordinate to (test hook).</summary>
    internal int DebugMinimapLineAt(int y)
    {
        EnsureInputLayout();
        var r = MinimapRect();
        return Math.Clamp((int)((y - r.Y) / Math.Max(0.001f, MinimapScale())), 0, Math.Max(0, _document.LineCount - 1));
    }

    private readonly ScrollbarPainter _vScrollbarPainter = new();
    private readonly ScrollbarPainter _hScrollbarPainter = new(horizontal: true);

    private Rectangle VScrollbarTrack() =>
        new(_contentRect.X + _contentRect.Width - _minimapW - ScrollbarSize, _textTop, ScrollbarSize, _viewTextH);

    private Rectangle HScrollbarTrack() =>
        new(_textX, _contentRect.Y + _contentRect.Height - ScrollbarSize, _viewTextW, ScrollbarSize);

    // Content size is viewport + max scroll (not raw line/column extent) so the painter's
    // scroll range matches the layout's, which accounts for folding and word wrap.
    private void PaintVScrollbar(IDrawingContext ctx)
    {
        _vScrollbarPainter.SyncState(_hoverV, _draggingV);
        _vScrollbarPainter.Paint(ctx, VScrollbarTrack(), _scrollY, _viewTextH + _maxScrollY, _viewTextH, Tokens);
    }

    private void PaintHScrollbar(IDrawingContext ctx)
    {
        _hScrollbarPainter.SyncState(_hoverH, _draggingH);
        _hScrollbarPainter.Paint(ctx, HScrollbarTrack(), _scrollX, _viewTextW + _maxScrollX, _viewTextW, Tokens);
    }

    private Rectangle CopyButtonRect()
    {
        int bx = _contentRect.X + _contentRect.Width - _minimapW - CopyBtnSize - CopyBtnMargin - (_vbar ? ScrollbarSize : 0);
        int by = _contentRect.Y + CopyBtnMargin;
        return new Rectangle(bx, by, CopyBtnSize, CopyBtnSize);
    }

    internal Rectangle CopyButtonRectForTest() => CopyButtonRect();

    private void PaintCopyButton(IDrawingContext ctx)
    {
        var r = CopyButtonRect();
        // C-15 state half (code.md copy states): a GHOST button — no rest fill or border; hover
        // steps one rung above the block's own SurfaceSunken plate (Surface2), pressed one
        // further (Surface3), resolved host-relatively via restFill Sunken.
        if (_copyPressed)
            ctx.FillRoundedRect(
                r.X,
                r.Y,
                r.Width,
                r.Height,
                Tokens.RadiusSm,
                Tokens.PressStepFor(HostSurface, SurfaceLevel.Sunken)
            );
        else if (_copyHover)
            ctx.FillRoundedRect(
                r.X,
                r.Y,
                r.Width,
                r.Height,
                Tokens.RadiusSm,
                Tokens.HoverStepFor(HostSurface, SurfaceLevel.Sunken)
            );

        var kind = _copied ? IconKind.Check : IconKind.Copy;
        var color =
            _copied ? Tokens.Success.Base
            : _copyHover ? Tokens.Foreground
            : Tokens.ForegroundMuted;
        float ix = r.X + (r.Width - CopyIconSize) / 2f;
        float iy = r.Y + (r.Height - CopyIconSize) / 2f;
        IconPainter.Stroke(ctx, kind, ix, iy, CopyIconSize, color);
    }
}
