using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls;

// The tints of the three sides and of a resolved conflict's result. Null Palette means theme-token defaults.
public sealed record MergeViewColors(Color Ours, Color Base, Color Theirs, Color Resolved);

// Three-way conflict resolution for one file: common text full width, and each conflict as a header
// with its choice buttons, its ours, base and theirs lines side by side, and, once chosen, the lines it resolves to.
// The column captions stay at the top while the rows scroll. Row-virtualized; long lines are trimmed, not scrolled.
public sealed partial class MergeView : Control
{
    private readonly ScrollbarPainter _scrollbar = new();
    private readonly List<(int Region, int Conflict, ConflictChoice Choice, float X, float Y, float Width)> _buttons = [];
    private MergeResolution? _resolution;
    private IReadOnlyList<MergeRow> _rows = [];
    private string? _emptyText;
    private Func<MergeViewColors>? _palette;
    private int _rowHeight = 20;
    private int _offset;
    private int _current = -1;

    public MergeView()
    {
        Focusable = true;
    }

    // Raised when a choice changes, by the buttons, Choose, SetCustom, ClearChoice or a new Document.
    public event EventHandler? ChoicesChanged;

    // Raised when CurrentConflict changes, by the mouse, the keyboard, the property or a new Document.
    public event EventHandler? CurrentConflictChanged;

    // Replacing the document clears every choice, scrolls to the first conflict and makes it current.
    public ConflictDocument? Document
    {
        get => _resolution?.Document;
        set
        {
            var previous = _current;
            _resolution = value is null ? null : new MergeResolution(value);
            _offset = 0;
            _current = ConflictCount > 0 ? 0 : -1;
            Rebuild();
            ScrollIntoView(_current);
            ChoicesChanged?.Invoke(this, EventArgs.Empty);
            if (previous != -1 || _current != -1)
                CurrentConflictChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // One entry per Document region: null for common regions and for conflicts not resolved yet.
    public IReadOnlyList<ConflictChoice?> Choices => _resolution?.Choices ?? [];

    public int ConflictCount => _resolution?.ConflictRegions.Count ?? 0;

    public int UnresolvedCount => _resolution?.UnresolvedCount ?? 0;

    // The conflict the view points at, counted among conflicts only (-1 without one). Setting it outlines that
    // conflict and scrolls its header to the top when it is not on screen.
    public int CurrentConflict
    {
        get => _current;
        set
        {
            var clamped = ConflictCount == 0 ? -1 : Math.Clamp(value, 0, ConflictCount - 1);
            if (clamped == _current)
                return;
            _current = clamped;
            ScrollIntoView(clamped);
            Invalidate();
            CurrentConflictChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // The Document region of the current conflict, or -1.
    public int CurrentRegion => _current >= 0 ? _resolution!.ConflictRegions[_current] : -1;

    // Shown when Document is null.
    public string? EmptyText
    {
        get => _emptyText;
        set
        {
            _emptyText = value;
            Invalidate();
        }
    }

    // Read on every paint, so a palette derived from the theme follows theme changes.
    public Func<MergeViewColors>? Palette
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
            RequestHostLayout();
            Invalidate();
        }
    }

    // The height that shows the captions and every row without scrolling (four rows for the empty text).
    public int ContentHeight => _resolution is null ? _rowHeight * 4 : (_rows.Count + 1) * _rowHeight;

    internal IReadOnlyList<MergeRow> Rows => _rows;

    internal int ScrollOffset => _offset;

    // Pointer coordinates are relative to the control's outer edge; painting gets the content box inside the border and
    // Padding, and hit testing, the viewport and the scrollbar use the same box.
    private Rectangle Content => LocalContentBox();

    private int RowsHeight => Math.Max(0, Content.Height - _rowHeight);

    private bool Overflowing => _resolution is not null && ContentHeight > Content.Height;

    private int RowWidth => Content.Width - (Overflowing ? ScrollbarPainter.StripWidth : 0);

    private Rectangle Track
    {
        get
        {
            if (!Overflowing)
                return default;
            var content = Content;
            return new Rectangle(
                content.Right - ScrollbarPainter.StripWidth,
                content.Y + _rowHeight,
                ScrollbarPainter.StripWidth,
                RowsHeight
            );
        }
    }

    // Resolves one conflict region (Document.Regions index) with one side, both, or the base; Custom comes only
    // through SetCustom.
    public void Choose(int regionIndex, ConflictChoice choice)
    {
        if (Resolution.Choose(regionIndex, choice))
            OnChoicesChanged();
    }

    // Resolves a conflict region with text the host supplies, one entry per line.
    public void SetCustom(int regionIndex, IReadOnlyList<string> lines)
    {
        if (Resolution.SetCustom(regionIndex, lines))
            OnChoicesChanged();
    }

    // Makes a conflict region unresolved again.
    public void ClearChoice(int regionIndex)
    {
        if (Resolution.Clear(regionIndex))
            OnChoicesChanged();
    }

    // The lines a region contributes to the result; null for a conflict not resolved yet.
    public IReadOnlyList<string>? ResolutionAt(int regionIndex) => Resolution.ResolutionAt(regionIndex);

    // The whole file, every line ended with the document's line ending. Throws while UnresolvedCount is above zero.
    public string BuildResult() => Resolution.BuildResult();

    public override Size MeasureOverride(Size available) =>
        new(
            HasExplicitWidth ? AuthoredWidth
                : available.Width < int.MaxValue / 2 ? available.Width
                : 600,
            HasExplicitHeight ? AuthoredHeight
                : available.Height < int.MaxValue / 2 ? available.Height
                : InflateByBoxInsets(new Size(0, ContentHeight)).Height
        );

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var tokens = Tokens;
        var state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);
        ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, tokens.SurfaceBase);
        _buttons.Clear();
        var fontSize = tokens.FontSizeSmall;
        if (_resolution is null)
        {
            if (!string.IsNullOrEmpty(_emptyText))
                ctx.DrawText(
                    _emptyText,
                    tokens.FontFamily,
                    fontSize,
                    0,
                    tokens.ForegroundMuted,
                    contentArea.X,
                    contentArea.Y + _rowHeight,
                    contentArea.Width,
                    _rowHeight,
                    hAlign: 1,
                    vAlign: 1
                );
        }
        else
        {
            var colors = _palette?.Invoke() ?? DefaultColors(tokens);
            var width = RowWidth;
            PaintCaptions(ctx, tokens, colors, contentArea.X, contentArea.Y, width, fontSize);
            _offset = MergeLayout.ClampOffset(_offset, ContentHeight, Content.Height);
            var top = contentArea.Y + _rowHeight;
            var rowsState = ctx.SaveState();
            ctx.SetClip(contentArea.X, top, width, RowsHeight);
            var (first, last) = MergeLayout.VisibleRows(_offset, RowsHeight, _rowHeight, _rows.Count);
            for (var i = first; i <= last; i++)
                PaintRow(ctx, tokens, colors, _rows[i], contentArea.X, top + i * _rowHeight - _offset, width, fontSize);
            ctx.RestoreState(rowsState);
            if (Overflowing)
            {
                _scrollbar.Paint(ctx, Track, _offset, ContentHeight - _rowHeight, RowsHeight, tokens);
                if (_scrollbar.IsAnimating)
                    Invalidate();
            }
        }

