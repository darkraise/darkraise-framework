using Darkraise.Css;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>
/// Lays out a styled document in a viewport: builds the box tree, lays out the root in the initial containing block,
/// and answers each element's border box (the union of its boxes' and fragments', as <c>getBoundingClientRect()</c>)
/// and the number of lines its own text runs over.
/// </summary>
internal sealed class DocumentLayout
{
    private readonly Dictionary<HtmlElement, LayoutRect> _boxes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<HtmlElement, HashSet<int>> _lineTops = new(ReferenceEqualityComparer.Instance);

    private DocumentLayout(LayoutBox? root) => Root = root;

    internal LayoutBox? Root { get; }

    internal IReadOnlyList<LayoutIssue> Issues { get; private init; } = [];

    internal static DocumentLayout Run(
        HtmlDocument document,
        StyleEngine styles,
        ITextMeasurer measurer,
        ILineBreaker breaker,
        float viewportWidth,
        float viewportHeight,
        Func<HtmlElement, ImageSize?>? imageSizes = null
    )
    {
        // ex and ch follow the measurer's default font, as CSS Values 4 §6.1.1 allows for the element's own one.
        FontLineMetrics metrics = measurer.GetMetrics(measurer.ResolveFont(new FontQuery(["sans-serif"], 16)));
        (double Ex, double Ch) ratios = (metrics.XHeight / 16, metrics.ZeroAdvance / 16);
        if (styles.FontRatios != ratios)
            styles.FontRatios = ratios;
        var context = new LayoutContext(measurer, breaker, viewportWidth, viewportHeight) { ImageSizes = imageSizes };
        var builder = new BoxTreeBuilder(styles);
        LayoutBox? root = builder.Build(document);
        var layout = new DocumentLayout(root) { Issues = builder.Issues };
        if (root is not null)
        {
            BlockLayout.Layout(root, viewportWidth, viewportHeight, context, isRoot: true);
            root.X = root.Margin.Left;
            root.Y = root.Margin.Top;
            Positioning.Run(root, context);
            layout.Collect(root, 0, 0);
        }
        return layout;
    }

    // The element's border box from the viewport's top left; null for one with no box.
    internal LayoutRect? BorderBox(HtmlElement element) => _boxes.TryGetValue(element, out LayoutRect rect) ? rect : null;

    // The number of distinct lines the element's own text nodes have fragments on; 0 without such text.
    internal int LineCount(HtmlElement element) => _lineTops.TryGetValue(element, out HashSet<int>? tops) ? tops.Count : 0;

    private void Add(HtmlElement? element, LayoutRect rect)
    {
        if (element is null)
            return;
        _boxes[element] = _boxes.TryGetValue(element, out LayoutRect existing) ? existing.Union(rect) : rect;
    }

    // Origin: where the coordinates of the box's X and Y start.
    private void Collect(LayoutBox box, float originX, float originY)
    {
        float x = originX + box.X;
        float y = originY + box.Y;
        Add(box.Element, new LayoutRect(x, y, box.Width, box.Height));
        if (box.ChildrenInline)
            CollectInline(box.Children, x, y);
        else
            foreach (LayoutBox child in box.Children)
                Collect(child, x, y);
    }

    // Inline-level boxes: fragments relative to the container's border box at (x, y).
    private void CollectInline(List<LayoutBox> boxes, float x, float y)
    {
        foreach (LayoutBox box in boxes)
        {
            switch (box.Kind)
            {
                case BoxKind.Inline:
                case BoxKind.LineBreak:
                    foreach (LayoutRect fragment in box.Fragments ?? [])
                        Add(box.Element, fragment.Offset(x, y));
                    CollectInline(box.Children, x, y);
                    break;
                case BoxKind.Text:
                    if (
                        box.Node?.ParentNode is HtmlElement parent
                        && box.Fragments is { } fragments
                        && !string.IsNullOrWhiteSpace(box.Text)
                    )
                    {
                        if (!_lineTops.TryGetValue(parent, out HashSet<int>? tops))
                            _lineTops[parent] = tops = [];
                        foreach (LayoutRect fragment in fragments)
                            if (fragment.Width > 0 && fragment.Height > 0)
                                tops.Add((int)Math.Round((fragment.Y + y) * 4));
                    }
                    break;
                case BoxKind.Atomic:
                case BoxKind.Block:
                    Collect(box, x, y);
                    break;
            }
        }
    }
}
