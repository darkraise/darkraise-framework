using System.Diagnostics;
using Darkraise.Git.Diff;
using Darkraise.Git.Staging;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls;

// Line backgrounds, intra-line highlights and hunk header fill. Null Palette means theme-token defaults.
public sealed record DiffViewColors(Color AddedLine, Color DeletedLine, Color AddedWord, Color DeletedWord, Color HunkHeader)
{
    // The tint over selected lines; null uses the theme's selection fill.
    public Color? Selection { get; init; }
}

// What the button of a too-large (truncated) diff does.
public enum DiffTooLargeAction
{
    ShowAnyway,
    OpenExternally,
}

// A row-virtualized diff of one file: unified or side by side, with hunk headers, line numbers, added/deleted
// backgrounds, intra-line highlights, hunk action buttons and, when allowed, line selection for partial staging.
public sealed class DiffView : Control
{
    private const int VkPrior = 0x21;
    private const int VkNext = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkUp = 0x26;
    private const int VkDown = 0x28;
    private const int VkEscape = 0x1B;
    private const int VkShift = 0x10;
    private const float ButtonHeight = 16f;

    // The gap above the too-large button, the button (4 px taller than a hunk button) and its focus ring.
    private const float TooLargeButtonSpace = 4f + ButtonHeight + 4f + 2f;
    private const float SelectionBarWidth = 3f;
    private const int HorizontalStep = 48;

    // A diff over either builds its layout on the thread pool.
    internal const int AsyncLayoutLines = 20_000;
    internal const int AsyncLayoutCharacters = 1_000_000;

    private static readonly DiffLayoutResult EmptyLayout = new([], 3, 0);

    private readonly ScrollbarPainter _scrollbar = new();
    private readonly ScrollbarPainter _horizontalScrollbar = new(horizontal: true);
    private readonly List<(int Hunk, DiffHunkAction Action, float X, float Y, float Width)> _buttons = [];
    private FileDiff? _diff;
    private DiffViewMode _mode;
    private DiffLayoutResult _layout = EmptyLayout;
    private LayoutState _layoutState;
    private int _layoutGeneration;
    private string _layoutFailedText = "This diff could not be shown.";
    private bool _showHunkActions;
    private IReadOnlyList<DiffHunkAction> _hunkActions = [];
    private string? _emptyText;
    private Func<DiffViewColors>? _palette;
    private int _rowHeight = 20;
    private int _offset;
    private int _horizontal;
    private float _charWidth = 7f;
    private DiffLayoutResult? _measuredLayout;
    private float _measuredFontSize;
    private double _measuredWidth;
    private (float X, float Y, float Width, float Height)? _tooLargeButton;
    private DiffTooLargeAction _tooLargeAction;
    private string _tooLargeText = "This diff is too large to show.";
    private string _openExternallyText = "Open";
    private string _busyText = "Opening…";
    private Func<CancellationToken, Task>? _openExternally;
    private CancellationTokenSource? _open;
    private readonly DiffSelection _selection = new();
    private bool _allowLineSelection;
    private bool _selecting;
    private Func<bool> _shiftDown = IsShiftKeyDown;

    private enum LayoutState
    {
        Ready,
        Preparing,
        Failed,
    }

    public DiffView()
    {
        Focusable = true;
    }

    public event EventHandler<DiffHunkActionEventArgs>? HunkActionRequested;

    // Raised by the too-large button under DiffTooLargeAction.ShowAnyway.
    public event EventHandler? ShowFullDiffRequested;

    // Raised when SelectedLines changes, by the mouse, ClearSelection or a new Diff.
    public event EventHandler? SelectionChanged;

    // Raised once a new Diff or Mode is laid out or its layout failed: before the setter returns for a small diff, later for
    // a large one, which shows "Preparing diff…" until then. A large diff's event comes through the message loop, on the UI
    // thread; before the loop is initialized it is raised on the pool thread that built the layout.
    public event EventHandler? LayoutChanged;

    // Replacing the diff scrolls back to the top and clears the selection.
    public FileDiff? Diff
    {
        get => _diff;
        set
        {
            _diff = value;
            _offset = 0;
            _horizontal = 0;
            _currentChange = -1;
            CancelOpen();
            EndSelecting();
            var cleared = _selection.Clear();
            Rebuild();
            if (cleared)
                OnSelectionChanged();
        }
    }