        if (IsFocusVisible)
            ctx.DrawRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, tokens.BorderFocus, 1f);
        ctx.RestoreState(state);
    }

    internal void PaintForTest(IDrawingContext ctx) => OnPaintContent(ctx, LocalContentBox());

    private MergeResolution Resolution => _resolution ?? throw new InvalidOperationException("The view has no document.");

    internal static MergeViewColors DefaultColors(ThemeTokens tokens) =>
        new(
            ThemeTokens.SelectionFillFor(tokens.Info),
            tokens.SurfaceSunken,
            ThemeTokens.SelectionFillFor(tokens.Warning),
            ThemeTokens.SelectionFillFor(tokens.Success)
        );

    // Each column's caption sits on its side's tint, so the rows below need no legend.
    private void PaintCaptions(
        IDrawingContext ctx,
        ThemeTokens tokens,
        MergeViewColors colors,
        float left,
        float top,
        float width,
        float fontSize
    )
    {
        string[] captions = ["Ours", "Base", "Theirs"];
        Color[] fills = [colors.Ours, colors.Base, colors.Theirs];
        for (var column = 0; column < 3; column++)
        {
            var (x, w) = MergeLayout.Column(column, width);
            ctx.FillRectangle(left + x, top, w, _rowHeight, tokens.SurfaceRaised);
            ctx.FillRectangle(left + x, top, w, _rowHeight, fills[column]);
            ctx.DrawText(
                captions[column],
                tokens.FontFamily,
                fontSize,
                1,
                tokens.Foreground,
                left + x + MergeLayout.TextPadding,
                top,
                w,
                _rowHeight,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    private void PaintRow(
        IDrawingContext ctx,
        ThemeTokens tokens,
        MergeViewColors colors,
        MergeRow row,
        float left,
        float top,
        float width,
        float fontSize
    )
    {
        var current = row.Conflict >= 0 && row.Conflict == _current;
        var textLeft = left + MergeLayout.CurrentBarWidth + MergeLayout.TextPadding;
        switch (row.Kind)
        {
            case MergeRowKind.Common:
                PaintText(ctx, tokens, row.Text!, tokens.Foreground, textLeft, top, left + width - textLeft, fontSize);
                break;
            case MergeRowKind.Header:
                PaintHeader(ctx, tokens, row, left, top, width, textLeft, current, fontSize);
                break;
            case MergeRowKind.Sides:
                string?[] lines = [row.Ours, row.Base, row.Theirs];
                Color[] fills = [colors.Ours, colors.Base, colors.Theirs];
                for (var column = 0; column < 3; column++)
                {
                    var (x, w) = MergeLayout.Column(column, width);
                    ctx.FillRectangle(left + x, top, w, _rowHeight, lines[column] is null ? tokens.SurfaceSunken : fills[column]);
                    if (lines[column] is { } line)
                        PaintText(
                            ctx,
                            tokens,
                            line,
                            tokens.Foreground,
                            left + x + MergeLayout.CurrentBarWidth + MergeLayout.TextPadding,
                            top,
                            w - MergeLayout.CurrentBarWidth - MergeLayout.TextPadding * 2f,
                            fontSize
                        );
                    if (column > 0)
                        ctx.DrawLine(left + x, top, left + x, top + _rowHeight, tokens.BorderSubtle, 1f);
                }
                break;
            default:
                ctx.FillRectangle(left, top, width, _rowHeight, colors.Resolved);
                if (row.Text is { } text)
                    PaintText(ctx, tokens, text, tokens.Foreground, textLeft, top, left + width - textLeft, fontSize);
                else
                    PaintText(
                        ctx,
                        tokens,
                        "(no lines)",
                        tokens.ForegroundMuted,
                        textLeft,
                        top,
                        left + width - textLeft,
                        fontSize
                    );
                break;
        }
        if (current)
            ctx.FillRectangle(left, top, MergeLayout.CurrentBarWidth, _rowHeight, tokens.Primary.Base);
    }

    private void PaintHeader(
        IDrawingContext ctx,
        ThemeTokens tokens,
        MergeRow row,
        float left,
        float top,
        float width,
        float textLeft,
        bool current,
        float fontSize
    )
    {
        var chosen = _resolution!.Choices[row.Region];
        ctx.FillRectangle(left, top, width, _rowHeight, tokens.SurfaceRaised);
        ctx.DrawText(
            MergeLayout.HeaderText(row.Conflict, ConflictCount, chosen),
            tokens.FontFamily,
            fontSize,
            current ? 1 : 0,
            chosen is null ? tokens.Foreground : tokens.ForegroundMuted,
            textLeft,
            top,
            width / 2f,
            _rowHeight,
            hAlign: 0,
            vAlign: 1,
            trim: true
        );
        var y = top + (_rowHeight - MergeLayout.ButtonHeight) / 2f;
        var choices = MergeLayout.ChoicesFor(_resolution.Document.Regions[row.Region]);
        foreach (
            var (choice, x, w) in MergeLayout.Buttons(
                choices,
                left + width,
                text => ctx.MeasureText(text, tokens.FontFamily, fontSize, 0).Width
            )
        )
        {
            var selected = chosen == choice;
            ctx.FillRoundedRectWithBorder(
                x,
                y,
                w,
                MergeLayout.ButtonHeight,
                MergeLayout.ButtonRadius,
                selected ? tokens.SelectionFill : tokens.SurfaceBase,
                selected ? tokens.Primary.Base : tokens.Border,
                1f
            );
            ctx.DrawText(
                MergeLayout.ChoiceText(choice),
                tokens.FontFamily,
                fontSize,
                0,
                tokens.Foreground,
                x,
                y,
                w,
                MergeLayout.ButtonHeight,
                hAlign: 1,
                vAlign: 1
            );
            _buttons.Add((row.Region, row.Conflict, choice, x, y, w));
        }
    }

    private void PaintText(
        IDrawingContext ctx,
        ThemeTokens tokens,
        string text,
        Color color,
        float x,
        float top,
        float width,
        float fontSize
    )
    {
        if (width <= 0)
            return;
        ctx.DrawText(
            text,
            ThemeTokens.FontFamilyMono,
            fontSize,
            0,
            color,
            x,
            top,
            width,
            _rowHeight,
            hAlign: 0,
            vAlign: 1,
            trim: true
        );
    }

    private void OnChoicesChanged()
    {
        Rebuild();
        ChoicesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Rebuild()
    {
        _rows = MergeLayout.Build(_resolution);
        _offset = MergeLayout.ClampOffset(_offset, ContentHeight, Content.Height);
        RequestHostLayout();
        Invalidate();
    }

    // Scrolls a conflict's header to the top of the rows unless it is already fully on screen.
    private void ScrollIntoView(int conflict)
    {
        var row = MergeLayout.HeaderRow(_rows, conflict);
        if (row < 0)
            return;
        var rowTop = row * _rowHeight;
        if (rowTop >= _offset && rowTop + _rowHeight <= _offset + RowsHeight)
            return;
        _offset = MergeLayout.ClampOffset(rowTop, ContentHeight, Content.Height);
    }
}
