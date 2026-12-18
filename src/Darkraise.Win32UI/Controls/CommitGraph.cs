using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Controls.CommitGraphGeometry;

namespace Darkraise.Win32UI.Controls;

// A virtualized, custom-painted commit list: lanes, ref badges and columns, with only the visible rows painted.
public sealed partial class CommitGraph : Control
{
    private const int VkApps = 0x5D;
    private const float LineThickness = 2f;

    [ThemeExempt("gap between the graph lanes and the first badge or subject: part of the row geometry")]
    private const float TextGap = 2f;

    private readonly List<CommitGraphRow> _rows = [];
    private readonly ScrollbarPainter _scrollbar = new();
    private readonly List<GraphLane> _passThrough = [];
    private int _offset;
    private int _selected = -1;
    private int _hovered = -1;
    private int _pendingReveal = -1;
    private int _revealed = -1;
    private int _revealMargin;
    private int _arrangedViewport;
    private bool _arranged;
    private (int X, int Y)? _pointer;
    private float? _rowHeight;
    private float _laneWidth = 14f;
    private float _authorColumnWidth = 130f;
    private float _shaColumnWidth = 74f;
    private float _dateColumnWidth = 120f;
    private bool _measureColumns;
    private ChipFill _chipFill;
    private float _minSubjectEms;
    private Func<int, Color>? _laneColor;

    public CommitGraph()
    {
        Focusable = true;
    }

    public event EventHandler? SelectionChanged;

    public event EventHandler<CommitGraphRowEventArgs>? RowActivated;

    public event EventHandler<CommitGraphRowEventArgs>? ContextMenuRequested;