    // The selection is kept as line references, so it survives the switch; only the range anchor resets.
    public DiffViewMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value)
                return;
            _mode = value;
            _selection.ResetAnchor();
            Rebuild();
        }
    }

    // Click, shift-click and drag select added and deleted lines. Turning it off clears the selection; hosts turn
    // it off for diffs that only apply as a whole file.
    public bool AllowLineSelection
    {
        get => _allowLineSelection;
        set
        {
            _allowLineSelection = value;
            if (!value)
            {
                EndSelecting();
                ClearSelection();
            }
            Invalidate();
        }
    }

    public IReadOnlySet<DiffLineRef> SelectedLines => _selection.Lines.ToHashSet();

    public void ClearSelection()
    {
        if (_selection.Clear())
            OnSelectionChanged();
    }

    public bool ShowHunkActions
    {
        get => _showHunkActions;
        set
        {
            _showHunkActions = value;
            _buttons.Clear();
            Invalidate();
        }
    }

    // Which buttons a hunk header shows when ShowHunkActions is on, right-aligned in list order.
    public IReadOnlyList<DiffHunkAction> HunkActions
    {
        get => _hunkActions;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _hunkActions = value;
            _buttons.Clear();
            Invalidate();
        }
    }

    // Shown when Diff is null.
    public string? EmptyText
    {
        get => _emptyText;
        set
        {
            _emptyText = value;
            Invalidate();
        }
    }

    // Whether a too-large diff offers to show it anyway or to open it outside the view.
    public DiffTooLargeAction TooLargeAction
    {
        get => _tooLargeAction;
        set
        {
            _tooLargeAction = value;
            Invalidate();
        }
    }

    // Shown for a truncated diff, above its button.
    public string TooLargeText
    {
        get => _tooLargeText;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _tooLargeText = value;
            Invalidate();
        }
    }

    // The button's caption under DiffTooLargeAction.OpenExternally.
    public string OpenExternallyText
    {
        get => _openExternallyText;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _openExternallyText = value;
            Invalidate();
        }
    }

    // The button's caption while OpenExternally's task runs.
    public string BusyText
    {
        get => _busyText;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _busyText = value;
            Invalidate();
        }
    }

    // Opens the diff outside the view. The button is busy until the task ends; the token is cancelled when the diff is
    // replaced or the view disposed. A failure is dropped here, so the handler reports its own. Null shows no button.
    public Func<CancellationToken, Task>? OpenExternally
    {
        get => _openExternally;
        set
        {
            _openExternally = value;
            Invalidate();
        }
    }

    // Shown when laying out the diff fails, until the next Diff or Mode.
    public string LayoutFailedText
    {
        get => _layoutFailedText;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _layoutFailedText = value;
            Invalidate();
        }
    }

    // Read on every paint, so a palette derived from the theme follows theme changes.
    public Func<DiffViewColors>? Palette
    {
        get => _palette;
        set
        {
            _palette = value;
            Invalidate();
        }
    }

    public int RowHeight
    {
        get => _rowHeight;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _rowHeight = value;
            // The button targets were placed at the old row height; the next paint places them again.
            _buttons.Clear();
            _tooLargeButton = null;
            RequestHostLayout();
            Invalidate();
        }
    }

    // The height that shows every row (or the placeholder) without scrolling, with the horizontal scrollbar under them when a
    // line is wider than the text column at the view's width; hosts size inline diffs from it.
    public int ContentHeight => ContentHeightAt(ContentBounds.Width);

    // At this height no row scrolls, so the text column is the full content width: no vertical strip narrows it.
    private int ContentHeightAt(int contentWidth) =>
        Placeholder == DiffPlaceholder.None
            ? RowsHeight + (HorizontallyOverflowingAt(contentWidth) ? ScrollbarPainter.StripWidth : 0)
            : _rowHeight * 4;

    // A view not yet given a width has no text column to overflow.
    private bool HorizontallyOverflowingAt(int rowWidth) => rowWidth > 0 && HorizontalRange(rowWidth).Max > 0;

    private int RowsHeight => _layout.Rows.Count * _rowHeight;

    private DiffPlaceholder Placeholder =>
        _layoutState switch
        {
            LayoutState.Preparing => DiffPlaceholder.Preparing,
            LayoutState.Failed => DiffPlaceholder.Failed,
            _ => DiffLayout.PlaceholderFor(_diff),
        };

    internal IReadOnlyList<DiffRow> Rows => _layout.Rows;

    internal int ScrollOffset => _offset;

    internal int HorizontalOffset => _horizontal;

    // Tests stand in for the keyboard: modifiers are not passed to mouse hooks (Win32UI digest 5.5).
    internal Func<bool> ShiftDown
    {
        get => _shiftDown;
        set => _shiftDown = value;
    }

    // The renderer's content box (border and padding inset) in control coordinates: the one rectangle that painting,
    // hit testing and the scrollbar share, since mouse coordinates are relative to the control's outer edge.
    private Rectangle ContentBounds
    {
        get
        {
            var border = CurrentBoxStyle.EffectiveBorderThickness;
            var left = (int)MathF.Ceiling(border.Left);
            var top = (int)MathF.Ceiling(border.Top);
            var right = (int)MathF.Ceiling(border.Right);
            var bottom = (int)MathF.Ceiling(border.Bottom);
            return new Rectangle(
                left + Padding.Left,
                top + Padding.Top,
                Math.Max(0, Width - left - right - Padding.Horizontal),
                Math.Max(0, Height - top - bottom - Padding.Vertical)
            );
        }
    }

    private int ViewportHeight => ContentBounds.Height;

    private bool Overflowing => Placeholder == DiffPlaceholder.None && RowsHeight > RowsViewport;

    private int RowWidth => ContentBounds.Width - (Overflowing ? ScrollbarPainter.StripWidth : 0);

    // A line wider than its text column puts a horizontal scrollbar along the bottom. It is decided at the width the rows
    // alone leave (less the vertical strip when they overflow): a strip that then makes the rows overflow narrows the text
    // column, which only widens the overflow, so the two strips never contradict each other.
    private bool HorizontalOverflowing
    {
        get
        {
            if (Placeholder != DiffPlaceholder.None)
                return false;
            var content = ContentBounds;
            return HorizontallyOverflowingAt(content.Width - (RowsHeight > content.Height ? ScrollbarPainter.StripWidth : 0));
        }
    }

    // The height the rows scroll in: the content box above the horizontal strip.
    private int RowsViewport => ViewportHeight - (HorizontalOverflowing ? ScrollbarPainter.StripWidth : 0);

    private Rectangle Track
    {
        get
        {
            var content = ContentBounds;
            return Overflowing
                ? new Rectangle(
                    content.X + content.Width - ScrollbarPainter.StripWidth,
                    content.Y,
                    ScrollbarPainter.StripWidth,
                    RowsViewport
                )
                : default;
        }
    }

    // The horizontal strip spans the rows' width, leaving the corner beside the vertical strip empty.
    private Rectangle HorizontalTrack
    {
        get
        {
            var content = ContentBounds;
            return HorizontalOverflowing
                ? new Rectangle(
                    content.X,
                    content.Y + content.Height - ScrollbarPainter.StripWidth,
                    RowWidth,
                    ScrollbarPainter.StripWidth
                )
                : default;
        }
    }

    public override Size MeasureOverride(Size available) =>
        new(
            HasExplicitWidth ? AuthoredWidth
                : available.Width < int.MaxValue / 2 ? available.Width
                : 600,
            HasExplicitHeight ? AuthoredHeight
                : available.Height < int.MaxValue / 2 ? available.Height
                : InflateByBoxInsets(new Size(0, ContentHeightAt(MeasuredContentWidth(available)))).Height
        );

    // The content width the measure lays the rows out at: the width it returns, less the border and padding.
    private int MeasuredContentWidth(Size available)
    {
        var width =
            HasExplicitWidth ? AuthoredWidth
            : available.Width < int.MaxValue / 2 ? available.Width
            : 600;
        return width - InflateByBoxInsets(new Size(0, 0)).Width;
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var tokens = Tokens;
        var state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);
        ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, tokens.SurfaceBase);
        _buttons.Clear();
        _tooLargeButton = null;

        var fontSize = tokens.FontSizeSmall;
        _charWidth = ctx.MeasureText("0000000000", ThemeTokens.FontFamilyMono, fontSize, 0).Width / 10f;
        var placeholder = Placeholder;
        if (placeholder != DiffPlaceholder.None)
        {
            PaintPlaceholder(ctx, tokens, contentArea, placeholder);
        }
        else
        {
            MeasureWidestLine(ctx, fontSize);
            _horizontal = Math.Clamp(_horizontal, 0, MaxHorizontalOffset());
            _offset = DiffLayout.ClampOffset(_offset, RowsHeight, RowsViewport);
            var colors = _palette?.Invoke() ?? DefaultColors(tokens);
            var columns = DiffLayout.Columns(_layout.NumberDigits, _charWidth, RowWidth);
            var rowsViewport = RowsViewport;
            var rowsState = ctx.SaveState();
            ctx.SetClip(contentArea.X, contentArea.Y, contentArea.Width, rowsViewport);
            var (first, last) = DiffLayout.VisibleRows(_offset, rowsViewport, _rowHeight, _layout.Rows.Count);
            for (var i = first; i <= last; i++)
            {
                var top = contentArea.Y + i * _rowHeight - _offset;
                PaintRow(ctx, tokens, colors, columns, _layout.Rows[i], contentArea.X, top, fontSize);
            }
            if (_mode == DiffViewMode.SideBySide)
            {
                var x = contentArea.X + columns.Half;
                ctx.DrawLine(x, contentArea.Y, x, contentArea.Y + rowsViewport, tokens.BorderSubtle, 1f);
            }
            ctx.RestoreState(rowsState);
            if (Overflowing)
            {
                _scrollbar.Paint(ctx, Track, _offset, RowsHeight, rowsViewport, tokens);
                if (_scrollbar.IsAnimating)
                    Invalidate();
            }
            if (HorizontalOverflowing)
            {
                var (visible, max) = HorizontalRange(RowWidth);
                _horizontalScrollbar.Paint(ctx, HorizontalTrack, _horizontal, visible + max, visible, tokens);
                if (_horizontalScrollbar.IsAnimating)
                    Invalidate();
            }
        }

        if (IsFocusVisible)
            ctx.DrawRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, tokens.BorderFocus, 1f);
        ctx.RestoreState(state);
    }

    private static DiffViewColors DefaultColors(ThemeTokens tokens) =>
        new(
            ThemeTokens.SelectionFillFor(tokens.Success),
            ThemeTokens.SelectionFillFor(tokens.Destructive),
            tokens.Success.Base.WithAlpha(80),
            tokens.Destructive.Base.WithAlpha(80),
            ThemeTokens.SelectionFillFor(tokens.Info)
        );

    private void PaintRow(
        IDrawingContext ctx,
        ThemeTokens tokens,
        DiffViewColors colors,
        DiffColumns columns,
        DiffRow row,
        float left,
        float top,
        float fontSize
    )
    {
        var width = RowWidth;
        if (row.Kind == DiffRowKind.HunkHeader)
        {
            ctx.FillRectangle(left, top, width, _rowHeight, colors.HunkHeader);
            ctx.DrawText(
                row.Header,
                ThemeTokens.FontFamilyMono,
                fontSize,
                0,
                tokens.ForegroundMuted,
                left + DiffLayout.TextPadding,
                top,
                width,
                _rowHeight,
                hAlign: 0,
                vAlign: 1
            );
            if (_showHunkActions && _hunkActions.Count > 0)
                PaintButtons(ctx, tokens, row.HunkIndex, left, left + width, top, fontSize);
            return;
        }

        if (row.Kind == DiffRowKind.Line)
        {
            var cell = row.Left!;
            PaintBackground(ctx, colors, cell, left, top, width);
            PaintSelection(ctx, tokens, colors, row.HunkIndex, cell, left, top, width);
            PaintNumber(ctx, tokens, cell.OldNumber, left, top, columns.Gutter, fontSize);
            PaintNumber(ctx, tokens, cell.NewNumber, left + columns.Gutter, top, columns.Gutter, fontSize);
            PaintText(ctx, tokens, colors, cell, left + columns.Gutter * 2f, left + width, top, fontSize);
            return;
        }

        PaintSide(ctx, tokens, colors, columns, row, row.Left, isLeft: true, left, left + columns.Half, top, fontSize);
        PaintSide(ctx, tokens, colors, columns, row, row.Right, isLeft: false, left + columns.Half, left + width, top, fontSize);
    }

    private void PaintSide(
        IDrawingContext ctx,
        ThemeTokens tokens,
        DiffViewColors colors,
        DiffColumns columns,
        DiffRow row,
        DiffCell? cell,
        bool isLeft,
        float left,
        float right,
        float top,
        float fontSize
    )
    {
        if (cell is null)
        {
            ctx.FillRectangle(left, top, right - left, _rowHeight, tokens.SurfaceSunken);
            return;
        }
        PaintBackground(ctx, colors, cell, left, top, right - left);
        PaintSelection(ctx, tokens, colors, row.HunkIndex, cell, left, top, right - left);
        PaintNumber(ctx, tokens, isLeft ? cell.OldNumber : cell.NewNumber, left, top, columns.Gutter, fontSize);
        PaintText(ctx, tokens, colors, cell, left + columns.Gutter, right, top, fontSize);
    }

    private void PaintBackground(IDrawingContext ctx, DiffViewColors colors, DiffCell cell, float left, float top, float width)
    {
        if (cell.Kind == DiffLineKind.Added)
            ctx.FillRectangle(left, top, width, _rowHeight, colors.AddedLine);
        else if (cell.Kind == DiffLineKind.Deleted)
            ctx.FillRectangle(left, top, width, _rowHeight, colors.DeletedLine);
    }

    // A selected line keeps its added/deleted color under a tint, with a bar at its left edge.
    private void PaintSelection(
        IDrawingContext ctx,
        ThemeTokens tokens,
        DiffViewColors colors,
        int hunk,
        DiffCell cell,
        float left,
        float top,
        float width
    )
    {
        if (
            cell.Kind is not (DiffLineKind.Added or DiffLineKind.Deleted)
            || !_selection.Contains(new DiffLineRef(hunk, cell.Line))
        )
            return;
        ctx.FillRectangle(left, top, width, _rowHeight, colors.Selection ?? tokens.SelectionFill);
        ctx.FillRectangle(left, top, SelectionBarWidth, _rowHeight, tokens.Primary.Base);
    }

    private void PaintNumber(
        IDrawingContext ctx,
        ThemeTokens tokens,
        int? number,
        float left,
        float top,
        float gutter,
        float fontSize
    )
    {
        if (number is null)
            return;
        ctx.DrawText(
            DiffLayout.Number(number),
            ThemeTokens.FontFamilyMono,
            fontSize,
            0,
            tokens.ForegroundSubtle,
            left,
            top,
            gutter - DiffLayout.NumberPadding,
            _rowHeight,
            hAlign: 2,
            vAlign: 1
        );
    }

    // The marker column stays put; the text scrolls horizontally inside its own clip.
    private void PaintText(
        IDrawingContext ctx,
        ThemeTokens tokens,
        DiffViewColors colors,
        DiffCell cell,
        float markerLeft,
        float right,
        float top,
        float fontSize
    )
    {
        var marker = DiffLayout.Marker(cell.Kind);
        if (marker.Length > 0)
        {
            var markerColor = cell.Kind == DiffLineKind.Added ? tokens.Success.Base : tokens.Destructive.Base;
            ctx.DrawText(
                marker,
                ThemeTokens.FontFamilyMono,
                fontSize,
                0,
                markerColor,
                markerLeft,
                top,
                DiffLayout.MarkerWidth,
                _rowHeight,
                hAlign: 1,
                vAlign: 1
            );
        }

        var textLeft = markerLeft + DiffLayout.MarkerWidth + DiffLayout.TextPadding;
        if (right <= textLeft)
            return;
        var state = ctx.SaveState();
        ctx.SetClip(textLeft, top, right - textLeft, _rowHeight);
        var x = textLeft - _horizontal;
        var text = cell.Text;
        var span = cell.Highlight;
        if (cell.CellStops is not null)
        {
            var window = DiffLayout.TextWindow(
                cell,
                _horizontal,
                _charWidth,
                right - textLeft,
                value => TextWidth(ctx, value, fontSize)
            );
            x = (float)(textLeft + window.X);
            text = text[window.Start..window.End];
            var from = Math.Max(span.Start, window.Start);
            var to = Math.Min(span.Start + span.Length, window.End);
            span = from < to ? new DiffSpan(from - window.Start, to - from) : DiffSpan.None;
        }
        if (!span.IsEmpty)
        {
            var word = cell.Kind == DiffLineKind.Added ? colors.AddedWord : colors.DeletedWord;
            var start = TextWidth(ctx, text[..span.Start], fontSize);
            var length = TextWidth(ctx, text.Substring(span.Start, span.Length), fontSize);
            ctx.FillRectangle(x + start, top, length, _rowHeight, word);
        }
        var color = cell.Kind == DiffLineKind.NoNewlineMarker ? tokens.ForegroundMuted : tokens.Foreground;
        ctx.DrawText(text, ThemeTokens.FontFamilyMono, fontSize, 0, color, x, top, right - x, _rowHeight, hAlign: 0, vAlign: 1);
        ctx.RestoreState(state);
    }

    private void PaintButtons(
        IDrawingContext ctx,
        ThemeTokens tokens,
        int hunk,
        float left,
        float right,
        float top,
        float fontSize
    )
    {
        var y = top + (_rowHeight - ButtonHeight) / 2f;
        float Measure(string text) => ctx.MeasureText(text, tokens.FontFamily, fontSize, 0).Width;
        var selected = DiffLayout.LabelLines(_hunkActions, right, left, Measure, _selection.CountInHunk(hunk));
        foreach (var (action, x, width) in DiffLayout.ActionButtons(_hunkActions, right, Measure, selected, left))
        {
            var border = action == DiffHunkAction.Discard ? tokens.Destructive.Base : tokens.Border;
#pragma warning disable DRUI020 // hunk-button corner radius is button-shape geometry at the fixed 16 px button height
            ctx.FillRoundedRectWithBorder(x, y, width, ButtonHeight, 3f, tokens.SurfaceRaised, border, 1f);
#pragma warning restore DRUI020
            ctx.DrawText(
                DiffLayout.ActionText(action, selected),
                tokens.FontFamily,
                fontSize,
                0,
                tokens.Foreground,
                x,
                y,
                width,
                ButtonHeight,
                hAlign: 1,
                vAlign: 1
            );
            _buttons.Add((hunk, action, x, y, width));
        }
    }

    private void PaintPlaceholder(IDrawingContext ctx, ThemeTokens tokens, Rectangle area, DiffPlaceholder placeholder)
    {
        var fontSize = tokens.FontSizeSmall;
        var message = placeholder switch
        {
            DiffPlaceholder.Empty => _emptyText ?? "",
            DiffPlaceholder.Binary => "Binary file not shown.",
            DiffPlaceholder.Truncated => _tooLargeText,
            DiffPlaceholder.Preparing => "Preparing diff…",
            DiffPlaceholder.Failed => _layoutFailedText,
            _ => DiffLayout.NoContentText(_diff!),
        };
        var external = _tooLargeAction == DiffTooLargeAction.OpenExternally;
        var hasButton = placeholder == DiffPlaceholder.Truncated && !(external && _openExternally is null);
        var top = area.Y + _rowHeight;
        var textHeight = PaintPlaceholderMessage(ctx, tokens, area, message, top, hasButton);
        if (!hasButton)
            return;

        var busy = external && _open is not null;
        var label =
            busy ? _busyText
            : external ? _openExternallyText
            : "Show anyway";
        var width = ctx.MeasureText(label, tokens.FontFamily, fontSize, 0).Width + DiffLayout.ActionPadding * 2f;
        var x = area.X + (area.Width - width) / 2f;
        var y = top + textHeight + 4f;
#pragma warning disable DRUI020 // too-large button corner radius is button-shape geometry at the fixed 20 px button height
        ctx.FillRoundedRectWithBorder(x, y, width, ButtonHeight + 4f, 3f, tokens.SurfaceRaised, tokens.Border, 1f);
#pragma warning restore DRUI020
        ctx.DrawText(
            label,
            tokens.FontFamily,
            fontSize,
            0,
            busy ? tokens.ForegroundMuted : tokens.Foreground,
            x,
            y,
            width,
            ButtonHeight + 4f,
            hAlign: 1,
            vAlign: 1
        );
        // The button is not in the Tab order: Enter or Space on the focused view presses it, so keyboard focus shows on it.
        if (IsFocusVisible)
#pragma warning disable DRUI020 // the ring follows the button's 3 px corner, 2 px out
            ctx.DrawRoundedRect(x - 2f, y - 2f, width + 4f, ButtonHeight + 8f, 5f, tokens.BorderFocus, 1f);
#pragma warning restore DRUI020
        _tooLargeButton = (x, y, width, ButtonHeight + 4f);
    }

    // The message wraps to the content width less SpacingSm a side, each line centred, from one row below the top. A message
    // taller than a row is top-aligned in a box of its height, and one taller than the space left above the button (or the
    // pane) is clipped at that box's bottom, so its start stays readable. Returns the box's height.
    private float PaintPlaceholderMessage(
        IDrawingContext ctx,
        ThemeTokens tokens,
        Rectangle area,
        string message,
        float top,
        bool hasButton
    )
    {
        var fontSize = tokens.FontSizeSmall;
        var padding = (float)tokens.SpacingSm;
        var x = area.X + padding;
        var width = Math.Max(1f, area.Width - padding * 2f);
        var measured = ctx.MeasureText(message, tokens.FontFamily, fontSize, 0, width, wordWrap: true).Height;
        var tall = measured > _rowHeight;
        var height = tall ? measured : _rowHeight;
        var room = area.Bottom - top - (hasButton ? TooLargeButtonSpace : 0f);
        var clipped = height > room;
        if (clipped)
        {
            height = Math.Max(0f, room);
            ctx.SetClip(area.X, (int)top, area.Width, (int)height);
        }
        ctx.DrawText(
            message,
            tokens.FontFamily,
            fontSize,
            0,
            tokens.ForegroundMuted,
            x,
            top,
            width,
            height,
            hAlign: 1,
            vAlign: tall ? 0 : 1,
            wordWrap: true
        );
        if (clipped)
            ctx.ResetClip();
        return height;
    }

    private void ClickTooLargeButton()
    {
        if (_tooLargeAction == DiffTooLargeAction.ShowAnyway)
        {
            ShowFullDiffRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (_open is not null || _openExternally is not { } handler)
            return;
        _open = new CancellationTokenSource();
        Invalidate();
        _ = RunOpenAsync(handler, _open);
    }

    // The button belongs to the newest open: an older one that ignored its cancellation ends without a trace.
    private async Task RunOpenAsync(Func<CancellationToken, Task> handler, CancellationTokenSource open)
    {
        try
        {
            await handler(open.Token);
        }
        catch (Exception)
        {
            // The handler reports its own failure.
        }
        if (!ReferenceEquals(_open, open))
            return;
        _open = null;
        Invalidate();
    }

    // Cleared before the cancel, which can run the handler's continuation here. The source is not disposed: the handler may
    // still hold its token.
    private void CancelOpen()
    {
        var open = _open;
        _open = null;
        open?.Cancel();
    }

    protected override void OnDisposing()
    {
        CancelOpen();
        base.OnDisposing();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        if (_tooLargeButton is { } target && Inside(x, y, target.X, target.Y, target.Width, target.Height))
        {
            ClickTooLargeButton();
            return;
        }
        foreach (var (hunk, action, bx, by, width) in _buttons)
        {
            if (Inside(x, y, bx, by, width, ButtonHeight))
            {
                HunkActionRequested?.Invoke(this, new DiffHunkActionEventArgs(hunk, action));
                return;
            }
        }
        if (_scrollbar.BeginDrag(Track, x, y, _offset, RowsHeight, RowsViewport) is int offset)
        {
            ScrollTo(offset);
            if (_scrollbar.IsDragging)
                CaptureMouse();
            return;
        }
        var (visible, max) = HorizontalRange(RowWidth);
        if (_horizontalScrollbar.BeginDrag(HorizontalTrack, x, y, _horizontal, visible + max, visible) is int left)
        {
            ScrollHorizontally(left);
            if (_horizontalScrollbar.IsDragging)
                CaptureMouse();
            return;
        }
        var content = ContentBounds;
        if (_allowLineSelection && Inside(x, y, content.X, content.Y, content.Width, content.Height))
            BeginSelecting(y - content.Y);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_selecting)
        {
            DragSelection(y - ContentBounds.Y);
            return;
        }
        if (_scrollbar.IsDragging)
        {
            ScrollTo(_scrollbar.DragTo(Track, x, y, RowsHeight, RowsViewport));
            return;
        }
        if (_horizontalScrollbar.IsDragging)
        {
            var (visible, max) = HorizontalRange(RowWidth);
            ScrollHorizontally(_horizontalScrollbar.DragTo(HorizontalTrack, x, y, visible + max, visible));
            return;
        }
        var vertical = Overflowing ? _scrollbar.UpdateHover(Track, x, y) : _scrollbar.ClearHover();
        var horizontal = HorizontalOverflowing
            ? _horizontalScrollbar.UpdateHover(HorizontalTrack, x, y)
            : _horizontalScrollbar.ClearHover();
        if (vertical || horizontal)
            Invalidate();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;
        if (_selecting)
        {
            _selecting = false;
            ReleaseMouseCapture();
            return;
        }
        if (!EndScrollbarDrag())
            return;
        ReleaseMouseCapture();
        Invalidate();
    }

    // Ends the drag of whichever scrollbar has one; false when neither does.
    private bool EndScrollbarDrag()
    {
        var dragging =
            _scrollbar.IsDragging ? _scrollbar
            : _horizontalScrollbar.IsDragging ? _horizontalScrollbar
            : null;
        dragging?.EndDrag();
        return dragging is not null;
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        _selecting = false;
        if (EndScrollbarDrag())
            Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        var vertical = _scrollbar.ClearHover();
        if (_horizontalScrollbar.ClearHover() || vertical)
            Invalidate();
    }

    // The wheel scrolls three rows a notch; a horizontal wheel or Shift+wheel scrolls the text sideways.
    protected internal override bool OnMouseWheel(in MouseWheelInput e)
    {
        // Scrolling while the rows are away would clamp the offsets the prepared layout comes back to.
        if (Placeholder != DiffPlaceholder.None)
            return false;
        if (e.Horizontal || (e.Modifiers & KeyModifiers.Shift) != 0)
        {
            var step = (int)MathF.Round(e.Delta / 120f * HorizontalStep);
            return ScrollHorizontally(e.Horizontal ? _horizontal + step : _horizontal - step);
        }
        if (!Overflowing)
            return false;
        return ScrollTo(_offset - (int)MathF.Round(e.Delta / 120f * 3f * _rowHeight));
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (keyCode == VkEscape && _selection.Lines.Count > 0)
        {
            ClearSelection();
            return true;
        }
        // A placeholder has nothing to scroll; Enter or Space presses its too-large button where the last paint placed one.
        if (Placeholder != DiffPlaceholder.None)
        {
            if ((keyCode == VkReturn || keyCode == VkSpace) && _tooLargeButton is not null)
            {
                ClickTooLargeButton();
                return true;
            }
            return base.OnKeyDown(keyCode);
        }
        var page = Math.Max(_rowHeight, RowsViewport - _rowHeight);
        int? target = keyCode switch
        {
            VkUp => _offset - _rowHeight,
            VkDown => _offset + _rowHeight,
            VkPrior => _offset - page,
            VkNext => _offset + page,
            VkHome => 0,
            VkEnd => int.MaxValue / 2,
            _ => null,
        };
        if (target is not { } offset)
            return base.OnKeyDown(keyCode);
        ScrollTo(offset);
        return true;
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        Invalidate();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        Invalidate();
    }

    internal void PaintForTest(IDrawingContext ctx) => OnPaintContent(ctx, ContentBounds);

    internal void MouseDownForTest(MouseButton button, int x, int y) => OnMouseDown(button, x, y);

    // Clicks the button where the last paint placed it.
    internal void ClickTooLargeButtonForTest()
    {
        var (x, y, width, height) =
            _tooLargeButton ?? throw new InvalidOperationException("The last paint placed no too-large button.");
        OnMouseDown(MouseButton.Left, (int)(x + width / 2f), (int)(y + height / 2f));
    }

    internal void MouseMoveForTest(int x, int y) => OnMouseMove(x, y);

    internal void MouseUpForTest(MouseButton button, int x, int y) => OnMouseUp(button, x, y);

    internal bool MouseWheelForTest(int delta, bool horizontal = false, KeyModifiers modifiers = KeyModifiers.None) =>
        OnMouseWheel(new MouseWheelInput(delta, horizontal, modifiers, 0, 0));

    internal bool KeyDownForTest(int keyCode) => OnKeyDown(keyCode);

    // Null marshals through the message loop. Set before Diff.
    internal Action<Action>? MarshalForTest { get; set; }

    // Null is DiffLayout.Build. Set before Diff.
    internal Func<FileDiff, DiffViewMode, DiffLayoutResult>? BuildForTest { get; set; }

    // The running or last build: complete once its swap has been handed to the UI thread.
    internal Task LayoutBuildForTest { get; private set; } = Task.CompletedTask;

    internal int? LayoutBuildThreadIdForTest { get; private set; }

    internal bool HoldsLayoutForTest =>
        _layout.Rows.Count > 0 || _measuredLayout is { Rows.Count: > 0 } || _changesLayout is { Rows.Count: > 0 };

    private void Rebuild()
    {
        var generation = ++_layoutGeneration;
        if (_diff is not { } diff || DiffLayout.PlaceholderFor(diff) != DiffPlaceholder.None)
        {
            LayoutBuildForTest = Task.CompletedTask;
            _measuredLayout = null;
            _changesLayout = null;
            SwapLayout(EmptyLayout);
            return;
        }

        var mode = _mode;
        var build = BuildForTest ?? DiffLayout.Build;
        if (IsLarge(diff))
        {
            ShowWithoutLayout(LayoutState.Preparing);
            var marshal = MarshalForTest ?? ToUiThread;
            LayoutBuildForTest = Task.Run(() => BuildInBackground(diff, mode, build, marshal, generation));
            return;
        }

        LayoutBuildForTest = Task.CompletedTask;
        LayoutBuildThreadIdForTest = Environment.CurrentManagedThreadId;
        DiffLayoutResult layout;
        try
        {
            layout = build(diff, mode);
        }
        catch
        {
            ShowWithoutLayout(LayoutState.Failed);
            LayoutChanged?.Invoke(this, EventArgs.Empty);
            throw;
        }
        SwapLayout(layout);
    }

    // The characters are summed only under the line limit, so a diff over it is never read on the UI thread.
    private static bool IsLarge(FileDiff diff)
    {
        long lines = 0;
        foreach (var hunk in diff.Hunks)
            lines += hunk.Lines.Count;
        if (lines > AsyncLayoutLines)
            return true;
        long characters = 0;
        foreach (var hunk in diff.Hunks)
        {
            foreach (var line in hunk.Lines)
            {
                characters += line.Text.Length;
                if (characters > AsyncLayoutCharacters)
                    return true;
            }
        }
        return false;
    }

    private void BuildInBackground(
        FileDiff diff,
        DiffViewMode mode,
        Func<FileDiff, DiffViewMode, DiffLayoutResult> build,
        Action<Action> marshal,
        int generation
    )
    {
        DiffLayoutResult? layout = null;
        try
        {
            LayoutBuildThreadIdForTest = Environment.CurrentManagedThreadId;
            layout = build(diff, mode);
        }
        catch (Exception exception)
        {
            // Out of memory included: the view says the diff could not be shown instead of staying on "Preparing diff…".
            Trace.WriteLine($"DiffView: the layout failed: {exception}");
        }
        marshal(() =>
        {
            if (generation != _layoutGeneration || IsDisposed)
                return;
            if (layout is not null)
            {
                SwapLayout(layout);
                return;
            }
            ShowWithoutLayout(LayoutState.Failed);
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    // IsInitialized rather than IsRunning, for the reason AsyncContent gives: a build can end before the pump starts.
    private static void ToUiThread(Action action)
    {
        if (MessageLoop.IsInitialized)
            MessageLoop.BeginInvoke(action);
        else
            action();
    }

    private void SwapLayout(DiffLayoutResult layout)
    {
        _layoutState = LayoutState.Ready;
        _layout = layout;
        _offset = DiffLayout.ClampOffset(_offset, RowsHeight, RowsViewport);
        ShowLayoutState();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    // Drops every reference to the old layout, so a large one is free while the next is built. The scroll offsets stay for
    // the layout to come.
    private void ShowWithoutLayout(LayoutState state)
    {
        _layoutState = state;
        _layout = EmptyLayout;
        _measuredLayout = null;
        _changesLayout = null;
        EndSelecting();
        if (EndScrollbarDrag())
            ReleaseMouseCapture();
        ShowLayoutState();
    }

    private void ShowLayoutState()
    {
        _buttons.Clear();
        _tooLargeButton = null;
        RequestHostLayout();
        Invalidate();
    }

    private int _currentChange = -1;
    private DiffLayoutResult? _changesLayout;
    private List<int> _changeStarts = [];

    /// <summary>Whether <see cref="GoToNextChange"/> has a change to move to.</summary>
    public bool CanGoToNextChange => _currentChange < ChangeStarts().Count - 1;

    /// <summary>Whether <see cref="GoToPreviousChange"/> has a change to move to.</summary>
    public bool CanGoToPreviousChange => _currentChange > 0 && ChangeStarts().Count > 0;

    /// <summary>Scrolls the next run of added or deleted lines to the top, one row of context above it.</summary>
    public void GoToNextChange()
    {
        if (CanGoToNextChange)
            GoToChange(_currentChange + 1);
    }

    /// <summary>Scrolls the previous run of added or deleted lines to the top, one row of context above it.</summary>
    public void GoToPreviousChange()
    {
        if (CanGoToPreviousChange)
            GoToChange(_currentChange - 1);
    }

    private void GoToChange(int index)
    {
        _currentChange = index;
        ScrollTo(Math.Max(0, ChangeStarts()[index] - 1) * _rowHeight);
    }

    // A change is a maximal run of added or deleted rows inside one hunk; the list holds each run's first row and is
    // rebuilt whenever the layout is (a new diff, a mode switch).
    private List<int> ChangeStarts()
    {
        // Without rows the current change must stay as it is, for the layout to come.
        if (_layoutState != LayoutState.Ready)
            return [];
        if (ReferenceEquals(_changesLayout, _layout))
            return _changeStarts;
        _changesLayout = _layout;
        _changeStarts = [];
        var rows = _layout.Rows;
        for (int i = 0; i < rows.Count; i++)
            if (IsChange(rows[i]) && (i == 0 || !IsChange(rows[i - 1]) || rows[i - 1].HunkIndex != rows[i].HunkIndex))
                _changeStarts.Add(i);
        if (_currentChange >= _changeStarts.Count)
            _currentChange = _changeStarts.Count - 1;
        return _changeStarts;
    }

    private static bool IsChange(DiffRow row) =>
        row.Kind != DiffRowKind.HunkHeader
        && (
            row.Left?.Kind is DiffLineKind.Added or DiffLineKind.Deleted
            || row.Right?.Kind is DiffLineKind.Added or DiffLineKind.Deleted
        );

    private bool ScrollTo(int offset)
    {
        var clamped = DiffLayout.ClampOffset(offset, RowsHeight, RowsViewport);
        if (clamped == _offset)
            return false;
        _offset = clamped;
        Invalidate();
        return true;
    }

    private int MaxHorizontalOffset() => HorizontalRange(RowWidth).Max;

    // The widest line decides how far the text can scroll; side by side, each half has its own text column. Visible is the
    // text column's width, which the horizontal scrollbar's thumb stands for.
    private (int Visible, int Max) HorizontalRange(int rowWidth)
    {
        var columns = DiffLayout.Columns(_layout.NumberDigits, _charWidth, rowWidth);
        var textStart = columns.Gutter * (_mode == DiffViewMode.Unified ? 2f : 1f) + columns.Marker + DiffLayout.TextPadding;
        var visible = (_mode == DiffViewMode.Unified ? rowWidth : columns.Half) - textStart;
        var extent = ReferenceEquals(_measuredLayout, _layout) ? _measuredWidth : _layout.MaxTextLength * (double)_charWidth;
        var max = (int)Math.Clamp(Math.Ceiling(extent - visible), 0, int.MaxValue);
        return (Math.Max(1, (int)visible), max);
    }

    // Wide glyphs make a line longer than its character count says, so the scroll range comes from the measured
    // width of the widest line, once per layout and font size. A long line is not shaped whole for it: its cells say.
    private void MeasureWidestLine(IDrawingContext ctx, float fontSize)
    {
        if (ReferenceEquals(_measuredLayout, _layout) && _measuredFontSize == fontSize)
            return;
        _measuredLayout = _layout;
        _measuredFontSize = fontSize;
        _measuredWidth =
            _layout.WidestCells > DiffLayout.LongLineCells
                ? _layout.WidestCells * (double)_charWidth
                : TextWidth(ctx, _layout.WidestText, fontSize);
    }

    private static float TextWidth(IDrawingContext ctx, string text, float fontSize) =>
        text.Length == 0 ? 0f : ctx.MeasureText(text, ThemeTokens.FontFamilyMono, fontSize, 0).Width;

    private bool ScrollHorizontally(int offset)
    {
        var clamped = Math.Clamp(offset, 0, MaxHorizontalOffset());
        if (clamped == _horizontal)
            return false;
        _horizontal = clamped;
        Invalidate();
        return true;
    }

    private static bool Inside(int x, int y, float left, float top, float width, float height) =>
        x >= left && x < left + width && y >= top && y < top + height;

    private void BeginSelecting(int y)
    {
        var row = DiffLayout.RowAt(y, _offset, _rowHeight, _layout.Rows.Count);
        if (row < 0)
            return;
        var changed = _shiftDown() ? _selection.Extend(_layout.Rows, row) : _selection.Click(_layout.Rows, row);
        _selecting = true;
        CaptureMouse();
        if (changed)
            OnSelectionChanged();
    }

    // Dragging past the top or bottom edge scrolls a row at a time and keeps extending.
    private void DragSelection(int y)
    {
        if (!_allowLineSelection)
            return;
        if (y < 0)
            ScrollTo(_offset - _rowHeight);
        else if (y >= RowsViewport)
            ScrollTo(_offset + _rowHeight);
        var inside = Math.Clamp(y, 0, Math.Max(0, RowsViewport - 1));
        var row = DiffLayout.RowAt(inside, _offset, _rowHeight, _layout.Rows.Count);
        if (row < 0)
            row = _layout.Rows.Count - 1;
        if (_selection.Extend(_layout.Rows, row))
            OnSelectionChanged();
    }

    private void EndSelecting()
    {
        if (!_selecting)
            return;
        _selecting = false;
        ReleaseMouseCapture();
    }

    private void OnSelectionChanged()
    {
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool IsShiftKeyDown() => InputState.IsKeyDown(VkShift);
}
