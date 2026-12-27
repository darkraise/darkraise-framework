namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Controls.CommitGraphGeometry;

/// <summary>
/// A small badge at the trailing end of a row's subject column, such as a commit's signature status. With an
/// <paramref name="Icon"/> only that icon paints, in <paramref name="Color"/>; the text is left to the tool tip.
/// </summary>
public sealed record CommitGraphBadge(string Text, Color Color, string? ToolTip, IconKind? Icon = null);

/// <summary>
/// How a row's author paints without a picture: one or two letters, and the key of the person they stand for. One
/// <paramref name="IdentityKey"/> has one colour, <see cref="Avatar.IdentityColorFor"/>; empty, the letters are the key,
/// as with <see cref="Avatar.IdentityKey"/>. Empty <paramref name="Initials"/> paint the author's initial instead.
/// </summary>
public readonly record struct AvatarLook(string Initials, string IdentityKey);

/// <summary>
/// Per-row decorations a host supplies after the rows exist: author avatars, a trailing badge, the ref badges' icons, and
/// the date's text and tool tip. All are asked for at paint time, for painted rows only (the date's tool tip under the
/// pointer only); call <see cref="InvalidateDecorations"/> when their answers change.
/// </summary>
public sealed partial class CommitGraph
{
    // Trailing badge extents of the rows painted last, relative to the row's left edge; only painted badges are hit.
    private readonly Dictionary<int, (float X, float Width, string? ToolTip)> _trailingBadges = [];
    private Func<CommitGraphRow, ImageSource?>? _avatarSource;
    private Func<CommitGraphRow, AvatarLook>? _avatarLookFor;
    private Func<CommitGraphRow, CommitGraphBadge?>? _badge;
    private Func<RefBadgeKind, IconKind?>? _badgeIconFor;
    private Tooltip? _badgeTooltip;
    private int _badgeTooltipRow = -1;

    /// <summary>
    /// The avatar painted in the author column, cover-fit into the initials square. Null, a null result, or an image
    /// that cannot be drawn paints the row's <see cref="AvatarLookFor"/>, or without one the author's initial. The graph
    /// never disposes the image.
    /// </summary>
    public Func<CommitGraphRow, ImageSource?>? AvatarSource
    {
        get => _avatarSource;
        set
        {
            _avatarSource = value;
            Invalidate();
        }
    }

    /// <summary>
    /// The letters and the identity painted in the author column where <see cref="AvatarSource"/> has no picture, in the
    /// style of an <see cref="Avatar"/> with <see cref="Avatar.UseIdentityColor"/>: the identity's colour for the
    /// letters, its tint behind them. Null, or a look without letters, paints the author's initial on a lane colour.
    /// </summary>
    public Func<CommitGraphRow, AvatarLook>? AvatarLookFor
    {
        get => _avatarLookFor;
        set
        {
            _avatarLookFor = value;
            Invalidate();
        }
    }

    /// <summary>
    /// The badge painted at the end of the subject column; ref badges and the subject stop before it. A badge that does
    /// not fit is not painted. Its tool tip shows while the pointer is over it.
    /// </summary>
    public Func<CommitGraphRow, CommitGraphBadge?>? Badge
    {
        get => _badge;
        set
        {
            _badge = value;
            Invalidate();
        }
    }