    // Replaces every row: scroll returns to the top and the selection is cleared.
    public IReadOnlyList<CommitGraphRow> Rows
    {
        get => _rows;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            var copy = value.ToArray();
            _rows.Clear();
            _rows.AddRange(copy);
            ResetDragState();
            CloseBadgeTooltip();
            _trailingBadges.Clear();
            _hovered = -1;
            _offset = 0;
            _pendingReveal = -1;
            _revealed = -1;
            PendingTopSha = null;
            var hadSelection = _selected != -1;
            _selected = -1;
            if (hadSelection)
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }
    }

    public int SelectedIndex
    {
        get => _selected;
        set => Select(value, reveal: true);
    }

    // The top visible row, null at the top of the list or without rows.
    public string? TopRowSha => _offset == 0 || _rows.Count == 0 ? null : _rows[TopRow()].Sha;

    // While set, the appended row with this SHA is scrolled to the top of the viewport; a scroll or a selection by the
    // user, or new rows, clear it.
    public string? PendingTopSha { get; set; }

    // Gives the graph the keyboard.
    public void Focus() => (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this, focusVisible: true);

    public void Select(int index, bool reveal) => Select(index, reveal, _revealMargin);

    private void Select(int index, bool reveal, int margin)
    {
        index = _rows.Count == 0 ? -1 : Math.Clamp(index, -1, _rows.Count - 1);
        if (index == _selected)
            return;
        _selected = index;
        _revealed = -1;
        if (index >= 0 && reveal)
            Reveal(index, margin);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    // Swaps every row in place: the top visible row keeps its pixel offset while it is still listed, and the selection
    // is set without scrolling or SelectionChanged. Row-bound state (hover, an armed drag, the badge tip, a pending
    // reveal) is recomputed or dropped.
    public void ReplaceRows(IReadOnlyList<CommitGraphRow> rows, int selectedIndex)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var copy = rows.ToArray();
        var revealedSha = _revealed >= 0 && _revealed < _rows.Count ? _rows[_revealed].Sha : null;
        string? topSha = null;
        var within = 0f;
        if (_offset > 0 && _rows.Count > 0)
        {
            var top = TopRow();
            topSha = _rows[top].Sha;
            within = _offset - top * RowHeight;
        }
        _rows.Clear();
        _rows.AddRange(copy);
        ResetDragState();
        CloseBadgeTooltip();
        _trailingBadges.Clear();
        _pendingReveal = -1;
        var offset = _offset;
        if (topSha is not null)
        {
            var index = _rows.FindIndex(row => row.Sha == topSha);
            if (index >= 0)
                offset = (int)MathF.Round(index * RowHeight + within);
        }
        _offset = ClampOffset(offset, ContentHeight, ViewportHeight);
        _selected = _rows.Count == 0 ? -1 : Math.Clamp(selectedIndex, -1, _rows.Count - 1);
        _revealed = _selected >= 0 && _rows[_selected].Sha == revealedSha ? _selected : -1;
        _hovered =
            _pointer is not { } pointer || _scrollbar.IsHovered || _scrollbar.IsDragging ? -1 : RowAtPoint(pointer.X, pointer.Y);
        Invalidate();
    }

    private int TopRow() => Math.Clamp((int)(_offset / RowHeight), 0, _rows.Count - 1);

    // Follows the theme's ListRowHeight until a value is set.
    public float RowHeight
    {
        get => _rowHeight ?? Tokens.ListRowHeight;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            if (_rowHeight == value)
                return;
            _rowHeight = value;
            Invalidate();
        }
    }

    public float LaneWidth
    {
        get => _laneWidth;
        set => SetMetric(ref _laneWidth, value);
    }

    public float AuthorColumnWidth
    {
        get => _authorColumnWidth;
        set => SetMetric(ref _authorColumnWidth, value);
    }

    public float ShaColumnWidth
    {
        get => _shaColumnWidth;
        set => SetMetric(ref _shaColumnWidth, value);
    }

    public float DateColumnWidth
    {
        get => _dateColumnWidth;
        set => SetMetric(ref _dateColumnWidth, value);
    }

    // Widens the author, SHA and date columns to fixed sample texts in the current font, never below the set
    // widths. Samples rather than each row's own text, so the columns do not move while scrolling.
    public bool MeasureColumns
    {
        get => _measureColumns;
        set
        {
            if (_measureColumns == value)
                return;
            _measureColumns = value;
            Invalidate();
        }
    }

    /// <summary>
    /// How much of the subject, in ems of the row's font, the ref badges always leave free: a commit with many refs
    /// still shows its subject's first characters. Defaults to 0, where the badges may take the whole subject space.
    /// </summary>
    public float MinSubjectEms
    {
        get => _minSubjectEms;
        set
        {
            if (_minSubjectEms == value)
                return;
            _minSubjectEms = value;
            Invalidate();
        }
    }

    /// <summary>
    /// How many rows stay visible beyond a row revealed by code or a navigation key (<see cref="SelectedIndex"/>,
    /// <see cref="Select(int, bool)"/>, <see cref="ScrollToIndex"/>), fewer in a viewport too short for them. A row
    /// selected with the pointer is revealed without them. Defaults to 0.
    /// </summary>
    public int RevealMargin
    {
        get => _revealMargin;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _revealMargin = value;
        }
    }

    public ChipFill ChipFill
    {
        get => _chipFill;
        set
        {
            if (_chipFill == value)
                return;
            _chipFill = value;
            Invalidate();
        }
    }

    // The solid chip's fill, blended from the lane colour onto the list background (stronger for the checked-out
    // ref, weaker for remote refs, tags and stashes), and the readable text colour over it.
    public static (Color Fill, Color Text) SolidChipColors(Color lane, RefBadgeKind kind, ThemeTokens tokens)
    {
        var ratio = kind switch
        {
            RefBadgeKind.CurrentBranch or RefBadgeKind.Head => 0.55f,
            RefBadgeKind.LocalBranch or RefBadgeKind.Worktree => 0.35f,
            _ => 0.22f,
        };
        var fill = Color.Lerp(tokens.SurfaceBase, lane, ratio);
        var fillLuminance = ColorHelper.GetLuminance(fill);
        var foreground = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(tokens.Foreground), fillLuminance);
        var background = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(tokens.Background), fillLuminance);
        var text = foreground >= background ? tokens.Foreground : tokens.Background;
        return (fill, ColorHelper.EnsureContrast(text, fill, 4.5));
    }

    // Maps a GraphRow or RefBadge color to a paint color; null uses the theme's chart palette. Author-avatar colors are
    // non-negative and unbounded (up to int.MaxValue), so a hook wraps them by its own palette.
    public Func<int, Color>? LaneColor
    {
        get => _laneColor;
        set
        {
            _laneColor = value;
            Invalidate();
        }
    }

    internal int ScrollOffset => _offset;

    // Pointer coordinates are relative to the control's outer edge; painting gets the content box inside the border and
    // Padding, and hit testing, the viewport and the scrollbar use the same box.
    private Rectangle Content => LocalContentBox();

    private float BadgeHeight => BadgeHeightFor(RowHeight);

    private float AvatarSize => AvatarSizeFor(RowHeight);

    private int ViewportHeight => Content.Height;

    private int ContentHeight => CommitGraphGeometry.ContentHeight(_rows.Count, RowHeight);

    private bool Overflowing => ContentHeight > ViewportHeight;

    private Rectangle Track
    {
        get
        {
            if (!Overflowing)
                return default;
            var content = Content;
            return new Rectangle(
                content.Right - ScrollbarPainter.StripWidth,
                content.Y,
                ScrollbarPainter.StripWidth,
                content.Height
            );
        }
    }

    // Appends without moving the selection, and without moving the scroll position unless an appended row is the
    // PendingTopSha a restore waits for, which is then scrolled to the top; streaming batches do not disturb the user.
    public void AppendRows(IReadOnlyList<CommitGraphRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
            return;
        var first = _rows.Count;
        _rows.AddRange(rows);
        if (PendingTopSha is { } pending)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].Sha != pending)
                    continue;
                PendingTopSha = null;
                ScrollTo((int)MathF.Round((first + i) * RowHeight));
                break;
            }
        }
        Invalidate();
    }

    public void ScrollToIndex(int index) => Reveal(index, _revealMargin);

    private void Reveal(int index, int margin)
    {
        if (index < 0 || index >= _rows.Count)
            return;

        // Before the first arrangement there is no viewport to reveal into (an explicit Height is not the arranged
        // height yet); do it once there is one. A hidden graph keeps its last arranged height, which a resize while it
        // is hidden makes stale, so the reveal waits for the arrange that shows it.
        if (!_arranged || ViewportHeight <= 0 || !IsVisibleInTree)
        {
            _pendingReveal = index;
            return;
        }
        _pendingReveal = -1;
        ScrollTo(RevealOffset(index, _offset, ViewportHeight, RowHeight, margin));
        _revealed = index == _selected ? index : -1;
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        _arranged = true;
        var viewport = ViewportHeight;
        if (viewport <= 0)
            return;
        var shrank = viewport < _arrangedViewport;
        _arrangedViewport = viewport;
        if (_pendingReveal >= 0)
            ScrollToIndex(_pendingReveal);
        // A pane that opens beside the graph after the reveal would cover the row; a scroll or another selection by the
        // user has cleared _revealed by then, and the list stays where they put it.
        else if (shrank && _revealed >= 0)
            ScrollToIndex(_revealed);
    }

    public override Size MeasureOverride(Size available) =>
        new(
            HasExplicitWidth ? AuthoredWidth
                : available.Width < int.MaxValue / 2 ? available.Width
                : 600,
            HasExplicitHeight ? AuthoredHeight
                : available.Height < int.MaxValue / 2 ? available.Height
                : 400
        );

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var tokens = Tokens;
        // Rebuilt by walking every visible row, also when only two rows are dirty after a hover change, so hit
        // testing never loses a chip outside the repainted rows.
        _badgeBounds.Clear();
        _trailingBadges.Clear();
        var state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);
        ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, tokens.SurfaceBase);

        _offset = ClampOffset(_offset, ContentHeight, ViewportHeight);
        var rowWidth = contentArea.Width - (Overflowing ? ScrollbarPainter.StripWidth : 0);
        var (authorWidth, shaWidth, dateWidth) = ColumnWidths(ctx, tokens);
        var columns = Columns(rowWidth, authorWidth, shaWidth, dateWidth);
        var (first, last) = VisibleRows(_offset, ViewportHeight, RowHeight, _rows.Count);
        for (var i = first; i <= last; i++)
            PaintRow(ctx, tokens, i, contentArea.X, contentArea.Y + i * RowHeight - _offset, rowWidth, columns);
        PaintDropHighlight(ctx, contentArea.X, contentArea.Y, rowWidth, first, last);

        if (Overflowing)
        {
            _scrollbar.Paint(ctx, Track, _offset, ContentHeight, ViewportHeight, tokens);
            if (_scrollbar.IsAnimating)
                Invalidate();
        }

        if (IsFocusVisible)
            ctx.DrawRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, tokens.BorderFocus, 1f);
        ctx.RestoreState(state);
        CloseBadgeTooltipIfBadgeGone();
    }

    private (float Author, float Sha, float Date) ColumnWidths(IDrawingContext ctx, ThemeTokens tokens)
    {
        if (!_measureColumns)
            return (_authorColumnWidth, _shaColumnWidth, _dateColumnWidth);
        var size = tokens.FontSizeSmall;
        // PaintAuthor keeps ColumnGap clear before the SHA column, so the sample needs it on top of its text.
        var author =
            AvatarSize
            + AvatarTextGap
            + ThemeRenderer.MeasureText(ctx, "Margaret Hamilton", size, tokens.FontWeightNormal).Width
            + ColumnGap;
        var sha = ctx.MeasureText("00000000", ThemeTokens.FontFamilyMono, size, 0).Width;
        var sampleDate = FormatDate(new DateTimeOffset(2026, 12, 28, 23, 58, 0, TimeSpan.Zero), TimeZoneInfo.Utc);
        var date = ThemeRenderer.MeasureText(ctx, sampleDate, size, tokens.FontWeightNormal).Width;
        return (MathF.Max(_authorColumnWidth, author), MathF.Max(_shaColumnWidth, sha), MathF.Max(_dateColumnWidth, date));
    }

    private void PaintRow(
        IDrawingContext ctx,
        ThemeTokens tokens,
        int index,
        float left,
        float top,
        float width,
        ColumnLayout columns
    )
    {
        var row = _rows[index];
        var background = tokens.SurfaceBase;
        if (index == _selected)
            ctx.FillRectangle(left, top, width, RowHeight, tokens.SelectionFill);
        else if (index == _hovered)
            ctx.FillRectangle(left, top, width, RowHeight, tokens.SubtleHoverFill);

        foreach (var segment in Segments(row.Graph, top, RowHeight, _laneWidth, _passThrough))
            PaintSegment(ctx, segment, left);
        PaintDot(ctx, tokens, row, left, top, background, index);

        var fontSize = tokens.FontSizeSmall;
        var textLeft = left + GraphWidth(row.Graph, _laneWidth) + TextGap;
        var subjectRight = PaintTrailingBadge(
            ctx,
            tokens,
            row,
            index,
            left,
            textLeft,
            left + SubjectRight(columns, textLeft - left),
            top,
            fontSize
        );
        var placements = LayoutBadges(
            row.Refs,
            textLeft,
            subjectRight,
            badge => ThemeRenderer.MeasureText(ctx, badge.Text, fontSize, BadgeWeight(tokens, badge)).Width,
            _minSubjectEms * fontSize
        );
        foreach (var placement in placements)
            PaintBadge(ctx, tokens, placement, top, fontSize);
        RecordBadges(index, placements, left);

        PaintSubject(ctx, tokens, row, SubjectLeft(placements, textLeft), subjectRight, top, fontSize);

        if (left + columns.AuthorX >= textLeft)
            PaintAuthor(ctx, tokens, row, left + columns.AuthorX, columns.ShaX - columns.AuthorX, top, fontSize);
        if (left + columns.ShaX >= textLeft)
        {
            ctx.DrawText(
                row.ShortSha,
                ThemeTokens.FontFamilyMono,
                fontSize,
                0,
                tokens.ForegroundMuted,
                left + columns.ShaX,
                top,
                columns.DateX - columns.ShaX,
                RowHeight,
                hAlign: 0,
                vAlign: 1,
                trim: true
            );
        }
        if (left + columns.DateX >= textLeft)
        {
            ThemeRenderer.DrawText(
                ctx,
                FormatDate(row.When, TimeZoneInfo.Local),
                tokens.ForegroundMuted,
                left + columns.DateX,
                top,
                columns.DateRight - columns.DateX,
                RowHeight,
                fontSize,
                tokens.FontWeightNormal,
                hAlign: 2,
                vAlign: 1,
                trim: true
            );
        }
    }

    private void PaintSegment(IDrawingContext ctx, GraphSegment segment, float left)
    {
        var color = ColorFor(segment.Color);
        var x1 = left + segment.X1;
        var x2 = left + segment.X2;
        if (x1 == x2)
        {
            ctx.DrawLine(x1, segment.Y1, x2, segment.Y2, color, LineThickness);
            return;
        }

        // A lane change bends with vertical tangents at both ends, so it meets the straight lanes smoothly.
        var middle = (segment.Y1 + segment.Y2) / 2f;
        using var path = ctx.CreatePath();
        path.MoveTo(x1, segment.Y1);
        path.BezierTo(x1, middle, x2, middle, x2, segment.Y2);
        ctx.StrokePath(path, color, LineThickness, lineCap: 2, lineJoin: 2);
    }

    private void PaintDot(
        IDrawingContext ctx,
        ThemeTokens tokens,
        CommitGraphRow row,
        float left,
        float top,
        Color background,
        int index
    )
    {
        var color = ColorFor(row.Graph.Color);
        var x = left + LaneX(row.Graph.Lane, _laneWidth) - DotRadius;
        var y = top + RowHeight / 2f - DotRadius;
        var size = DotRadius * 2f;
        if (row.IsStash)
        {
            // Hollow like a merge, but square, so the two do not read as one kind.
            ctx.FillRectangle(x, y, size, size, background);
            if (index == _selected)
                ctx.FillRectangle(x, y, size, size, tokens.SelectionFill);
            else if (index == _hovered)
                ctx.FillRectangle(x, y, size, size, tokens.SubtleHoverFill);
            ctx.DrawRectangle(x, y, size, size, color, LineThickness);
            return;
        }
        if (!IsMerge(row.Graph))
        {
            ctx.FillEllipse(x, y, size, size, color);
            return;
        }

        // A merge commit is drawn hollow: the fill hides the lanes that meet at its centre.
        ctx.FillEllipse(x, y, size, size, background);
        if (index == _selected)
            ctx.FillEllipse(x, y, size, size, tokens.SelectionFill);
        ctx.DrawEllipse(x, y, size, size, color, LineThickness);
    }

    private static int BadgeWeight(ThemeTokens tokens, RefBadge badge) =>
        badge.Kind is RefBadgeKind.CurrentBranch or RefBadgeKind.Head ? tokens.FontWeightBold : tokens.FontWeightNormal;

    private void PaintBadge(IDrawingContext ctx, ThemeTokens tokens, BadgePlacement placement, float top, float fontSize)
    {
        var badge = placement.Badge;
        var color = ColorFor(badge.Color);
        var y = top + (RowHeight - BadgeHeight) / 2f;
        var textColor = tokens.Foreground;
        if (_chipFill == ChipFill.Solid)
        {
            var (solidFill, solidText) = SolidChipColors(color, badge.Kind, tokens);
            ctx.FillRoundedRect(placement.X, y, placement.Width, BadgeHeight, BadgeRadius, solidFill);
            textColor = solidText;
        }
        else
        {
            var fill = badge.Kind switch
            {
                RefBadgeKind.CurrentBranch or RefBadgeKind.Head => color.WithAlpha(56),
                RefBadgeKind.LocalBranch or RefBadgeKind.Worktree => color.WithAlpha(28),
                _ => Color.Transparent,
            };
            ctx.FillRoundedRectWithBorder(placement.X, y, placement.Width, BadgeHeight, BadgeRadius, fill, color, 1f);
        }

        var x = placement.X + BadgePadding;
        if (IconFor(badge.Kind) is { } icon)
        {
            ListBoxItemContext.DrawIcon(ctx, icon, x, y + (BadgeHeight - BadgeIconSize) / 2f, BadgeIconSize, textColor);
            x += BadgeIconSize + BadgeIconGap;
        }
        ThemeRenderer.DrawText(
            ctx,
            badge.Text,
            textColor,
            x,
            y,
            placement.X + placement.Width - x,
            BadgeHeight,
            fontSize,
            BadgeWeight(tokens, badge),
            vAlign: 1
        );
    }

    private static IconKind? IconFor(RefBadgeKind kind) =>
        kind switch
        {
            RefBadgeKind.CurrentBranch => IconKind.Check,
            RefBadgeKind.RemoteBranch => IconKind.Cloud,
            RefBadgeKind.Tag => IconKind.Tag,
            RefBadgeKind.Stash => IconKind.Archive,
            RefBadgeKind.Worktree => IconKind.Folder,
            _ => null,
        };

    private void PaintSubject(
        IDrawingContext ctx,
        ThemeTokens tokens,
        CommitGraphRow row,
        float x,
        float right,
        float top,
        float fontSize
    )
    {
        if (right - x <= 0f)
            return;

        var color = row.IsStash ? tokens.ForegroundMuted : tokens.Foreground;
        var weight = row.IsHead ? tokens.FontWeightBold : tokens.FontWeightNormal;
        var prefixLength = ConventionalPrefixLength(row.Subject);
        if (prefixLength > 0)
        {
            var prefix = row.Subject[..prefixLength];
            var prefixWidth = ThemeRenderer.MeasureText(ctx, prefix, fontSize, tokens.FontWeightBold).Width;
            ThemeRenderer.DrawText(
                ctx,
                prefix,
                color,
                x,
                top,
                Math.Min(prefixWidth + 1f, right - x),
                RowHeight,
                fontSize,
                tokens.FontWeightBold,
                vAlign: 1,
                trim: true
            );
            x += prefixWidth;
        }

        if (right - x <= 0f)
            return;

        var rest = row.Subject[prefixLength..];
        if (row.HasBody)
            PaintHasBodyIcon(ctx, tokens, x + ThemeRenderer.MeasureText(ctx, rest, fontSize, weight).Width, right, top, fontSize);

        ThemeRenderer.DrawText(ctx, rest, color, x, top, right - x, RowHeight, fontSize, weight, vAlign: 1, trim: true);
    }

    // Only a subject drawn whole shows the icon: a trimmed one already says there is more.
    private void PaintHasBodyIcon(IDrawingContext ctx, ThemeTokens tokens, float subjectEnd, float right, float top, float size)
    {
        var x = subjectEnd + TextGap;
        if (x + size > right)
            return;
        ListBoxItemContext.DrawIcon(ctx, IconKind.CornerDownLeft, x, top + (RowHeight - size) / 2f, size, tokens.ForegroundMuted);
    }

    private void PaintAuthor(
        IDrawingContext ctx,
        ThemeTokens tokens,
        CommitGraphRow row,
        float x,
        float width,
        float top,
        float fontSize
    )
    {
        var author = row.Author;
        var y = top + (RowHeight - AvatarSize) / 2f;
        if (!PaintAvatar(ctx, row, x, y))
        {
            ctx.FillRoundedRect(x, y, AvatarSize, AvatarSize, AvatarRadius, ColorFor(AuthorColor(author)));
            ThemeRenderer.DrawText(
                ctx,
                Initial(author),
                tokens.Primary.Foreground,
                x,
                y,
                AvatarSize,
                AvatarSize,
                tokens.FontSizeCaption - 1f,
                tokens.FontWeightBold,
                hAlign: 1,
                vAlign: 1
            );
        }
        var nameX = x + AvatarSize + AvatarTextGap;
        ThemeRenderer.DrawText(
            ctx,
            author,
            tokens.Foreground,
            nameX,
            top,
            Math.Max(0f, x + width - nameX - ColumnGap),
            RowHeight,
            fontSize,
            tokens.FontWeightNormal,
            vAlign: 1,
            trim: true
        );
    }

    // Without a LaneColor hook the theme's chart palette stands in, so the control carries no color literals.
    private Color ColorFor(int color)
    {
        if (_laneColor is { } laneColor)
            return laneColor(color);
        var palette = Tokens.ChartColors;
        return palette.Length == 0 ? Tokens.Primary.Base : palette[((color % palette.Length) + palette.Length) % palette.Length];
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        _pressRow = -1;
        PendingTopSha = null;
        if (button == MouseButton.Left && _scrollbar.BeginDrag(Track, x, y, _offset, ContentHeight, ViewportHeight) is int offset)
        {
            ScrollTo(offset);
            if (_scrollbar.IsDragging)
                CaptureMouse();
            return;
        }
        if (InScrollbar(x, y))
            return;

        var row = RowAtPoint(x, y);
        if (row < 0)
            return;
        // Before the selection: it can scroll the row into view, and the chips are found at the offset the press landed on.
        var (badgeRow, badge) = RefBadgeAt(x, y);
        Select(row, reveal: true, margin: 0);
        _revealed = -1;
        if (button == MouseButton.Left)
            ArmDrag(row, badgeRow == row ? badge : -1, x, y);
        if (button == MouseButton.Right)
            ContextMenuRequested?.Invoke(this, new CommitGraphRowEventArgs(row));
    }

    protected internal override void OnMouseDoubleClick(MouseButton button, int x, int y)
    {
        base.OnMouseDoubleClick(button, x, y);
        if (button != MouseButton.Left || InScrollbar(x, y))
            return;
        var row = RowAtPoint(x, y);
        if (row >= 0)
            RowActivated?.Invoke(this, new CommitGraphRowEventArgs(row));
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        _pointer = (x, y);
        if (_scrollbar.IsDragging)
        {
            ScrollTo(_scrollbar.DragTo(Track, x, y, ContentHeight, ViewportHeight));
            return;
        }
        if (TryStartDrag(x, y))
            return;

        var scrollbarChanged = Overflowing ? _scrollbar.UpdateHover(Track, x, y) : _scrollbar.ClearHover();
        var row = _scrollbar.IsHovered ? -1 : RowAtPoint(x, y);
        SyncBadgeTooltip(row, x, y);
        if (row != _hovered && !scrollbarChanged)
        {
            InvalidateRow(_hovered);
            InvalidateRow(row);
            _hovered = row;
        }
        else if (row != _hovered || scrollbarChanged)
        {
            _hovered = row;
            Invalidate();
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;
        _pressRow = -1;
        if (!_scrollbar.IsDragging)
            return;
        _scrollbar.EndDrag();
        ReleaseMouseCapture();
        Invalidate();
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        _pressRow = -1;
        if (!_scrollbar.IsDragging)
            return;
        _scrollbar.EndDrag();
        Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        CloseBadgeTooltip();
        _pointer = null;
        var scrollbarChanged = _scrollbar.ClearHover();
        var hovered = _hovered;
        _hovered = -1;
        if (scrollbarChanged)
            Invalidate();
        else
            InvalidateRow(hovered);
    }

    private void InvalidateRow(int index)
    {
        if (index < 0)
            return;
        var content = Content;
        Invalidate(new RectangleF(content.X, content.Y + index * RowHeight - _offset, content.Width - Track.Width, RowHeight));
    }

    // Three rows per wheel notch; returning false at an edge lets an outer scroller take the wheel.
    protected internal override bool OnMouseWheel(in MouseWheelInput e)
    {
        if (e.Horizontal || !Overflowing)
            return false;
        PendingTopSha = null;
        return ScrollTo(_offset - (int)MathF.Round(e.Delta / 120f * 3f * RowHeight));
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (keyCode == VkReturn || keyCode == VkApps)
        {
            if (_selected < 0)
                return base.OnKeyDown(keyCode);
            var args = new CommitGraphRowEventArgs(_selected);
            if (keyCode == VkReturn)
                RowActivated?.Invoke(this, args);
            else
                ContextMenuRequested?.Invoke(this, args);
            return true;
        }

        var target = NavigationTarget(keyCode, _selected, _rows.Count, PageRows(ViewportHeight, RowHeight));
        if (target == int.MinValue)
            return base.OnKeyDown(keyCode);
        PendingTopSha = null;
        // Setting the selection it already has reveals nothing, and the row may have been scrolled out of view.
        if (target == _selected)
            ScrollToIndex(target);
        else
            SelectedIndex = target;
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

    internal void PaintForTest(IDrawingContext ctx) => OnPaintContent(ctx, LocalContentBox());

    internal void MouseDownForTest(MouseButton button, int x, int y) => OnMouseDown(button, x, y);

    internal void MouseDoubleClickForTest(MouseButton button, int x, int y) => OnMouseDoubleClick(button, x, y);

    internal bool KeyDownForTest(int keyCode) => OnKeyDown(keyCode);

    internal bool MouseWheelForTest(int delta) =>
        OnMouseWheel(new MouseWheelInput(delta, Horizontal: false, KeyModifiers.None, 0, 0));

    private bool InScrollbar(int x, int y)
    {
        var track = Track;
        return Overflowing && x >= track.X && x < track.Right && y >= track.Y && y < track.Bottom;
    }

    // The row under a point in control coordinates, or -1 outside the content box or below the last row.
    private int RowAtPoint(int x, int y)
    {
        var content = Content;
        if (x < content.X || x >= content.Right || y < content.Y || y >= content.Bottom)
            return -1;
        return RowAt(y - content.Y, _offset, RowHeight, _rows.Count);
    }

    private bool ScrollTo(int offset)
    {
        var clamped = ClampOffset(offset, ContentHeight, ViewportHeight);
        if (clamped == _offset)
            return false;
        _offset = clamped;
        _revealed = -1;
        // The tip is anchored to where the badge was; the next pointer move reopens it if one is still underneath.
        CloseBadgeTooltip();
        // The rows moved under a pointer that stood still.
        if (_pointer is { } pointer)
            _hovered = _scrollbar.IsHovered || _scrollbar.IsDragging ? -1 : RowAtPoint(pointer.X, pointer.Y);
        Invalidate();
        return true;
    }

    private void SetMetric(ref float field, float value)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
        if (field == value)
            return;
        field = value;
        Invalidate();
    }
}
