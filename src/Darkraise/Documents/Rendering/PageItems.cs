using System.Numerics;
using Darkraise.Layout.Paging;
using Darkraise.Layout.Painting;

namespace Darkraise.Documents.Rendering;

/// <summary>
/// The items of a display list by the pages they show on, found in one walk: a page is drawn without a look at all the others,
/// and a group of items is opened only on pages that have something of it.
/// </summary>
internal sealed class PageItems
{
    // Boxes that lie over each other and over all pages could ask for any number.
    private const long MostEntries = 8_000_000;
    private const float MostScale = 1e6f;
    private const float FarthestPlace = 1e9f;

    private readonly List<DisplayItem>[] _pages;
    private readonly float[] _tops;
    private readonly Dictionary<DisplayItem, DisplayRect> _layers = new(ReferenceEqualityComparer.Instance);
    private long _entries;

    /// <summary>Sorts a list.</summary>
    /// <param name="items">The list.</param>
    /// <param name="tops">Where each page starts, and where the last one ends.</param>
    /// <param name="isPaper">Whether the one page is a sheet of paper whose text may stick out of it.</param>
    /// <param name="ascentOf">How far the letters of a run reach over its baseline.</param>
    /// <param name="cancellationToken">Ends the walk.</param>
    /// <param name="axis">Which way the pages follow each other.</param>
    internal PageItems(
        IReadOnlyList<DisplayItem> items,
        float[] tops,
        bool isPaper,
        Func<TextRunItem, float> ascentOf,
        CancellationToken cancellationToken,
        PageAxis axis = default
    )
    {
        Axis = axis;
        _tops = tops;
        _pages = [.. Enumerable.Range(0, tops.Length - 1).Select(_ => new List<DisplayItem>())];
        var open = new Stack<Group>();
        Matrix3x2 matrix = Matrix3x2.Identity;
        // How many groups are open whose content cannot be shown.
        int hidden = 0;
        for (int i = 0; i < items.Count; i++)
        {
            if ((i & 1023) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            DisplayItem item = items[i];
            if (item is PopItem)
            {
                if (hidden > 0)
                    hidden--;
                else if (open.TryPop(out Group? closed))
                {
                    matrix = closed.Before;
                    foreach (int page in closed.Pages)
                        Add(page, item);
                    if (closed.Bounds is { } bounds)
                    {
                        if (closed.Item is PushOpacityItem or PushLayerItem)
                            _layers[closed.Item] = bounds;
                        if (open.TryPeek(out Group? outer))
                            outer.Grow(bounds);
                    }
                }

                continue;
            }

            if (IsGroup(item))
            {
                Matrix3x2 inner = item is PushTransformItem transform ? transform.Transform * matrix : matrix;
                if (hidden > 0 || !IsUsable(inner))
                {
                    hidden++;
                    continue;
                }

                open.Push(new Group(item, matrix));
                matrix = inner;
                continue;
            }

            if (hidden > 0 || PagePainter.ReachOf(item, ascentOf) is not { } reach)
                continue;
            DisplayRect placed = PagePainter.Placed(reach.Bounds, matrix);
            if (!IsNear(placed.X) || !IsNear(placed.Y) || !IsNear(placed.Right) || !IsNear(placed.Bottom))
                continue;
            (float top, float bottom) = axis.SpanOf(placed);
            if (reach.Middle is { } middle && !isPaper)
                top = bottom = axis.PlaceOf(Vector2.Transform(middle, matrix));
            if (bottom < 0 || top >= tops[^1])
                continue;
            if (open.TryPeek(out Group? around))
                around.Grow(placed);
            int last = PageAt(bottom);
            for (int page = PageAt(top); page <= last && _entries < MostEntries; page++)
            {
                foreach (Group group in open)
                {
                    if (!group.Pages.Add(page))
                        break;
                    group.IsNew = true;
                }

                // The outermost first.
                foreach (Group group in open.Reverse().SkipWhile(group => !group.IsNew))
                {
                    group.IsNew = false;
                    Add(page, group.Item);
                }

                Add(page, item);
            }
        }

        IsComplete = _entries < MostEntries;
        while (open.TryPop(out Group? left))
            foreach (int page in left.Pages)
                Add(page, PopItem.Instance);

        int PageAt(float y)
        {
            int found = Array.BinarySearch(tops, Math.Max(0, y));
            return Math.Min(_pages.Length - 1, found >= 0 ? found : ~found - 1);
        }

        void Add(int page, DisplayItem item)
        {
            _entries++;
            _pages[page].Add(item);
        }
    }

    // A group that is open, and the pages that have something of it.
    private sealed class Group(DisplayItem item, Matrix3x2 before)
    {
        internal DisplayItem Item => item;
        internal Matrix3x2 Before => before;
        internal HashSet<int> Pages { get; } = [];
        internal bool IsNew { get; set; }
        internal DisplayRect? Bounds { get; private set; }

        internal void Grow(DisplayRect by) => Bounds = Bounds is { } own ? LayerBounds.Union(own, by) : by;
    }

    /// <summary>Which way the pages follow each other.</summary>
    internal PageAxis Axis { get; }

    /// <summary>Where a page starts and ends on that way.</summary>
    internal (float From, float To) EndsOf(int page) => (_tops[page], _tops[page + 1]);

    /// <summary>Whether no item is left out because there were too many.</summary>
    internal bool IsComplete { get; }

    /// <summary>The items of a page in the order they are drawn in, with the groups around them.</summary>
    internal IReadOnlyList<DisplayItem> Of(int page) => _pages[page];

    /// <summary>What the content of a layer covers, in the units of the list.</summary>
    internal DisplayRect? BoundsOf(DisplayItem layer) => _layers.TryGetValue(layer, out DisplayRect bounds) ? bounds : null;

    internal static bool IsGroup(DisplayItem item) =>
        item is PushClipItem or PushScrollItem or PushTextClipItem or PushTransformItem or PushOpacityItem or PushLayerItem;

    private static bool IsUsable(Matrix3x2 m) =>
        MathF.Abs(m.M11) <= MostScale
        && MathF.Abs(m.M12) <= MostScale
        && MathF.Abs(m.M21) <= MostScale
        && MathF.Abs(m.M22) <= MostScale
        && IsNear(m.M31)
        && IsNear(m.M32);

    // Not for what is no number either.
    private static bool IsNear(float value) => MathF.Abs(value) <= FarthestPlace;
}
