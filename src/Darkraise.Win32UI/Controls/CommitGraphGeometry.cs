using System.Globalization;
using Darkraise.Git.Graph;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls;

internal readonly record struct GraphSegment(float X1, float Y1, float X2, float Y2, int Color);

internal readonly record struct BadgePlacement(RefBadge Badge, float X, float Width);

internal readonly record struct ColumnLayout(float SubjectRight, float AuthorX, float ShaX, float DateX, float DateRight);

// Pure row geometry for CommitGraph: everything here is testable without a window or a drawing context.
[ThemeExempt(
    "commit-graph row geometry: lane pitch, dot, badge and column metrics are drawing geometry sized to the "
        + "RowHeight and LaneWidth contract, not page spacing"
)]
internal static class CommitGraphGeometry
{
    public const float LanePadding = 3f;
    public const float DotRadius = 4f;
    public const float ColumnGap = 10f;
    public const float BadgePadding = 6f;
    public const float BadgeIconSize = 10f;
    public const float BadgeIconGap = 4f;
    public const float BadgeGap = 4f;
    public const float AvatarTextGap = 6f;
    public const float AvatarRadius = 2f;
    public const float BadgeRadius = 3f;
    public const int LanePaletteSize = 8;

    public const int VkReturn = 0x0D;
    public const int VkPrior = 0x21;
    public const int VkNext = 0x22;
    public const int VkEnd = 0x23;
    public const int VkHome = 0x24;
    public const int VkUp = 0x26;
    public const int VkDown = 0x28;

    // Chips and avatars scale with the row: 16 and 14 px at the default 22 px row.
    public static float BadgeHeightFor(float rowHeight) => rowHeight - 6f;

    public static float AvatarSizeFor(float rowHeight) => rowHeight - 8f;

    // An avatar's letters: a little under half the tile, so the two widest ("WW", bold) stay inside it, and never above
    // the size a lone initial has. Below 17 px the size stops at 8, where all but the widest pairs still fit.
    public static float AvatarLettersSizeFor(float avatarSize, float captionSize) =>
        MathF.Min(captionSize - 1f, MathF.Max(8f, avatarSize * 0.48f));

    public static float TrailingIconSizeFor(float rowHeight) => rowHeight - 8f;

    public static float LaneX(int lane, float laneWidth) => LanePadding + laneWidth * lane + laneWidth / 2f;

    public static float GraphWidth(GraphRow row, float laneWidth) => LanePadding * 2f + laneWidth * Math.Max(row.LaneCount, 1);

    public static bool IsMerge(GraphRow row)
    {
        var outgoing = 0;
        foreach (var edge in row.Edges)
        {
            if (edge.Kind == GraphEdgeKind.Outgoing)
                outgoing++;
        }
        return outgoing > 1;
    }

    // Incoming edges end at the commit dot, outgoing edges start there, pass-through edges span the row.
    public static IReadOnlyList<GraphSegment> Segments(GraphRow row, float top, float rowHeight, float laneWidth) =>
        Segments(row, top, rowHeight, laneWidth, []);

    // Incoming edges, then the lanes passing straight through (replayed from the row's block, then any explicit edge a
    // hand-built row carries), then outgoing edges: the order the builder emitted its edges in.
    public static IReadOnlyList<GraphSegment> Segments(
        GraphRow row,
        float top,
        float rowHeight,
        float laneWidth,
        List<GraphLane> scratch
    )
    {
        row.GetPassThrough(scratch);
        var middle = top + rowHeight / 2f;
        var bottom = top + rowHeight;
        var segments = new List<GraphSegment>(row.Edges.Count + scratch.Count);
        foreach (var edge in row.Edges)
        {
            if (edge.Kind == GraphEdgeKind.Incoming)
                segments.Add(
                    new GraphSegment(LaneX(edge.FromLane, laneWidth), top, LaneX(edge.ToLane, laneWidth), middle, edge.Color)
                );
        }
        foreach (var lane in scratch)
        {
            var x = LaneX(lane.Lane, laneWidth);
            segments.Add(new GraphSegment(x, top, x, bottom, lane.Color));
        }
        foreach (var edge in row.Edges)
        {
            if (edge.Kind == GraphEdgeKind.PassThrough)
            {
                var x = LaneX(edge.FromLane, laneWidth);
                segments.Add(new GraphSegment(x, top, x, bottom, edge.Color));
            }
        }
        foreach (var edge in row.Edges)
        {
            if (edge.Kind is not GraphEdgeKind.Incoming and not GraphEdgeKind.PassThrough)
                segments.Add(
                    new GraphSegment(LaneX(edge.FromLane, laneWidth), middle, LaneX(edge.ToLane, laneWidth), bottom, edge.Color)
                );
        }
        return segments;
    }

    public static ColumnLayout Columns(float width, float authorWidth, float shaWidth, float dateWidth)
    {
        var dateRight = width - ColumnGap;
        var dateX = dateRight - dateWidth;
        var shaX = dateX - shaWidth;
        var authorX = shaX - authorWidth;
        return new ColumnLayout(authorX - ColumnGap, authorX, shaX, dateX, dateRight);
    }

    // A row drops the columns that would start left of its text; the subject ends at the first one it keeps.
    public static float SubjectRight(ColumnLayout columns, float textLeft) =>
        columns.AuthorX >= textLeft ? columns.SubjectRight
        : columns.ShaX >= textLeft ? columns.ShaX - ColumnGap
        : columns.DateX >= textLeft ? columns.DateX - ColumnGap
        : columns.DateRight;