    /// <summary>
    /// The icon of a ref badge, by its kind. A null result, or a hook that throws, draws no icon, and the badge is
    /// narrower by the icon and its gap. Null (the default) draws a check on the current branch, a cloud on a remote
    /// branch, a tag, an archive box on a stash and a folder on a worktree, and nothing on a local branch or HEAD.
    /// </summary>
    public Func<RefBadgeKind, IconKind?>? BadgeIconFor
    {
        get => _badgeIconFor;
        set
        {
            _badgeIconFor = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Repaints the visible rows so <see cref="AvatarSource"/>, <see cref="AvatarLookFor"/>, <see cref="Badge"/>,
    /// <see cref="BadgeIconFor"/> and <see cref="DateFormatter"/> are asked again, and <see cref="DateTooltipFor"/> for
    /// the date under the pointer.
    /// </summary>
    public void InvalidateDecorations() => Invalidate();

    internal Tooltip? BadgeTooltipForTest => _badgeTooltip;

    internal bool HwndFreeTooltipForTest { get; set; }

    internal void MouseLeaveForTest() => OnMouseLeave();

    // Cover-fit and clipped to the initials square, the way Avatar paints a source. False when there is nothing to
    // draw or the image cannot be drawn (a disposed source, a backend without retained bitmaps), so the caller paints
    // the initial instead.
    private bool PaintAvatar(IDrawingContext ctx, CommitGraphRow row, float x, float y)
    {
        if (Ask(_avatarSource, row) is not { } source)
            return false;
        var (dest, src) = ImageFit.Compute(ImageSizeMode.Fill, source.Width, source.Height, AvatarSize, AvatarSize);
        if (dest.Width <= 0 || dest.Height <= 0)
            return false;

        var state = ctx.SaveState();
        ctx.SetClipRoundedRect(x, y, AvatarSize, AvatarSize, new CornerRadius(AvatarRadius));
        try
        {
            ctx.DrawRetainedBitmap(
                source.GetBitmap(ctx),
                x + dest.X,
                y + dest.Y,
                dest.Width,
                dest.Height,
                src.X,
                src.Y,
                src.Width,
                src.Height,
                BitmapInterpolation.Linear
            );
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            ctx.RestoreState(state);
        }
    }

    private void PaintInitials(IDrawingContext ctx, ThemeTokens tokens, CommitGraphRow row, float x, float y)
    {
        var look = Ask(_avatarLookFor, row);
        var text = Initial(row.Author);
        var fill = ColorFor(AuthorColor(row.Author));
        var color = tokens.Primary.Foreground;
        var size = tokens.FontSizeCaption - 1f;
        if (!string.IsNullOrEmpty(look.Initials))
        {
            text = look.Initials.ToUpperInvariant();
            color = Avatar.IdentityColorFor(tokens, string.IsNullOrEmpty(look.IdentityKey) ? look.Initials : look.IdentityKey);
            fill = Avatar.IdentityTint(color);
            size = AvatarLettersSizeFor(AvatarSize, tokens.FontSizeCaption);
        }
        ctx.FillRoundedRect(x, y, AvatarSize, AvatarSize, AvatarRadius, fill);
        ThemeRenderer.DrawText(ctx, text, color, x, y, AvatarSize, AvatarSize, size, tokens.FontWeightBold, hAlign: 1, vAlign: 1);
    }

    private IconKind? BadgeIcon(RefBadgeKind kind) => _badgeIconFor is null ? DefaultBadgeIcon(kind) : Ask(_badgeIconFor, kind);

    // Paints the row's trailing badge right-aligned at `right` and returns where the ref badges and subject must stop.
    private float PaintTrailingBadge(
        IDrawingContext ctx,
        ThemeTokens tokens,
        CommitGraphRow row,
        int index,
        float left,
        float textLeft,
        float right,
        float top,
        float fontSize
    )
    {
        if (Ask(_badge, row) is not { } badge)
            return right;
        if (badge.Icon is { } icon)
            return PaintTrailingIcon(ctx, badge, icon, index, left, textLeft, right, top);
        var width = BadgePadding * 2f + ThemeRenderer.MeasureText(ctx, badge.Text, fontSize, tokens.FontWeightNormal).Width;
        var x = right - width;
        if (x < textLeft)
            return right;

        var y = top + (RowHeight - BadgeHeight) / 2f;
        ctx.FillRoundedRectWithBorder(x, y, width, BadgeHeight, BadgeRadius, badge.Color.WithAlpha(28), badge.Color, 1f);
        ThemeRenderer.DrawText(
            ctx,
            badge.Text,
            tokens.Foreground,
            x + BadgePadding,
            y,
            width - BadgePadding * 2f,
            BadgeHeight,
            fontSize,
            tokens.FontWeightNormal,
            vAlign: 1
        );
        _trailingBadges[index] = (x - left, width, badge.ToolTip);
        return x - BadgeGap;
    }

    private float PaintTrailingIcon(
        IDrawingContext ctx,
        CommitGraphBadge badge,
        IconKind icon,
        int index,
        float left,
        float textLeft,
        float right,
        float top
    )
    {
        var size = TrailingIconSizeFor(RowHeight);
        var x = right - size;
        if (x < textLeft)
            return right;

        ListBoxItemContext.DrawIcon(ctx, icon, x, top + (RowHeight - size) / 2f, size, badge.Color);
        _trailingBadges[index] = (x - left, size, badge.ToolTip);
        return x - BadgeGap;
    }

    // A host hook that throws must not take painting down: its row paints as if the hook had returned null.
    private static TResult? Ask<TArgument, TResult>(Func<TArgument, TResult?>? hook, TArgument argument)
    {
        if (hook is null)
            return default;
        try
        {
            return hook(argument);
        }
        catch (Exception)
        {
            return default;
        }
    }

    // The row whose painted trailing badge, with a tool tip, is under the pointer, or -1.
    internal int TrailingBadgeRowAt(int row, float x, float y)
    {
        if (row < 0 || !_trailingBadges.TryGetValue(row, out var bounds) || string.IsNullOrEmpty(bounds.ToolTip))
            return -1;
        var content = Content;
        var top = content.Y + row * RowHeight - _offset + (RowHeight - BadgeHeight) / 2f;
        var left = content.X + bounds.X;
        var inside = y >= top && y < top + BadgeHeight && x >= left && x < left + bounds.Width;
        return inside ? row : -1;
    }

    // One tip shown at once, opened at once over a badge (it is too small to dwell on) and closed as the pointer leaves
    // it. Detaching the target closes an open tip.
    private void SyncBadgeTooltip(int row, int x, int y)
    {
        var target = TrailingBadgeRowAt(row, x, y);
        if (target == _badgeTooltipRow)
            return;
        _badgeTooltipRow = target;
        if (_badgeTooltip is not null)
            _badgeTooltip.Target = null;
        if (target < 0)
            return;

        var bounds = _trailingBadges[target];
        _badgeTooltip ??= new Tooltip { AnchorToCursor = false, HwndFreeOpenForTest = HwndFreeTooltipForTest };
        _badgeTooltip.Text = bounds.ToolTip;
        var content = Content;
        _badgeTooltip.AnchorRect = new Rectangle(
            (int)(content.X + bounds.X),
            (int)(content.Y + target * RowHeight - _offset + (RowHeight - BadgeHeight) / 2f),
            (int)MathF.Ceiling(bounds.Width),
            (int)BadgeHeight
        );
        _badgeTooltip.Target = this;
        _badgeTooltip.IsOpen = true;
    }

    private void CloseBadgeTooltipIfBadgeGone()
    {
        if (_badgeTooltipRow < 0)
            return;
        if (!_trailingBadges.TryGetValue(_badgeTooltipRow, out var bounds) || string.IsNullOrEmpty(bounds.ToolTip))
            CloseBadgeTooltip();
    }

    private void CloseBadgeTooltip()
    {
        _badgeTooltipRow = -1;
        if (_badgeTooltip is not null)
            _badgeTooltip.Target = null;
    }

    private void CloseTooltips()
    {
        CloseDateTooltip();
        CloseBadgeTooltip();
    }

    protected override void OnDisposing()
    {
        CloseDateTooltip();
        _dateTooltip?.Dispose();
        if (_badgeTooltip is not null)
        {
            _badgeTooltip.Target = null;
            _badgeTooltip.Dispose();
        }
        base.OnDisposing();
    }
}
