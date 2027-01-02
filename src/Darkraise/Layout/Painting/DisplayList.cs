using System.Numerics;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout.Painting;

/// <summary>
/// What one frame of a page draws, in CSS painting order (CSS 2.1 Appendix E): the canvas, then each stacking context's
/// backgrounds and borders, negative layers, blocks, inline content, positioned layers and positive layers, with clips,
/// opacity groups, transforms and scroll containers as nested groups. Everything is at the page's and every scroll
/// container's current scroll offsets. Immutable.
/// </summary>
public sealed partial class DisplayList
{
    private readonly DisplayItem[] _items;
    private readonly HitRegion[] _hits;

    internal DisplayList(DisplayItem[] items, HitRegion[] hits, float width, float height)
    {
        _items = items;
        _hits = hits;
        Width = width;
        Height = height;
    }

    /// <summary>The items in the order they are drawn; every group start has its <see cref="PopItem"/>.</summary>
    public IReadOnlyList<DisplayItem> Items => _items;

    /// <summary>The viewport's width in CSS pixels.</summary>
    public float Width { get; }

    /// <summary>The viewport's height in CSS pixels.</summary>
    public float Height { get; }

    /// <summary>The page's horizontal scroll offset.</summary>
    public float ScrollX { get; init; }

    /// <summary>The page's vertical scroll offset.</summary>
    public float ScrollY { get; init; }

    /// <summary>The page's scrollable width, at least the viewport's.</summary>
    public float ScrollWidth { get; init; }

    /// <summary>The page's scrollable height, at least the viewport's.</summary>
    public float ScrollHeight { get; init; }

    /// <summary>Whether the page's scrollbars are dark: the root element's used <c>color-scheme</c>.</summary>
    public bool UsesDarkScheme { get; init; }

    // What its items and hit regions are counted at.
    internal long HeldBytes { get; init; }

    // Why the list ends before everything is drawn.
    internal DisplayListCut Cut { get; init; }

    // The list with some items replaced: map gives an item's replacements, or null to keep it. Hit regions move with
    // the item they were tested before.
    internal DisplayList Rewrite(Func<DisplayItem, IReadOnlyList<DisplayItem>?> map)
    {
        var items = new List<DisplayItem>(_items.Length);
        int[] moved = new int[_items.Length + 1];
        for (int i = 0; i < _items.Length; i++)
        {
            moved[i] = items.Count;
            if (map(_items[i]) is { } replacements)
                items.AddRange(replacements);
            else
                items.Add(_items[i]);
        }
        moved[_items.Length] = items.Count;
        HitRegion[] hits = [.. _hits.Select(hit => hit with { Index = moved[hit.Index] })];
        return new DisplayList([.. items], hits, Width, Height)
        {
            ScrollX = ScrollX,
            ScrollY = ScrollY,
            ScrollWidth = ScrollWidth,
            ScrollHeight = ScrollHeight,
            UsesDarkScheme = UsesDarkScheme,
            Cut = Cut,
        };
    }

    /// <summary>
    /// Finds the element at a point of the viewport, as <c>document.elementFromPoint</c> does: the topmost box in
    /// painting order whose border box (or line fragment) holds the point inside every clip and transform around it,
    /// leaving out boxes with <c>visibility: hidden</c> or <c>pointer-events: none</c>. Text hits its parent element, and a point
    /// on a shape of an inline <c>svg</c> hits the shape.
    /// </summary>
    /// <param name="x">The point's x from the viewport's left.</param>
    /// <param name="y">The point's y from the viewport's top.</param>
    /// <returns>The element, or null outside every box.</returns>
    public HtmlElement? HitTest(float x, float y) => HitTest(x, y, passes: null);

    // The topmost element the pointer does not pass through.
    internal HtmlElement? HitTest(float x, float y, Func<HtmlElement, bool>? passes) => Hits(x, y, passes).FirstOrDefault();

    // The elements at a point, the topmost first; one with more than one part there comes again.
    internal IEnumerable<HtmlElement> Hits(float x, float y, Func<HtmlElement, bool>? passes)
    {
        var found = new List<(HitRegion Region, Vector2 Point)>();
        var states = new Stack<(Vector2 Point, bool Inside)>();
        var point = new Vector2(x, y);
        bool inside = true;
        int next = 0;
        for (int i = 0; i <= _items.Length; i++)
        {
            for (; next < _hits.Length && _hits[next].Index == i; next++)
                if (inside && _hits[next].Radii.Contains(_hits[next].Bounds, point.X, point.Y))
                    found.Add((_hits[next], point));
            if (i == _items.Length)
                break;
            switch (_items[i])
            {
                case PushClipItem clip:
                    states.Push((point, inside));
                    inside = inside && clip.Contains(point.X, point.Y);
                    break;
                case PushScrollItem scroll:
                    states.Push((point, inside));
                    inside = inside && scroll.Radii.Contains(scroll.Viewport, point.X, point.Y);
                    break;
                case PushTransformItem transform:
                    states.Push((point, inside));
                    if (Matrix3x2.Invert(transform.Transform, out Matrix3x2 inverse))
                        point = Vector2.Transform(point, inverse);
                    else
                        inside = false;
                    break;
                case PushOpacityItem or PushTextClipItem or PushLayerItem:
                    states.Push((point, inside));
                    break;
                case PopItem when states.Count > 0:
                    (point, inside) = states.Pop();
                    break;
            }
        }
        for (int i = found.Count - 1; i >= 0; i--)
        {
            (HitRegion region, Vector2 at) = found[i];
            HtmlElement? element =
                region.Shapes is not null ? region.Shapes()?.HitTest(at.X - region.Bounds.X, at.Y - region.Bounds.Y, passes)
                : passes?.Invoke(region.Element) == true ? null
                : region.Element;
            if (element is not null)
                yield return element;
        }
    }
}

// A box's hit area, tested once the items before Index are drawn: the groups open at that point apply to it. With shapes,
// the content box of an inline svg, of which those are hit and not the box.
internal readonly record struct HitRegion(
    int Index,
    DisplayRect Bounds,
    BoxRadii Radii,
    HtmlElement Element,
    Func<SvgDrawing?>? Shapes = null
);

internal enum DisplayListCut : byte
{
    None,

    // It reached LayoutLimits.MaxDisplayBytes.
    Size,

    // The page's meter ended it.
    Time,
}