    public static IconKind? DefaultBadgeIcon(RefBadgeKind kind) =>
        kind switch
        {
            RefBadgeKind.CurrentBranch => IconKind.Check,
            RefBadgeKind.RemoteBranch => IconKind.Cloud,
            RefBadgeKind.Tag => IconKind.Tag,
            RefBadgeKind.Stash => IconKind.Archive,
            RefBadgeKind.Worktree => IconKind.Folder,
            _ => null,
        };

    // `iconFor` is the resolver the badge is painted with; null is DefaultBadgeIcon.
    public static bool HasIcon(RefBadgeKind kind, Func<RefBadgeKind, IconKind?>? iconFor = null) =>
        (iconFor ?? DefaultBadgeIcon)(kind) is not null;

    public static float BadgeWidth(RefBadge badge, float textWidth, Func<RefBadgeKind, IconKind?>? iconFor = null) =>
        BadgePadding * 2f + textWidth + (HasIcon(badge.Kind, iconFor) ? BadgeIconSize + BadgeIconGap : 0f);

    // Badges are laid out left to right and stop at the first one that does not fit whole, leaving `reserve` pixels
    // before `right` free for the subject.
    public static IReadOnlyList<BadgePlacement> LayoutBadges(
        IReadOnlyList<RefBadge> badges,
        float left,
        float right,
        Func<RefBadge, float> measureText,
        float reserve = 0f,
        Func<RefBadgeKind, IconKind?>? iconFor = null
    )
    {
        var placements = new List<BadgePlacement>(badges.Count);
        var x = left;
        foreach (var badge in badges)
        {
            var width = BadgeWidth(badge, measureText(badge), iconFor);
            if (x + width > right - reserve)
                break;
            placements.Add(new BadgePlacement(badge, x, width));
            x += width + BadgeGap;
        }
        return placements;
    }

    public static float SubjectLeft(IReadOnlyList<BadgePlacement> placements, float left) =>
        placements.Count == 0 ? left : placements[^1].X + placements[^1].Width + BadgeGap;

    // Length of a conventional-commit prefix such as "feat(scope)!:" (colon included), or 0 when there is none.
    public static int ConventionalPrefixLength(string subject)
    {
        var i = 0;
        while (i < subject.Length && subject[i] is >= 'a' and <= 'z')
            i++;
        if (i == 0)
            return 0;
        if (i < subject.Length && subject[i] == '(')
        {
            var close = subject.IndexOf(')', i + 1);
            if (close < 0)
                return 0;
            i = close + 1;
        }
        if (i < subject.Length && subject[i] == '!')
            i++;
        return i + 1 < subject.Length && subject[i] == ':' && subject[i + 1] == ' ' ? i + 1 : 0;
    }

    public static int ContentHeight(int count, float rowHeight) => (int)MathF.Ceiling(count * rowHeight);

    public static int ClampOffset(int offset, int contentHeight, int viewportHeight) =>
        Math.Clamp(offset, 0, Math.Max(0, contentHeight - viewportHeight));

    public static (int First, int Last) VisibleRows(int offset, int viewportHeight, float rowHeight, int count)
    {
        if (count == 0 || viewportHeight <= 0)
            return (0, -1);
        var first = Math.Min((int)(offset / rowHeight), count - 1);
        // The row the viewport's bottom edge cuts through is visible too, however little of it shows.
        var last = Math.Min((int)MathF.Ceiling((offset + viewportHeight) / rowHeight) - 1, count - 1);
        return (first, last);
    }

    public static int RowAt(int y, int offset, float rowHeight, int count)
    {
        if (y < 0)
            return -1;
        var index = (int)((y + offset) / rowHeight);
        return index < count ? index : -1;
    }

    // The smallest scroll change that brings the row fully into view with `margin` rows beyond it, or as many as a short
    // viewport holds on both sides. The caller clamps the result, so a row near an end of the list gets what is there.
    public static int RevealOffset(int index, int offset, int viewportHeight, float rowHeight, int margin = 0)
    {
        var beyond = Math.Clamp((int)((viewportHeight / rowHeight - 1f) / 2f), 0, margin) * rowHeight;
        var top = index * rowHeight - beyond;
        var bottom = (index + 1) * rowHeight + beyond;
        if (top < offset)
            return (int)MathF.Floor(top);
        if (bottom > offset + viewportHeight)
            return (int)MathF.Ceiling(bottom - viewportHeight);
        return offset;
    }

    public static int PageRows(int viewportHeight, float rowHeight) => Math.Max(1, (int)(viewportHeight / rowHeight) - 1);

    // The row a navigation key moves the selection to, or int.MinValue when the key is not a navigation key.
    public static int NavigationTarget(int keyCode, int selected, int count, int pageRows)
    {
        if (count == 0)
            return int.MinValue;
        var target = keyCode switch
        {
            VkUp => selected - 1,
            VkDown => selected + 1,
            VkPrior => selected - pageRows,
            VkNext => selected + pageRows,
            VkHome => 0,
            VkEnd => count - 1,
            _ => int.MinValue,
        };
        return target == int.MinValue ? target : Math.Clamp(target, 0, count - 1);
    }

    public static int PaletteIndex(int color) => ((color % LanePaletteSize) + LanePaletteSize) % LanePaletteSize;

    // FNV-1a: string.GetHashCode is randomized per process, and an author's avatar color must not change between runs.
    // Never negative; the painter wraps it by the palette in use.
    public static int AuthorColor(string author)
    {
        var hash = 2166136261u;
        foreach (var character in author)
        {
            hash ^= character;
            hash *= 16777619u;
        }
        return (int)(hash & int.MaxValue);
    }

    public static string Initial(string author)
    {
        foreach (var character in author)
        {
            if (!char.IsWhiteSpace(character))
                return char.ToUpperInvariant(character).ToString();
        }
        return "?";
    }

    public static string FormatDate(DateTimeOffset when, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(when, zone).ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture);
}
