using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout.Painting;

/// <summary>
/// Builds a frame's <see cref="DisplayList"/> from a laid-out document in CSS 2.1 Appendix E's order. Boxes that are
/// positioned or make a stacking context are layers, painted from their stacking context's lists (negative z-index,
/// then positioned boxes and zero z-index in tree order, then positive z-index); the rest paint in flow: backgrounds
/// and borders of blocks first, then inline content, inline blocks and replaced content, each atomically. A layer gets
/// the overflow clips of the ancestors between it and its stacking context that contain it; outlines come last in
/// their stacking context.
/// </summary>
internal sealed partial class DisplayListBuilder
{
    private readonly DocumentLayout _layout;
    private readonly LayoutContext _context;
    private readonly IPageTextMeasurer? _pageFonts;
    private readonly List<DisplayItem> _items = [];
    private readonly List<HitRegion> _hits = [];
    private readonly Dictionary<LayoutBox, Layer> _layers = new(ReferenceEqualityComparer.Instance);

    // The parts of collapsed tables that a layer, themselves or one around them, paints after the table's borders.
    private HashSet<LayoutBox>? _overBorders;

    // The clips open in the stacking context being painted, which an outline painted at its end reopens.
    private readonly List<DisplayItem> _clips = [];
    private readonly List<Outline> _outlines = [];

    // Every group open, innermost last; where the current stacking context's clips start in _clips.
    private readonly List<DisplayItem> _groups = [];
    private int _clipBase;

    // The root whose background is painted inside its effects.
    private LayoutBox? _canvasRoot;

    // The body whose background went to the canvas: its own box paints none.
    private LayoutBox? _canvasSource;

    // Inside a transform a fixed background moves with its box, as in browsers.
    private bool _isTransformed;

    // Where what is painted can be seen; null where all of it is wanted.
    private readonly DisplayRect? _seen;

    // Inside a picture, whose filters may move what it holds.
    private bool _isInPicture;

    // By the container, and whether those far from the window are left out.
    private readonly Dictionary<
        (LayoutBox Container, bool IsWhole),
        Dictionary<LayoutBox, List<(LineFragment Fragment, int Start, int End)>>
    > _texts = [];

    // The atomic inlines an ellipsis hides, of the containers in _texts.
    private readonly HashSet<LayoutBox> _afterEllipsis = new(ReferenceEqualityComparer.Instance);

    // What each box's backgrounds with background-clip: text show through, until its content is painted.
    private readonly Dictionary<(HtmlElement? Element, ComputedStyle Style), List<DisplayItem>> _textClips = [];

    // What a gradient's stop, a text's shadow and a character with its advance and offset take.
    private const int BytesPerStop = 32;
    private const int BytesPerPoint = 16;
    private const int BytesPerShadow = 32;
    private const int BytesPerContext = 112;
    private const int BytesPerCharacter = 12;

    private long _room;
    private bool _hasLayers;

    // Chrome's, in device pixels.
    private const float MostInkMargin = 13;

    private DisplayListBuilder(DocumentLayout layout, LayoutContext context, long room, bool whole)
    {
        _room = room;
        if (!whole)
            _seen = NearWindow(layout);
        _layout = layout;
        _context = context;
        _pageFonts = context.Measurer is IPageTextMeasurer { HasPageFonts: true } fonts ? fonts : null;
    }

    // A window more on each side holds what letters and lines reach past their boxes, and a pointer dragged out of the window.
    internal static DisplayRect NearWindow(DocumentLayout layout) =>
        new DisplayRect(0, 0, layout.ViewportWidth, layout.ViewportHeight).Inflate(
            layout.ViewportHeight,
            layout.ViewportWidth,
            layout.ViewportHeight,
            layout.ViewportWidth
        );

    // Not whole, it leaves out the text and the boxes that are far from the window, but for their pictures.
    internal static DisplayList Build(DocumentLayout layout, long most, bool whole)
    {
        DisplayItem[] items = [];
        HitRegion[] hits = [];
        var cut = DisplayListCut.None;
        long held = 0;
        if (layout.Root is { } root && layout.Context is { } context)
        {
            var builder = new DisplayListBuilder(layout, context, most, whole);
            cut = builder.Paint(root);
            if (builder._hasLayers)
                LayerBounds.Measure(builder._items, builder.ReachOf);
            items = [.. builder._items];
            hits = [.. builder._hits];
            held = most - Math.Max(builder._room, 0);
        }
        return new DisplayList(items, hits, layout.ViewportWidth, layout.ViewportHeight)
        {
            ScrollX = layout.ScrollX,
            ScrollY = layout.ScrollY,
            ScrollWidth = layout.ScrollWidth,
            ScrollHeight = layout.ScrollHeight,
            UsesDarkScheme = layout.Root?.Style.UsesDarkScheme ?? false,
            Cut = cut,
            HeldBytes = held,
        };
    }

    // What a run's letters may cover: they reach past their line, and slanted ones past their advances.
    private DisplayRect ReachOf(TextRunItem run)
    {
        FontLineMetrics metrics = run.PageFont?.Metrics ?? _context.Measurer.GetMetrics(run.Font);
        float height = Math.Max(1, metrics.Ascent + metrics.Descent);
        return new DisplayRect(run.X - height, run.Baseline - 2 * height, run.Width + 2 * height, 3 * height);
    }

    private bool IsFar(DisplayRect rect) =>
        _seen is { } seen
        && !_isTransformed
        && !_isInPicture
        && (rect.Bottom < seen.Y || rect.Y > seen.Bottom || rect.Right < seen.X || rect.X > seen.Right);

    // Whether a box has nothing to paint but what is inside of its border, and no picture that is to be read.
    private static bool IsPlain(ComputedStyle style) =>
        style.Get(PaintStyles.BoxShadow) is CssKeyword
        && style.Get(PaintStyles.BackgroundImage) is CssKeyword or CssValueList { Items: [CssKeyword] };

    private DisplayListCut Paint(LayoutBox root)
    {
        try
        {
            var top = new Layer(root, null, null, stackingContext: true, z: 0, order: 0);
            _layers[root] = top;
            CollectLayers(root, top, null, []);
            PaintCanvas(root);
            // The page's background goes through the root's effects, as in Chrome, but does not move with the root's box.
            bool isApart = root.Style.HasTransform() || root.Style.HasClipPath();
            if (isApart)
                PaintCanvasBackground(root);
            else
                _canvasRoot = root;
            PaintLayer(top);
            foreach (LayoutBox box in _layout.TopLayer)
                PaintTop(box);
            return DisplayListCut.None;
        }
        catch (DisplayListFullException)
        {
            CloseGroups();
            return DisplayListCut.Size;
        }
        catch (PassEndedException)
        {
            CloseGroups();
            return DisplayListCut.Time;
        }
    }

    // A list that ends early closes what it opened, so that a painter's groups still match.
    private void CloseGroups()
    {
        int open = 0;
        foreach (DisplayItem item in _items)
            open += item switch
            {
                PushClipItem or PushTextClipItem or PushScrollItem or PushOpacityItem or PushTransformItem => 1,
                PushLayerItem => 1,
                PopItem => -1,
                _ => 0,
            };
        for (; open > 0; open--)
            _items.Add(PopItem.Instance);
    }

    // Bytes: what the item holds past its own fields.
    private void Add(DisplayItem item, long bytes = 0)
    {
        Take(LayoutLimits.BytesPerDisplayItem + bytes);
        _items.Add(item);
    }

    private void AddHit(HitRegion hit)
    {
        Take(LayoutLimits.BytesPerHit);
        _hits.Add(hit);
    }

    private void Take(long bytes)
    {
        _context.Step(1 + (int)(bytes / 256));
        _room -= bytes;
        if (_room < 0)
            throw new DisplayListFullException();
    }

    private sealed class DisplayListFullException : Exception;

    // A box of the top layer: a stacking context over everything painted before it.
    private void PaintTop(LayoutBox box)
    {
        var layer = new Layer(box, null, null, stackingContext: true, z: 0, _layers.Count);
        _layers[box] = layer;
        CollectLayers(box, layer, null, []);
        PaintLayer(layer);
    }

    // A positioned box or one making a stacking context. Clips are the ancestors whose overflow clip applies to it,
    // outermost first, between it and its stacking context (that one included); Container is the line container whose
    // lines hold an inline layer; Context is the stacking context around it.
    private sealed class Layer(LayoutBox box, Layer? context, LayoutBox? container, bool stackingContext, int z, int order)
    {
        internal LayoutBox Box { get; } = box;

        internal Layer? Context { get; } = context;

        internal LayoutBox? Container { get; } = container;

        // Whether a layer right in this stacking context blends with what it paints, and whether any inside it filters that.
        internal bool HasBlending { get; set; }

        internal bool HasBackdropFilter { get; set; }

        internal bool IsStackingContext { get; } = stackingContext;

        internal int Z { get; } = z;

        internal int Order { get; } = order;

        internal LayoutBox[] Clips { get; set; } = [];

        internal List<Layer>? Negative { get; set; }

        internal List<Layer>? Normal { get; set; }

        internal List<Layer>? Positive { get; set; }
    }

    private readonly record struct Outline(BorderItem Item, DisplayItem[] Clips);

    // Layers.

    private void CollectLayers(LayoutBox box, Layer context, LayoutBox? container, List<LayoutBox> path)
    {
        path.Add(box);
        if (box.Marker is { } marker)
            CollectChild(marker, box, context, null, path);
        LayoutBox? inner =
            box.ChildrenInline ? box
            : box.Kind == BoxKind.Inline ? container
            : null;
        foreach (LayoutBox child in box.Children)
            CollectChild(child, box, context, inner, path);
        path.RemoveAt(path.Count - 1);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CollectChild(LayoutBox child, LayoutBox parent, Layer context, LayoutBox? container, List<LayoutBox> path)
    {
        if (child.Kind is BoxKind.Text or BoxKind.LineBreak || child.HidesContent)
            return;
        _context.Step(1);
        ComputedStyle style = child.Style;
        string position = child.Position;
        bool positioned = position is "relative" or "absolute" or "fixed" or "sticky";
        int? z = style.ZIndexOf();
        bool atomicOrBlock = child.Kind != BoxKind.Inline;
        // An anonymous box shares its parent's style object: the parent's effects are the parent's alone.
        bool blends = !child.IsAnonymous && style.BlendOf() != DisplayBlend.Normal;
        bool stacking =
            !child.IsAnonymous
            && (
                (positioned && (z is not null || position is "fixed" or "sticky"))
                || style.OpacityOf() < 1
                || (atomicOrBlock && (style.HasTransform() || style.HasPerspective()))
                || style.HasClipPath()
                || style.HasFilter()
                || style.HasMask()
                || blends
                || style.Keyword(PaintStyles.Isolation) == "isolate"
                || Containment.MayStack(style)
                || child.ContainsLayoutOrPaint()
                || (z is not null && parent.Style.BlockifiesChildren)
            );
        if (!positioned && !stacking)
        {
            CollectLayers(child, context, container, path);
            return;
        }
        var layer = new Layer(child, context, container, stacking, stacking ? z ?? 0 : 0, _layers.Count);
        _layers[child] = layer;
        context.HasBlending |= blends;
        if (stacking && style.Get(PaintStyles.BackdropFilter) is not CssKeyword)
            for (Layer? outer = context; outer is { HasBackdropFilter: false }; outer = outer.Context)
                outer.HasBackdropFilter = true;
        NoteOverBorders(child);
        _context.Step(path.Count);
        layer.Clips = ClipChain(child, context.Box, path);
        List<Layer> list =
            layer.Z < 0 ? context.Negative ??= []
            : layer.Z > 0 ? context.Positive ??= []
            : context.Normal ??= [];
        list.Add(layer);
        CollectLayers(child, stacking ? layer : context, container, path);
    }

    // True when the part, a cell, or a row or row group holding one, has a border of its collapsed table around it.
    private bool NoteOverBorders(LayoutBox part)
    {
        bool isBordered = false;
        if (part.Part == TablePart.Cell)
            isBordered = part.CollapsedBorder is { } halves && halves != default;
        else if (part.Part is TablePart.Row or TablePart.RowGroup)
            foreach (LayoutBox child in part.Children)
                isBordered |= NoteOverBorders(child);
        if (isBordered)
            (_overBorders ??= new(ReferenceEqualityComparer.Instance)).Add(part);
        _context.Step(1);
        return isBordered;
    }

    // The ancestors in path (from the stacking context's box down to the box's parent) whose overflow clips the box:
    // each one its containing block chain passes through (CSS 2.1 §11.1.1). A fixed box in the viewport escapes them all.
    private static LayoutBox[] ClipChain(LayoutBox box, LayoutBox contextBox, List<LayoutBox> path)
    {
        List<LayoutBox>? chain = null;
        LayoutBox current = box;
        LayoutBox? until = current.IsOutOfFlow ? current.ContainingBlock : null;
        if (current.IsOutOfFlow && until is null)
            return [];
        for (int i = path.Count - 1; i >= 0; i--)
        {
            LayoutBox ancestor = path[i];
            if (until is not null)
            {
                if (!ReferenceEquals(ancestor, until))
                {
                    if (ReferenceEquals(ancestor, contextBox))
                        break;
                    continue;
                }
                until = null;
            }
            if (ClipsOverflow(ancestor) || HasClipRect(ancestor))
                (chain ??= []).Add(ancestor);
            if (ReferenceEquals(ancestor, contextBox))
                break;
            if (ancestor.IsOutOfFlow)
            {
                if (ancestor.ContainingBlock is null)
                    break;
                until = ancestor.ContainingBlock;
            }
        }
        if (chain is null)
            return [];
        chain.Reverse();
        return [.. chain];
    }

    // clip works on boxes out of the flow alone (CSS 2.1 §11.1.2).
    private static bool HasClipRect(LayoutBox box) =>
        box is { IsOutOfFlow: true, IsAnonymous: false } && box.Style.ClipRectOf(default) is not null;

    private bool PushClipRect(LayoutBox box)
    {
        if (!HasClipRect(box) || box.Style.ClipRectOf(ReferenceBox(box)) is not { } bounds)
            return false;
        OpenClip(new PushClipItem(box.Element, bounds, default));
        return true;
    }

    private static bool ClipsOverflow(LayoutBox box) =>
        box.IsScrollContainer
        || (
            box.Replaced == ReplacedKind.None
            && box.Kind != BoxKind.Inline
            && !box.IsAnonymous
            && (
                box.Style.Keyword(BoxStyles.OverflowX) == "clip"
                || box.Style.Keyword(BoxStyles.OverflowY) == "clip"
                || box.ContainsPaint()
            )
        );

    private bool IsLayer(LayoutBox box) => _layers.ContainsKey(box);

    // Painting a stacking context or a positioned layer.

    private void PaintLayer(Layer layer)
    {
        int clips = 0;
        foreach (LayoutBox clipper in layer.Clips)
        {
            clips += PushClipRect(clipper) ? 1 : 0;
            clips += PushOverflowClip(clipper) ? 1 : 0;
        }
        LayoutBox box = layer.Box;
        int effects = 0;
        (bool isTransformed, bool isInPicture) = (_isTransformed, _isInPicture);
        int clipBase = _clipBase;
        int outlineBase = _outlines.Count;
        if (layer.IsStackingContext)
        {
            effects = PushEffects(layer);
            _clipBase = _clips.Count;
            if (ReferenceEquals(box, _canvasRoot))
                PaintCanvasBackground(box);
        }
        else
            effects = PushClipRect(box) ? 1 : 0;
        if (box.Kind == BoxKind.Inline)
        {
            if (layer.IsStackingContext)
                PaintLayers(layer.Negative);
            if (layer.Container is not null && box.HoldsFloats)
                PaintFloats(box);
            if (layer.Container is { } container)
                PaintInlineBox(container, box, container.Element);
        }
        else
        {
            if (layer.Box != _layout.Root)
                PaintDecorations(box);
            if (layer.IsStackingContext)
                PaintLayers(layer.Negative);
            PaintFlow(box);
        }
        if (layer.IsStackingContext)
        {
            PaintLayers(layer.Normal);
            PaintLayers(layer.Positive);
            PaintOutlines(outlineBase);
            _clipBase = clipBase;
        }
        Pop(effects);
        Pop(clips);
        (_isTransformed, _isInPicture) = (isTransformed, isInPicture);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PaintLayers(List<Layer>? layers)
    {
        if (layers is null)
            return;
        if (layers.Count > 1 && layers[0].Z != 0)
            layers.Sort(static (a, b) => a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.Order.CompareTo(b.Order));
        foreach (Layer layer in layers)
            PaintLayer(layer);
    }

    // A stacking context's transform, clip-path and opacity, outermost first; how many groups were opened.
    private int PushEffects(Layer layer)
    {
        LayoutBox box = layer.Box;
        ComputedStyle style = box.Style;
        HtmlElement? element = box.Element;
        DisplayRect border = ReferenceBox(box);
        int count = 0;
        if (box.Kind != BoxKind.Inline && style.HasTransform())
        {
            OpenGroup(new PushTransformItem(element, style.TransformOf(border.X, border.Y, border.Width, border.Height)));
            _isTransformed = true;
            count++;
        }
        if (PushClipRect(box))
            count++;
        if (box.ClipPathOf(element, border) is { } clip)
        {
            Take((clip.Shape?.PointCount ?? 0) * (long)BytesPerPoint);
            OpenClip(clip);
            count++;
        }
        float opacity = style.OpacityOf();
        bool isRoot = layer.Context is null && ReferenceEquals(box, _layout.Root);
        if (LayerOf(layer, border, opacity, isRoot) is { } picture)
        {
            _hasLayers = _isInPicture = true;
            OpenGroup(picture);
            count++;
        }
        else if (opacity < 1)
        {
            OpenGroup(new PushOpacityItem(element, opacity));
            count++;
        }
        return count;
    }

    // The picture a stacking context is painted into, or null where it needs none. Nothing lies under the page's own but
    // the canvas.
    private PushLayerItem? LayerOf(Layer layer, DisplayRect border, float opacity, bool isRoot)
    {
        LayoutBox box = layer.Box;
        ComputedStyle style = box.Style;
        IReadOnlyList<DisplayFilter> filters = style.FiltersOf(PaintStyles.Filter);
        IReadOnlyList<DisplayFilter> backdrop = isRoot ? [] : style.FiltersOf(PaintStyles.BackdropFilter);
        DisplayBlend blend = isRoot ? DisplayBlend.Normal : style.BlendOf();
        bool isMasked = style.HasMask() && !style.NamesMaskElement();
        bool holds = !isRoot && layer.HasBlending || opacity < 1 && layer.HasBackdropFilter;
        if (filters.Count == 0 && backdrop.Count == 0 && blend == DisplayBlend.Normal && !isMasked && !holds)
            return null;
        Take(LayoutLimits.BytesPerDisplayItem * (long)(filters.Count + backdrop.Count));
        return new PushLayerItem(box.Element)
        {
            Filters = filters,
            BackdropFilters = backdrop,
            BackdropBounds = border,
            BackdropRadii = backdrop.Count == 0 ? default : style.RadiiOf(border.Width, border.Height),
            Mask = isMasked ? MaskOf(box, border) : [],
            Opacity = opacity,
            Blend = blend,
            IsReadInside = layer.HasBlending || layer.HasBackdropFilter,
        };
    }

    private MaskLayer[] MaskOf(LayoutBox box, DisplayRect border)
    {
        ComputedStyle style = box.Style;
        IReadOnlyList<CssValue> images = style.Layers(PaintStyles.MaskImage);
        IReadOnlyList<CssValue> xs = style.Layers(PaintStyles.MaskPositionX);
        IReadOnlyList<CssValue> ys = style.Layers(PaintStyles.MaskPositionY);
        IReadOnlyList<CssValue> sizes = style.Layers(PaintStyles.MaskSize);
        IReadOnlyList<CssValue> repeats = style.Layers(PaintStyles.MaskRepeat);
        IReadOnlyList<CssValue> origins = style.Layers(PaintStyles.MaskOrigin);
        IReadOnlyList<CssValue> clips = style.Layers(PaintStyles.MaskClip);
        IReadOnlyList<CssValue> composites = style.Layers(PaintStyles.MaskComposite);
        BoxRadii radii = style.RadiiOf(border.Width, border.Height);
        Take(LayoutLimits.BytesPerDisplayItem * (long)images.Count);
        var layers = new MaskLayer[images.Count];
        for (int i = 0; i < layers.Length; i++)
        {
            // A mask without a clip covers what is seen around the box.
            (DisplayRect area, BoxRadii areaRadii) = Pick(clips, i) is CssKeyword { Name: "no-clip" }
                ? (border.Inflate(Viewport.Height, Viewport.Width, Viewport.Height, Viewport.Width), default)
                : ClipBox(Pick(clips, i), border, radii, box.Border, box.Padding);
            var layer = new BackgroundLayer(
                Pick(sizes, i),
                Pick(xs, i),
                Pick(ys, i),
                Pick(repeats, i),
                ClipBox(Pick(origins, i), border, radii, box.Border, box.Padding).Bounds
            );
            DisplayItem? image = images[i] switch
            {
                CssGradient gradient => GradientOf(box.Element, style, gradient, area, areaRadii, layer),
                CssUrl url => BackgroundImageOf(box.Element, style, url, area, areaRadii, layer),
                _ => null,
            };
            if (image is GradientItem { Gradient.Stops.Count: var stops })
                Take((long)stops * BytesPerStop);
            layers[i] = new MaskLayer(image, PaintStyles.CompositeOf(Pick(composites, i)));
        }
        return layers;
    }

    // The border box a clip-path is measured against: an inline box's is the union of its fragments.
    private static DisplayRect ReferenceBox(LayoutBox box)
    {
        if (box.Kind != BoxKind.Inline || box.Fragments is not { Count: > 0 } fragments)
            return new DisplayRect(box.PaintX, box.PaintY, box.Width, box.Height);
        LayoutRect union = fragments[0];
        foreach (LayoutRect fragment in fragments)
            union = union.Union(fragment);
        return DisplayRect.Of(union.Offset(box.PaintX, box.PaintY));
    }

    private void OpenGroup(DisplayItem group)
    {
        Add(group);
        _groups.Add(group);
    }

    private void OpenClip(DisplayItem clip)
    {
        OpenGroup(clip);
        _clips.Add(clip);
    }

    private void Pop(int count)
    {
        for (int i = 0; i < count; i++)
        {
            DisplayItem group = _groups[^1];
            _groups.RemoveAt(_groups.Count - 1);
            if (_clips.Count > 0 && ReferenceEquals(_clips[^1], group))
                _clips.RemoveAt(_clips.Count - 1);
            _items.Add(PopItem.Instance);
        }
    }

    // A box's overflow clip around its content: a scroll group for a scroll container, a clip for overflow: clip on
    // either axis. False when the box clips nothing.
    private bool PushOverflowClip(LayoutBox box)
    {
        if (!ClipsOverflow(box))
            return false;
        BoxRadii radii = box.Style.RadiiOf(box.Width, box.Height);
        BoxEdges border = ClippingBorder(box, radii);
        DisplayRect padding = new DisplayRect(box.PaintX, box.PaintY, box.Width, box.Height).Inflate(
            -border.Top,
            -border.Right,
            -border.Bottom,
            -border.Left
        );
        radii = radii.Shrink(border.Top, border.Right, border.Bottom, border.Left);
        if (box.IsScrollContainer)
        {
            OpenClip(
                new PushScrollItem(
                    box.Element,
                    padding,
                    radii,
                    box.ScrollX,
                    box.ScrollY,
                    Math.Max(box.ScrollWidth, padding.Width),
                    Math.Max(box.ScrollHeight, padding.Height)
                )
                {
                    UsesDarkScheme = box.Style.UsesDarkScheme,
                }
            );
            return true;
        }
        // overflow: clip on one axis leaves the other unclipped.
        const float Far = 1 << 24;
        bool isContained = box.ContainsPaint();
        bool clipX = isContained || box.Style.Keyword(BoxStyles.OverflowX) == "clip";
        bool clipY = isContained || box.Style.Keyword(BoxStyles.OverflowY) == "clip";
        var bounds = new DisplayRect(
            clipX ? padding.X : -Far,
            clipY ? padding.Y : -Far,
            clipX ? padding.Width : 2 * Far,
            clipY ? padding.Height : 2 * Far
        );
        OpenClip(new PushClipItem(box.Element, bounds, clipX && clipY ? radii : default));
        return true;
    }

    // The border an overflow clip leaves out. Chrome counts a collapsed table's borders and a caption among a table's content,
    // which its square clip leaves whole; a rounded one lies inside the border the table's own style asks for.
    private static BoxEdges ClippingBorder(LayoutBox box, BoxRadii radii) =>
        box.Table is not { } grid ? box.Border
        : radii != default ? box.Style.BorderWidths()
        : grid.Collapse || grid.Captions.Count > 0 ? default
        : box.Border;

    // Outlines of the stacking context's boxes, each inside the clips that were open around its box.
    private void PaintOutlines(int start)
    {
        for (int i = start; i < _outlines.Count; i++)
        {
            Outline outline = _outlines[i];
            int opened = 0;
            foreach (DisplayItem clip in outline.Clips)
            {
                Add(
                    clip switch
                    {
                        PushScrollItem scroll => new PushClipItem(scroll.Element, scroll.Viewport, scroll.Radii),
                        _ => clip,
                    }
                );
                opened++;
            }
            Add(outline.Item);
            for (int k = 0; k < opened; k++)
                _items.Add(PopItem.Instance);
        }
        _outlines.RemoveRange(start, _outlines.Count - start);
    }

    // In-flow painting.

    // A box's content in flow: its blocks' backgrounds and borders, then their content, inside its overflow clip.
    private void PaintFlow(LayoutBox box)
    {
        bool clipped = PushOverflowClip(box);
        PaintBlocks(box);
        if (box.HoldsFloats)
            PaintFloats(box);
        PaintContent(box);
        if (clipped)
            Pop(1);
    }

    private void PaintBlocks(LayoutBox box)
    {
        if (box.ChildrenInline || box.HasItems)
            return;
        if (box.Table is { } grid)
        {
            PaintTableBlocks(box, grid);
            return;
        }
        foreach (LayoutBox child in box.Children)
        {
            if (!IsBlockInFlow(child))
                continue;
            PaintBlock(child);
        }
    }

    private bool IsBlockInFlow(LayoutBox box) =>
        box.Kind == BoxKind.Block && box is { IsOutOfFlow: false, IsFloat: false, HidesContent: false } && !IsLayer(box);

    // The floats of a flow, between its blocks' backgrounds and its content (CSS 2.1 appendix E), each like an inline block.
    private void PaintFloats(LayoutBox box)
    {
        if (box.HasItems || box.Replaced != ReplacedKind.None)
            return;
        // A block inside an inline paints its own.
        bool hasLines = box.ChildrenInline || box.Kind == BoxKind.Inline;
        foreach (LayoutBox child in box.Children)
        {
            if (child.IsFloat)
                PaintAtomic(child);
            else if (child.HoldsFloats && (hasLines ? child.Kind == BoxKind.Inline && !IsLayer(child) : IsBlockInFlow(child)))
            {
                bool clipped = child.Kind == BoxKind.Block && PushOverflowClip(child);
                PaintFloats(child);
                if (clipped)
                    Pop(1);
            }
        }
    }

    private void PaintBlock(LayoutBox box)
    {
        PaintDecorations(box);
        bool clipped = PushOverflowClip(box);
        PaintBlocks(box);
        if (clipped)
            Pop(1);
    }

    // Chrome's table layers: the captions, then every row group, every row, and every cell, so a later row's background
    // never covers a cell spanning into it. A row or row group that is a layer paints its own rows and cells.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PaintTableBlocks(LayoutBox table, TableGrid grid)
    {
        foreach (LayoutBox caption in grid.Captions)
            if (!caption.IsOutOfFlow && !IsLayer(caption))
                PaintBlock(caption);
        foreach (TableColumnBox group in grid.ColumnBoxes)
            if (group.Box.Part == TablePart.ColumnGroup)
                PaintColumnBackground(grid, group);
        foreach (TableColumnBox column in grid.ColumnBoxes)
            if (column.Box.Part == TablePart.Column)
                PaintColumnBackground(grid, column);
        foreach (LayoutBox section in grid.Sections)
            if (!IsLayer(section))
                PaintDecorations(section);
        foreach (TableRow row in grid.Rows)
            if (!IsLayer(row.Box) && !IsLayer(row.Section))
                PaintDecorations(row.Box);
        foreach (TableCell cell in grid.Cells)
        {
            TableRow row = grid.Rows[cell.Row];
            if (!IsLayer(cell.Box) && !IsLayer(row.Box) && !IsLayer(row.Section))
                PaintBlock(cell.Box);
        }
        if (table.Style.IsVisible())
            foreach (CollapsedLine line in grid.Lines)
                PaintLine(table, grid, line);
    }

    // A border of a collapsed table, centred on its line of the grid. It stays there when a part of the table moves.
    private void PaintLine(LayoutBox table, TableGrid grid, CollapsedLine line)
    {
        (float[] across, float[] starts, float[] ends) = line.IsHorizontal
            ? (grid.RowLines, grid.ColumnLines, grid.ColumnLines)
            : (grid.ColumnLines, grid.RowTops, grid.RowLines);
        BorderSide side = line.Side;
        BorderSide none = default;
        float edge = across[line.Line] - side.Width / 2;
        // The lines of the columns fall in a table from right to left, whose rows begin at their right end.
        bool isReversed = line.IsHorizontal && table.Flow.IsRightToLeft;
        float start = isReversed ? ends[line.To] - line.End : starts[line.From] - line.Start;
        float length = (isReversed ? starts[line.From] + line.Start : ends[line.To] + line.End) - start;
        if (length <= 0)
            return;
        Add(
            line.IsHorizontal
                ? new BorderItem(
                    table.Element,
                    new DisplayRect(table.PaintX + start, table.PaintY + edge, length, side.Width),
                    default,
                    side,
                    none,
                    none,
                    none
                )
                : new BorderItem(
                    table.Element,
                    new DisplayRect(table.PaintX + edge, table.PaintY + start, side.Width, length),
                    default,
                    none,
                    none,
                    none,
                    side
                )
        );
    }

    private void PaintContent(LayoutBox box)
    {
        int from = _items.Count;
        PaintInside(box);
        CloseTextClip(box, from);
    }

    private void PaintInside(LayoutBox box)
    {
        if (box.Replaced != ReplacedKind.None)
        {
            PaintReplaced(box);
            return;
        }
        if (box.Marker is { } marker && !IsLayer(marker))
            PaintAtomic(marker);
        if (box.ChildrenInline)
            PaintInline(box);
        else
            foreach (LayoutBox child in box.Children)
            {
                if (!IsBlockInFlow(child))
                    continue;
                if (box.HasItems)
                {
                    PaintAtomic(child);
                    continue;
                }
                bool clipped = PushOverflowClip(child);
                PaintContent(child);
                if (clipped)
                    Pop(1);
            }
    }

    // An inline block, replaced element, flex or grid item, or block inside an inline: painted as if it made a stacking
    // context, its positioned descendants left to theirs.
    private void PaintAtomic(LayoutBox box)
    {
        if (IsLayer(box))
            return;
        PaintDecorations(box);
        PaintFlow(box);
    }

    // Backgrounds, borders and shadows.

    private void PaintDecorations(LayoutBox box)
    {
        if (box.IsColumnFlow)
            PaintColumnRules(box);
        if (box.Slices is null)
            PaintDecorations(box, new DisplayRect(box.PaintX, box.PaintY, box.Width, box.Height));
        else
            PaintSlices(box, box.Slices);
    }

    // A box that goes on in another column: in each one the whole of it is painted, and its part there shows.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PaintSlices(LayoutBox box, List<ColumnSlice> slices)
    {
        _context.Step(slices.Count);
        foreach (ColumnSlice slice in slices)
        {
            LayoutRect shown = slice.Shown;
            var clip = new DisplayRect(box.PaintX + shown.X, box.PaintY + shown.Y, shown.Width, shown.Height);
            OpenClip(new PushClipItem(box.Element, clip, default));
            PaintDecorations(box, new DisplayRect(clip.X, box.PaintY + slice.WholeTop, slice.Whole.Width, slice.Whole.Height));
            Pop(1);
        }
    }

    // CSS Multi-column 1 §4: a line in the middle of each gap between two columns that have something in them.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PaintColumnRules(LayoutBox flow)
    {
        ComputedStyle style = flow.Style;
        BorderSide rule = style.ColumnRule();
        if (!rule.IsVisible || !style.IsVisible())
            return;
        (int count, float width, float gap) = flow.FlowColumns;
        _context.Step(count);
        for (int i = 1; i < count; i++)
        {
            float along = i * (width + gap) - gap / 2;
            float middle = flow.PaintX + (flow.Flow.IsRightToLeft ? flow.Width - along : along);
            var none = new BorderSide(0, BorderLineStyle.None, default);
            var rect = new DisplayRect(middle - rule.Width / 2, flow.PaintY, rule.Width, flow.Height);
            Add(new BorderItem(null, rect, default, none, none, none, rule));
        }
    }

    private void PaintDecorations(LayoutBox box, DisplayRect rect)
    {
        ComputedStyle style = box.Style;
        if (IsFar(rect) && IsPlain(style))
            return;
        // As in Chrome, what of a table is in no cell and no caption is the table's, not a row's.
        if (
            (box.Element ?? box.HitElement) is { } element
            && style.TakesPointer()
            && box.Part is not (TablePart.Row or TablePart.RowGroup or TablePart.Column or TablePart.ColumnGroup)
        )
        {
            AddHit(new HitRegion(_items.Count, rect, style.RadiiOf(rect.Width, rect.Height), element));
            foreach (LayoutRect part in box.AnnotationParts.Skip(1))
                AddHit(new HitRegion(_items.Count, new DisplayRect(part.X, part.Y, part.Width, part.Height), default, element));
        }
        // A shape may take the pointer where the svg itself lets it through.
        if (box is { Replaced: ReplacedKind.Svg, Element: { } svg })
        {
            var content = new DisplayRect(rect.X + box.ContentLeft, rect.Y + box.ContentTop, box.ContentWidth, box.ContentHeight);
            AddHit(new HitRegion(_items.Count, content, default, svg, () => _layout.DrawingOf(box)));
        }
        if (!style.IsVisible() || box.IsAnonymous || box.Replaced == ReplacedKind.MarkerSymbol)
            return;
        // A fieldset's start at the middle of a taller legend; a table's are its grid's, without the captions.
        if (box.DecorationShift > 0)
            rect = new DisplayRect(rect.X, rect.Y + box.DecorationShift, rect.Width, rect.Height - box.DecorationShift);
        if (box.Table is not null)
            rect = new DisplayRect(rect.X + box.GridArea.X, rect.Y + box.GridArea.Y, box.GridArea.Width, box.GridArea.Height);
        BoxRadii radii = style.RadiiOf(rect.Width, rect.Height);
        int first = _items.Count;
        bool isOverBorders = box.Part == TablePart.Cell && _overBorders?.Contains(box) == true;
        if (isOverBorders)
            OpenClip(new PushClipItem(box.Element, InsideBorders(box), default));
        PaintBox(
            box.Element,
            style,
            rect,
            radii,
            box.Border,
            box.Padding,
            true,
            true,
            !ReferenceEquals(box, _canvasSource)
                && box.Replaced is not (ReplacedKind.CheckBox or ReplacedKind.Radio)
                && !(box.Replaced == ReplacedKind.Range && style.Keyword(BoxStyles.Appearance) != "none"),
            box
        );
        if (isOverBorders)
        {
            Pop(1);
            if (_items.Count == first + 2)
                _items.RemoveRange(first, 2);
        }
        if (box.Legend is { } legend && _items.Count > first && _items[^1] is BorderItem border)
            CutBorder(border, new DisplayRect(legend.PaintX, legend.PaintY, legend.Width, legend.Height));
        AddOutline(box.Element, style, rect, radii);
    }

    private static DisplayRect InsideBorders(LayoutBox cell) =>
        new DisplayRect(cell.PaintX, cell.PaintY, cell.Width, cell.Height).Inflate(
            -cell.Border.Top,
            -cell.Border.Right,
            -cell.Border.Bottom,
            -cell.Border.Left
        );

    // A row's or a row group's background shows in its cells alone: in the whole of a cell spanning more rows, and not between
    // cells (CSS 2.1 §17.5.1). Cells that make one rectangle are painted as one. In a cell painted over the table's collapsed
    // borders it stays inside them.
    private void PaintPartBackground(LayoutBox part, DisplayRect rect)
    {
        if (HasBackground(part.Style))
            PaintInCells(
                part,
                rect,
                (part.Part == TablePart.Row ? [part] : part.Children)
                    .Where(row => row.Part == TablePart.Row)
                    .SelectMany(row => row.Children)
                    .Where(cell => cell.Part == TablePart.Cell)
            );
    }

    // So does a column's or a column group's, in the cells that start in it.
    private void PaintColumnBackground(TableGrid grid, TableColumnBox column)
    {
        LayoutBox box = column.Box;
        if (HasBackground(box.Style))
            PaintInCells(
                box,
                new DisplayRect(box.PaintX, box.PaintY, box.Width, box.Height),
                grid.Cells.Where(cell => cell.Column >= column.First && cell.Column < column.Last).Select(cell => cell.Box),
                grid.Cells.Count
            );
    }

    private static bool HasBackground(ComputedStyle style) =>
        !style.Color(PaintStyles.BackgroundColor).IsTransparent
        || !style.Layers(PaintStyles.BackgroundImage).All(image => image is CssKeyword);

    private void PaintInCells(LayoutBox part, DisplayRect rect, IEnumerable<LayoutBox> cells, int steps = 0)
    {
        ComputedStyle style = part.Style;
        DisplayRect block = default;
        DisplayRect line = default;
        _context.Step(steps);
        foreach (LayoutBox cell in cells)
        {
            _context.Step(1);
            if (!cell.Style.IsVisible())
                continue;
            DisplayRect area =
                _overBorders?.Contains(cell) == true
                    ? InsideBorders(cell)
                    : new DisplayRect(cell.PaintX, cell.PaintY, cell.Width, cell.Height);
            if (!line.IsEmpty && line.Right == area.X && line.Y == area.Y && line.Height == area.Height)
                line = line with { Width = line.Width + area.Width };
            else if (!line.IsEmpty && area.Right == line.X && line.Y == area.Y && line.Height == area.Height)
                line = line with { X = area.X, Width = line.Width + area.Width };
            else
            {
                Close(line);
                line = area;
            }
        }
        Close(line);
        Paint(block);

        void Close(DisplayRect line)
        {
            if (!block.IsEmpty && block.X == line.X && block.Width == line.Width && block.Bottom == line.Y)
                block = block with { Height = block.Height + line.Height };
            else if (!line.IsEmpty)
            {
                Paint(block);
                block = line;
            }
        }

        void Paint(DisplayRect area)
        {
            if (!area.IsEmpty)
                PaintBackground(part.Element, style, rect, default, default, default, (area, rect));
        }
    }

    // A fieldset's border is not drawn behind its legend (HTML §15.3.13): it is painted beside and below it.
    private void CutBorder(BorderItem border, DisplayRect legend)
    {
        DisplayRect whole = border.Bounds;
        _items.RemoveAt(_items.Count - 1);
        Part(whole.X, whole.Y, legend.X, whole.Bottom);
        Part(legend.Right, whole.Y, whole.Right, whole.Bottom);
        Part(Math.Max(legend.X, whole.X), legend.Bottom, Math.Min(legend.Right, whole.Right), whole.Bottom);

        void Part(float left, float top, float right, float bottom)
        {
            if (right <= left || bottom <= top)
                return;
            Add(new PushClipItem(border.Element, new DisplayRect(left, top, right - left, bottom - top), default));
            Add(border);
            _items.Add(PopItem.Instance);
        }
    }

    // Shadows, background and border of a border box; an inline box's fragment, which has no box, leaves out the left (start) or
    // right (end) side it does not hold.
    private void PaintBox(
        HtmlElement? element,
        ComputedStyle style,
        DisplayRect rect,
        BoxRadii radii,
        BoxEdges border,
        BoxEdges padding,
        bool start,
        bool end,
        bool background = true,
        LayoutBox? box = null,
        JoinedBox? joined = null
    )
    {
        if (!start)
            (border, padding, radii) = (
                border with
                {
                    Left = 0,
                },
                padding with
                {
                    Left = 0,
                },
                radii with
                {
                    TopLeft = default,
                    BottomLeft = default,
                }
            );
        if (!end)
            (border, padding, radii) = (
                border with
                {
                    Right = 0,
                },
                padding with
                {
                    Right = 0,
                },
                radii with
                {
                    TopRight = default,
                    BottomRight = default,
                }
            );
        var paddingBox = rect.Inflate(-border.Top, -border.Right, -border.Bottom, -border.Left);
        BoxRadii paddingRadii = radii.Shrink(border.Top, border.Right, border.Bottom, border.Left);
        IReadOnlyList<CssValue> shadows = style.Get(PaintStyles.BoxShadow) is CssValueList list ? list.Items : [];
        _context.Step(1 + shadows.Count);
        for (int i = shadows.Count - 1; i >= 0; i--)
            if (shadows[i] is CssShadow { Inset: false } shadow)
                AddShadow(element, style, shadow, rect, radii, background && style.Color(PaintStyles.BackgroundColor).A >= 1);
        bool isControl = box is not null && HasControlFrame(box);
        if (isControl)
            PaintControlFrame(element!, style, rect, isButton: box!.IsButton || box.Replaced == ReplacedKind.Color);
        else if (box is { Part: TablePart.Row or TablePart.RowGroup })
            PaintPartBackground(box, rect);
        else if (background)
            PaintBackground(element, style, rect, radii, border, padding, null, joined);
        for (int i = shadows.Count - 1; i >= 0; i--)
            if (shadows[i] is CssShadow { Inset: true } shadow)
                AddShadow(element, style, shadow, paddingBox, paddingRadii, false);
        // A collapsed table paints its borders and its cells' (PaintLine).
        if (isControl || box?.CollapsedBorder is not null || PaintBorderImage(element, style, rect, border))
            return;
        BorderSide top = style.Side(0, border.Top);
        BorderSide right = style.Side(1, border.Right);
        BorderSide bottom = style.Side(2, border.Bottom);
        BorderSide left = style.Side(3, border.Left);
        if (top.IsVisible || right.IsVisible || bottom.IsVisible || left.IsVisible)
            Add(new BorderItem(element, rect, radii, top, right, bottom, left));
    }

    // Whether the user agent draws the control's border and background, in place of the ones its sheet gives it. In Chrome a
    // shadow ends that for a text field and a drop-down list, not for a button.
    private static bool HasControlFrame(LayoutBox box) =>
        box.Style.KeepsControlFrame
        && (
            box.IsButton
            || box.Replaced == ReplacedKind.Color
            || (
                box.Replaced is ReplacedKind.TextField or ReplacedKind.TextArea or ReplacedKind.Select
                && box.Style.Get(PaintStyles.BoxShadow) is not CssValueList
            )
        );

    // Chromium's frame for a field or a button, in the colours of its light and dark themes: a line of whole device pixels
    // whose middle has a radius of 2 px.
    private void PaintControlFrame(HtmlElement element, ComputedStyle style, DisplayRect rect, bool isButton)
    {
        static DisplayColor Grey(float level, float alpha = 1) => new(level / 255, level / 255, level / 255, alpha);
        (DisplayColor fill, DisplayColor line) = (style.UsesDarkScheme, isButton, FormStates.IsDisabled(element)) switch
        {
            (false, false, false) => (Grey(255), Grey(118)),
            (false, false, true) => (Grey(245, 0.678f), Grey(118, 0.3f)),
            (false, true, false) => (Grey(239), Grey(118)),
            (false, true, true) => (Grey(216, 0.44f), Grey(118, 0.3f)),
            (true, false, false) => (Grey(59), Grey(133)),
            (true, false, true) => (Grey(59), Grey(98)),
            (true, true, false) => (Grey(107), Grey(107)),
            (true, true, true) => (Grey(54), Grey(54)),
        };
        double ratio = style.Lengths.DevicePixelRatio;
        var side = new BorderSide((float)(Math.Max(1, Math.Floor(ratio)) / ratio), BorderLineStyle.Solid, line);
        float radius = Math.Min(2 + side.Width / 2, Math.Min(rect.Width, rect.Height) / 2);
        var corner = new CornerRadius(radius, radius);
        var radii = new BoxRadii(corner, corner, corner, corner);
        Add(new FillItem(element, rect, radii, fill));
        Add(new BorderItem(element, rect, radii, side, side, side, side));
    }

    private void AddShadow(
        HtmlElement? element,
        ComputedStyle style,
        CssShadow shadow,
        DisplayRect rect,
        BoxRadii radii,
        bool isBoxOpaque
    )
    {
        DisplayColor color = DisplayColor.Of(style.ResolveColor(shadow.Color));
        if (color.IsTransparent)
            return;
        Add(
            new BoxShadowItem(
                element,
                rect,
                radii,
                (float)shadow.OffsetX.Resolve(style.Lengths, 0),
                (float)shadow.OffsetY.Resolve(style.Lengths, 0),
                (float)shadow.Blur.Resolve(style.Lengths, 0),
                (float)shadow.Spread.Resolve(style.Lengths, 0),
                color,
                shadow.Inset
            )
            {
                IsBoxOpaque = isBoxOpaque,
            }
        );
    }

    private void AddOutline(HtmlElement? element, ComputedStyle style, DisplayRect rect, BoxRadii radii)
    {
        BorderLineStyle line = PaintStyles.LineStyle(style.Keyword(PaintStyles.OutlineStyle));
        float width = style.LineWidth(PaintStyles.OutlineWidth);
        if (line == BorderLineStyle.None || width <= 0)
            return;
        DisplayColor color = style.Color(PaintStyles.OutlineColor);
        if (color.IsTransparent)
            return;
        // Chrome draws the UA sheet's near-black focus ring white in a dark scheme.
        if (
            style.UsesDarkScheme
            && style.Keyword(PaintStyles.OutlineStyle) == "auto"
            && color == new DisplayColor(16 / 255f, 16 / 255f, 16 / 255f, 1)
        )
            color = new DisplayColor(1, 1, 1, 1);
        float grow = width + style.Length(PaintStyles.OutlineOffset, 0);
        var side = new BorderSide(width, line, color);
        var item = new BorderItem(element, rect.Inflate(grow, grow, grow, grow), radii.Grow(grow), side, side, side, side)
        {
            IsOutline = true,
        };
        DisplayItem[] clips = _clips[_clipBase..].ToArray();
        Take(LayoutLimits.BytesPerDisplayItem + (long)clips.Length * nint.Size);
        _outlines.Add(new Outline(item, clips));
    }

    // The background colour under the image layers, bottom layer last (CSS Backgrounds 3 §2.11). Another area than the box's
    // own takes the whole of it, positioned against `origin`: the canvas against the root's box, a cell against its row's.
    // The box that the lines of an inline box are the parts of.
    private readonly record struct JoinedBox(DisplayRect Rect, BoxEdges Border, BoxEdges Padding);

    private void PaintBackground(
        HtmlElement? element,
        ComputedStyle style,
        DisplayRect rect,
        BoxRadii radii,
        BoxEdges border,
        BoxEdges padding,
        (DisplayRect Area, DisplayRect Origin)? other,
        JoinedBox? joined = null
    )
    {
        IReadOnlyList<CssValue> images = style.Layers(PaintStyles.BackgroundImage);
        IReadOnlyList<CssValue> clips = style.Layers(PaintStyles.BackgroundClip);
        DisplayColor color = style.Color(PaintStyles.BackgroundColor);
        if (!color.IsTransparent)
        {
            bool shows =
                other is null && PaintStyles.IsTextClip(Pick(clips, images.Count - 1)) && OpenTextClip(element, style, rect);
            (DisplayRect area, BoxRadii areaRadii) = other is { } c
                ? (c.Area, default)
                : ClipBox(Pick(clips, images.Count - 1), rect, radii, border, padding);
            Add(new FillItem(element, area, areaRadii, color));
            if (shows)
                _items.Add(PopItem.Instance);
        }
        IReadOnlyList<CssValue> origins = style.Layers(PaintStyles.BackgroundOrigin);
        IReadOnlyList<CssValue> sizes = style.Layers(PaintStyles.BackgroundSize);
        IReadOnlyList<CssValue> xs = style.Layers(PaintStyles.BackgroundPositionX);
        IReadOnlyList<CssValue> ys = style.Layers(PaintStyles.BackgroundPositionY);
        IReadOnlyList<CssValue> repeats = style.Layers(PaintStyles.BackgroundRepeat);
        IReadOnlyList<CssValue> attachments = style.Layers(PaintStyles.BackgroundAttachment);
        _context.Step(images.Count);
        for (int i = images.Count - 1; i >= 0; i--)
        {
            if (images[i] is CssKeyword)
                continue;
            bool shows = other is null && PaintStyles.IsTextClip(Pick(clips, i)) && OpenTextClip(element, style, rect);
            (DisplayRect area, BoxRadii areaRadii) = other is { } c
                ? (c.Area, default)
                : ClipBox(Pick(clips, i), rect, radii, border, padding);
            DisplayRect positioning =
                !_isTransformed && Pick(attachments, i) is CssKeyword { Name: "fixed" }
                    ? Viewport
                    : other?.Origin
                        ?? (
                            joined is { } all
                                ? ClipBox(Pick(origins, i), all.Rect, default, all.Border, all.Padding).Bounds
                                : ClipBox(Pick(origins, i), rect, radii, border, padding).Bounds
                        );
            var layer = new BackgroundLayer(Pick(sizes, i), Pick(xs, i), Pick(ys, i), Pick(repeats, i), positioning);
            if (images[i] is CssGradient gradient)
                AddGradient(element, style, gradient, area, areaRadii, layer);
            else if (images[i] is CssUrl url)
                AddBackgroundImage(element, style, url, area, areaRadii, layer);
            if (shows)
                _items.Add(PopItem.Instance);
        }
    }

    // A layer clipped to the text shows through what the box's content paints, which is known once that is done.
    private bool OpenTextClip(HtmlElement? element, ComputedStyle style, DisplayRect area)
    {
        if (!_textClips.TryGetValue((element, style), out List<DisplayItem>? shapes))
            _textClips[(element, style)] = shapes = [];
        Add(new PushTextClipItem(element, area, shapes));
        return true;
    }

    // As in Chrome, the text of descendants painted apart, such as positioned ones, lets nothing through.
    private void CloseTextClip(LayoutBox box, int from)
    {
        if (_textClips.Count == 0 || !_textClips.Remove((box.Element, box.Style), out List<DisplayItem>? shapes))
            return;
        _context.Step(_items.Count - from);
        bool isTurned = false;
        for (int i = from; i < _items.Count; i++)
        {
            if (_items[i] is PushTransformItem { Transform: var turn } && turn == TurnedText.Matrix)
                isTurned = true;
            else if (isTurned && _items[i] is PopItem)
                isTurned = false;
            else if (_items[i] is not (TextRunItem or DecorationItem))
                continue;
            Take(nint.Size);
            shapes.Add(_items[i]);
        }
    }

    private static CssValue Pick(IReadOnlyList<CssValue> values, int index) => values[Math.Max(0, index) % values.Count];

    private static (DisplayRect Bounds, BoxRadii Radii) ClipBox(
        CssValue box,
        DisplayRect rect,
        BoxRadii radii,
        BoxEdges border,
        BoxEdges padding
    )
    {
        string name = box is CssKeyword keyword ? keyword.Name : "border-box";
        if (name == "border-box")
            return (rect, radii);
        DisplayRect inner = rect.Inflate(-border.Top, -border.Right, -border.Bottom, -border.Left);
        BoxRadii innerRadii = radii.Shrink(border.Top, border.Right, border.Bottom, border.Left);
        if (name == "padding-box")
            return (inner, innerRadii);
        return (
            inner.Inflate(-padding.Top, -padding.Right, -padding.Bottom, -padding.Left),
            innerRadii.Shrink(padding.Top, padding.Right, padding.Bottom, padding.Left)
        );
    }

    // How one background layer's image is sized, placed and repeated against its positioning area.
    private readonly record struct BackgroundLayer(
        CssValue Size,
        CssValue X,
        CssValue Y,
        CssValue Repeat,
        DisplayRect Positioning
    );

    // A layer's first image, and how it repeats from there.
    private readonly record struct BackgroundTiles(DisplayRect First, bool RepeatX, bool RepeatY, float SpacingX, float SpacingY);

    // A gradient has no natural size, so auto, contain and cover fill the positioning area.
    private void AddGradient(
        HtmlElement? element,
        ComputedStyle style,
        CssGradient gradient,
        DisplayRect area,
        BoxRadii radii,
        BackgroundLayer layer
    )
    {
        if (GradientOf(element, style, gradient, area, radii, layer) is { } item)
            Add(item, (long)item.Gradient.Stops.Count * BytesPerStop);
    }

    private GradientItem? GradientOf(
        HtmlElement? element,
        ComputedStyle style,
        CssGradient gradient,
        DisplayRect area,
        BoxRadii radii,
        BackgroundLayer layer
    )
    {
        _context.Step(gradient.Stops.Count);
        if (
            Tiles(style, layer, null) is not { } tiles
            || GradientResolver.Resolve(gradient, style, tiles.First.Width, tiles.First.Height) is not { } resolved
        )
            return null;
        return new GradientItem(element, area, radii, tiles.First, resolved)
        {
            RepeatX = tiles.RepeatX,
            RepeatY = tiles.RepeatY,
            SpacingX = tiles.SpacingX,
            SpacingY = tiles.SpacingY,
        };
    }

    // Until the image's natural size is known nothing is painted, as Chrome does.
    private void AddBackgroundImage(
        HtmlElement? element,
        ComputedStyle style,
        CssUrl url,
        DisplayRect area,
        BoxRadii radii,
        BackgroundLayer layer
    )
    {
        if (BackgroundImageOf(element, style, url, area, radii, layer) is { } item)
            Add(item);
    }

    private ImageItem? BackgroundImageOf(
        HtmlElement? element,
        ComputedStyle style,
        CssUrl url,
        DisplayRect area,
        BoxRadii radii,
        BackgroundLayer layer
    )
    {
        if (
            area.IsEmpty
            || _context.BackgroundSizes?.Invoke(url, element ?? _layout.Root?.Element) is not { Width: > 0, Height: > 0 } natural
            || Tiles(style, layer, natural.Of(url)) is not { } tiles
        )
            return null;
        return new ImageItem(element, url.Address, tiles.First, area, style.Interpolation())
        {
            IsBackground = true,
            Sheet = url.Sheet,
            ClipRadii = radii,
            RepeatX = tiles.RepeatX,
            RepeatY = tiles.RepeatY,
            SpacingX = tiles.SpacingX,
            SpacingY = tiles.SpacingY,
        };
    }

    // CSS Backgrounds 3 §3.6-3.9; null for a layer that shows nothing. As in Chrome, images fill, or repeat over, the device
    // pixels the positioning area covers, and their sizes are cut to 1/64 of a device pixel.
    // An image without a src may show one of its srcset: the page then knows its size, and which it is by the element.
    private string? ImageNameOf(HtmlElement image) =>
        image.GetAttributeValue(ReplacedLayout.SourceAttribute(image)) is { Length: > 0 } source ? source
        : _context.ImageSizes?.Invoke(image) is not null ? "srcset"
        : null;

    private static BackgroundTiles? Tiles(ComputedStyle style, BackgroundLayer layer, ImageSize? natural)
    {
        double ratio = style.Lengths.DevicePixelRatio;
        DisplayRect area = layer.Positioning;
        DisplayRect whole = OnDevicePixels(area, (float)ratio);
        float width = natural?.Width ?? whole.Width;
        float height = natural?.Height ?? whole.Height;
        bool autoWidth = false;
        bool autoHeight = false;
        // A picture smaller than the area takes its percentage of the area's exact size.
        float Length(CssNumeric size, float exact, float covered) =>
            natural is not null && (float)size.Resolve(style.Lengths, exact) is var length && length < exact
                ? length
                : (float)size.Resolve(style.Lengths, covered);
        if (layer.Size is CssValueList { Items: [var w, var h] })
        {
            float? sw = w is CssNumeric nw ? Length(nw, area.Width, whole.Width) : null;
            float? sh = h is CssNumeric nh ? Length(nh, area.Height, whole.Height) : null;
            (autoWidth, autoHeight) = (sw is null, sh is null);
            if (natural is { } size)
                (width, height) = (
                    sw ?? (sh is { } givenHeight ? givenHeight * size.Width / size.Height : size.Width),
                    sh ?? (sw is { } givenWidth ? givenWidth * size.Height / size.Width : size.Height)
                );
            else
                (width, height) = (sw ?? width, sh ?? height);
        }
        else if (natural is { } size && layer.Size is CssKeyword { Name: "contain" or "cover" } fit)
        {
            float x = whole.Width / size.Width;
            float y = whole.Height / size.Height;
            bool covers = fit.Name == "cover";
            bool fillsWidth = covers ? x >= y : x <= y;
            float other = fillsWidth ? size.Height * x : size.Width * y;
            // Chrome rounds the side that contain leaves room beside.
            if (!covers)
                other = (float)(Math.Max(1, Math.Floor(other * ratio + 0.5)) / ratio);
            (width, height) = fillsWidth ? (whole.Width, other) : (other, whole.Height);
        }
        else
            (autoWidth, autoHeight) = (true, true);
        (string repeatX, string repeatY) = layer.Repeat is CssValueList { Items: [CssKeyword rx, CssKeyword ry] }
            ? (rx.Name, ry.Name)
            : ("repeat", "repeat");
        if (!(width > 0) || !(height > 0) || !float.IsFinite(width) || !float.IsFinite(height))
            return null;
        (width, height) = (BoxStyles.Snap(width, ratio), BoxStyles.Snap(height, ratio));
        // Rounding one axis keeps the image's ratio through the other when that one is auto.
        float beforeX = width;
        float beforeY = height;
        if (repeatX == "round")
            width = Rounded(whole.Width, width, ratio);
        if (repeatY == "round")
            height = Rounded(whole.Height, height, ratio);
        if (natural is not null && repeatX == "round" && repeatY != "round" && autoHeight)
            height = BoxStyles.Snap(beforeY * width / beforeX, ratio);
        if (natural is not null && repeatY == "round" && repeatX != "round" && autoWidth)
            width = BoxStyles.Snap(beforeX * height / beforeY, ratio);
        if (!(width > 0) || !(height > 0))
            return null;
        (float left, float spacingX, bool tileX) = Axis(
            repeatX,
            layer.X,
            style,
            (area.X, area.Width),
            (whole.X, whole.Width),
            width
        );
        (float top, float spacingY, bool tileY) = Axis(
            repeatY,
            layer.Y,
            style,
            (area.Y, area.Height),
            (whole.Y, whole.Height),
            height
        );
        return new BackgroundTiles(new DisplayRect(left, top, width, height), tileX, tileY, spacingX, spacingY);
    }

    // The device pixels a rectangle covers, by the rule a host paints boxes with: an edge goes to the nearest one, a half
    // up, and so does what sums of fractions leave a hair below a half; what would round away covers one pixel, unless it is
    // no larger than 1/16 of one.
    private static DisplayRect OnDevicePixels(DisplayRect rect, float ratio)
    {
        float Pixel(float edge) => MathF.Floor(edge * ratio + 0.5f + 1 / 128f);
        float Size(float start, float end) =>
            Pixel(end) - Pixel(start) is var pixels && pixels == 0 && (end - start) * ratio > 1 / 16f ? 1 : pixels;
        return new DisplayRect(
            Pixel(rect.X) / ratio,
            Pixel(rect.Y) / ratio,
            Size(rect.X, rect.Right) / ratio,
            Size(rect.Y, rect.Bottom) / ratio
        );
    }

    private static float Rounded(float extent, float tile, double ratio) =>
        BoxStyles.Snap(extent / Math.Max(1, MathF.Floor(extent / tile + 0.5f)), ratio);

    // Images that repeat are placed on the device pixels of the area, so that those which fill it exactly meet both of its
    // edges. A single one has its exact place, which the host moves to a device pixel.
    private static (float Start, float Spacing, bool Repeats) Axis(
        string repeat,
        CssValue position,
        ComputedStyle style,
        (float Start, float Extent) area,
        (float Start, float Extent) whole,
        float tile
    )
    {
        if (repeat == "space")
        {
            int count = (int)MathF.Floor(whole.Extent / tile + 0.001f);
            if (count > 1)
                return (whole.Start, Math.Max(0, (whole.Extent - count * tile) / (count - 1)), true);
        }
        bool repeats = repeat is "repeat" or "round";
        (float start, float extent) = repeats ? whole : area;
        float offset = position is CssNumeric numeric ? (float)numeric.Resolve(style.Lengths, extent - tile) : 0;
        return (start + offset, 0, repeats);
    }

    private DisplayRect Viewport => _layout.PagedArea ?? new(0, 0, _layout.ViewportWidth, _layout.ViewportHeight);

    // The canvas: the Canvas system colour, then the root's background, or the body's when the root's is transparent
    // with no image (CSS Backgrounds 3 §2.11.2), over the whole viewport, its images positioned against the root's box;
    // then the root's border and outline.
    private void PaintCanvas(LayoutBox root)
    {
        DisplayRect viewport = Viewport;
        ComputedStyle style = root.Style;
        if (root.Element is { } element && style.TakesPointer())
            AddHit(new HitRegion(0, viewport, default, element));
        CssColor canvas = (style.UsesDarkScheme ? CssSystemColor.ByName["canvas"].Dark : CssSystemColor.ByName["canvas"].Light);
        Add(new FillItem(null, viewport, default, DisplayColor.Of(canvas)));
    }

    private void PaintCanvasBackground(LayoutBox root)
    {
        DisplayRect viewport = Viewport;
        ComputedStyle style = root.Style;
        if (!style.IsVisible())
            return;
        LayoutBox source = root;
        if (!style.HasBackground() && root.Element?.LocalName == "html")
            foreach (LayoutBox child in root.Children)
                if (child.Element is { LocalName: "body" })
                {
                    _canvasSource = source = child;
                    break;
                }
        var rect = new DisplayRect(root.PaintX, root.PaintY, root.Width, root.Height);
        PaintBackground(source.Element, source.Style, rect, default, default, default, (viewport, rect));
        BoxRadii radii = style.RadiiOf(rect.Width, rect.Height);
        BorderSide top = style.Side(0, root.Border.Top);
        BorderSide right = style.Side(1, root.Border.Right);
        BorderSide bottom = style.Side(2, root.Border.Bottom);
        BorderSide left = style.Side(3, root.Border.Left);
        if (top.IsVisible || right.IsVisible || bottom.IsVisible || left.IsVisible)
            Add(new BorderItem(root.Element, rect, radii, top, right, bottom, left));
        AddOutline(root.Element, style, rect, radii);
    }

    // Inline content.

    private void PaintInline(LayoutBox container)
    {
        PaintInlineChildren(container, container.Children, container.Element);
        if (container.Lines is not { } lines || !container.Style.IsVisible())
            return;
        foreach (LineBox line in lines)
        {
            if (line.EllipsisAt < 0)
                continue;
            // Behind an inline-block the ellipsis has that box's colour, as in Chrome.
            ComputedStyle style =
                line.Fragments.Find(f => f.Kind == LineFragmentKind.Atomic && f.End == line.EllipsisAt).Box?.Style
                ?? container.Style;
            if (!style.IsVisible())
                continue;
            FontInfo font = _context.FontOf(container.Style);
            if (line.IsVertical)
            {
                PaintTurnedEllipsis(container, line, font, style);
                continue;
            }
            float advance = _context.AdvanceOf(font, "\u2026");
            AddRun(
                new TextRunItem(
                    container.Element,
                    "\u2026",
                    font.Handle,
                    container.PaintX + line.EllipsisX,
                    container.PaintY + line.Baseline,
                    [advance],
                    style.TextColor()
                )
                {
                    Shadows = style.TextShadows(),
                }
            );
        }
    }

    // It lies on the line, unless all letters stand upright.
    private void PaintTurnedEllipsis(LayoutBox container, LineBox line, FontInfo font, ComputedStyle style)
    {
        string orientation = container.Style.Keyword(FlowProperties.TextOrientation);
        TextRunContext? context = orientation == "upright" ? TextRunContext.Upright : null;
        Span<float> carets = stackalloc float[2];
        _context.Measurer.MeasureRun(font.Handle, "\u2026", context, carets, out _);
        // The line's baseline goes through the middle of the letters, and the run's is the one they have on a horizontal line.
        float letters = font.Ascent + font.Descent;
        float above = orientation == "sideways" ? 0 : font.Ascent - FontInfo.Rounded(letters / 2, font.DevicePixelRatio);
        OpenGroup(new PushTransformItem(container.Element, TurnedText.Matrix));
        AddRun(
            new TextRunItem(
                container.Element,
                "\u2026",
                font.Handle,
                container.PaintY + line.EllipsisX,
                above - container.PaintX - line.Baseline,
                [carets[1]],
                style.TextColor()
            )
            {
                Shadows = TurnedText.FromPage(style.TextShadows()),
                Context = context,
            }
        );
        Pop(1);
    }

    private void PaintInlineChildren(LayoutBox container, List<LayoutBox> children, HtmlElement? element)
    {
        foreach (LayoutBox child in children)
        {
            if (child.IsOutOfFlow || child.IsFloat || IsLayer(child))
                continue;
            switch (child.Kind)
            {
                case BoxKind.Text:
                    PaintText(container, child, element);
                    break;
                case BoxKind.Inline:
                    PaintInlineBox(container, child, element);
                    break;
                case BoxKind.Atomic:
                    TextsOf(container);
                    if (!_afterEllipsis.Contains(child))
                        PaintAtomic(child);
                    break;
                case BoxKind.Block:
                    PaintAtomic(child);
                    break;
            }
        }
    }

    // An inline box's fragments, then its content. Boxes nest, so what paints one alone has a frame of its own.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PaintInlineBox(LayoutBox container, LayoutBox box, HtmlElement? parent)
    {
        PaintFragments(container, box);
        int from = _items.Count;
        PaintInlineChildren(container, box.Children, box.Element ?? parent);
        CloseTextClip(box, from);
    }

    // Each fragment has the edges that are on its line.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PaintFragments(LayoutBox container, LayoutBox box)
    {
        ComputedStyle style = box.Style;
        List<LayoutRect> fragments = box.Fragments ?? [];
        if (fragments.TrueForAll(one => IsFar(DisplayRect.Of(one.Offset(box.PaintX, box.PaintY)))) && IsPlain(style))
            return;
        bool visible = style.IsVisible() && !box.IsAnonymous;
        bool isVertical = container.Flow.IsVertical;
        BoxEdges border = style.BorderWidths();
        BoxEdges padding = style.PaddingEdges(isVertical ? container.ContentHeight : container.ContentWidth);
        bool clones = style.ClonesDecorations();
        float whole = 0;
        if (!clones && fragments.Count > 1)
            foreach (LayoutRect fragment in fragments)
                whole += isVertical ? fragment.Height : fragment.Width;
        float before = 0;
        for (int i = 0; i < fragments.Count; i++)
        {
            DisplayRect rect = DisplayRect.Of(fragments[i].Offset(box.PaintX, box.PaintY));
            // The lines of a box are parts of one that would hold them side by side, unless each has its own decorations.
            DisplayRect joined = whole > 0 ? JoinedOf(rect) : rect;
            before += isVertical ? rect.Height : rect.Width;
            BoxRadii radii = style.RadiiOf(joined.Width, joined.Height);
            if (box.Element is { } element && style.TakesPointer() && !rect.IsEmpty)
                AddHit(new HitRegion(_items.Count, rect, radii, element));
            if (!visible)
                continue;
            BoxSides sides = clones ? BoxSides.Left | BoxSides.Right : box.SidesOf(i);
            (BoxEdges Border, BoxEdges Padding, BoxRadii Radii) edges = isVertical
                ? TurnedText.EdgesOf(sides, border, padding, radii)
                : (border, padding, radii);
            PaintBox(
                box.Element,
                style,
                rect,
                edges.Radii,
                edges.Border,
                edges.Padding,
                start: isVertical || (sides & BoxSides.Left) != 0,
                end: isVertical || (sides & BoxSides.Right) != 0,
                joined: whole > 0 ? new JoinedBox(joined, border, padding) : null
            );
            if (i == 0)
                AddOutline(box.Element, style, rect, radii);
        }

        // From right to left the first line is the end at the right, and in vertical text that at the bottom.
        DisplayRect JoinedOf(DisplayRect rect) =>
            (isVertical, style.Flow.IsRightToLeft) switch
            {
                (false, false) => rect with { X = rect.X - before, Width = whole },
                (false, true) => rect with { X = rect.Right + before - whole, Width = whole },
                (true, false) => rect with { Y = rect.Y - before, Height = whole },
                (true, true) => rect with { Y = rect.Bottom + before - whole, Height = whole },
            };
    }

    // The fragments of the container's lines with the characters painted of each, by the text box they belong to; notes the
    // atomic inlines an ellipsis hides.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private Dictionary<LayoutBox, List<(LineFragment Fragment, int Start, int End)>> TextsOf(LayoutBox container)
    {
        var key = (container, _isTransformed || _isInPicture);
        if (_texts.TryGetValue(key, out var map))
            return map;
        map = new(ReferenceEqualityComparer.Instance);
        foreach (LineBox line in container.Lines ?? [])
            for (int i = 0; i < line.Fragments.Count; i++)
            {
                LineFragment fragment = line.Fragments[i];
                (int start, int end) = line.ShownOf(i);
                if (fragment.Kind == LineFragmentKind.Atomic)
                {
                    if (end <= start)
                        _afterEllipsis.Add(fragment.Box);
                    continue;
                }
                LayoutBox box = fragment.Box;
                if (!map.TryGetValue(box, out var list))
                {
                    if (box.Style.TextShadows().Count == 0 && IsFar(DisplayRect.Of(fragment.Rect.Offset(box.PaintX, box.PaintY))))
                        continue;
                    map[box] = list = [];
                }
                list.Add((fragment, start, end));
            }
        _texts[key] = map;
        return map;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PaintText(LayoutBox container, LayoutBox box, HtmlElement? parent)
    {
        HtmlElement? element = (box.Node is { } node ? FlatTree.Parent(node) : null) ?? parent;
        if (!TextsOf(container).TryGetValue(box, out var fragments) || container.Inline is not { } content)
            return;
        ComputedStyle style = box.Style;
        bool visible = style.IsVisible();
        bool hits = element is not null && style.TakesPointer();
        FontInfo font = _context.FontOf(style);
        float[] advances = container.PlacedAdvances ?? content.Advance;
        DisplayColor color = style.TextColor();
        IReadOnlyList<TextShadow> shadows = style.TextShadows();
        Take((long)shadows.Count * BytesPerShadow);
        bool hasCaps = SmallCaps.Has(style, out bool allSmall);
        bool isVertical = container.Flow.IsVertical;
        LineSide? side = null;
        if (isVertical)
        {
            if (box.Decorations.Count > 0)
                side = TurnedText.SideOf(style, element, _context);
            shadows = TurnedText.FromPage(shadows);
            OpenGroup(new PushTransformItem(element, TurnedText.Matrix));
        }
        foreach (ref readonly (LineFragment Fragment, int Start, int End) part in CollectionsMarshal.AsSpan(fragments))
        {
            (int start, int end) = (part.Start, part.End);
            ref readonly LineFragment fragment = ref part.Fragment;
            DisplayRect rect = DisplayRect.Of(fragment.Rect.Offset(box.PaintX, box.PaintY));
            if (shadows.Count == 0 && IsFar(rect))
                continue;
            if (isVertical)
                rect = TurnedText.FromPage(rect);
            if (hits && !rect.IsEmpty)
                AddHit(new HitRegion(_items.Count, rect, default, element!));
            if (!visible)
                continue;
            if (end <= start)
                continue;
            float x = rect.X;
            // An ellipsis can hide the characters at the left, the last ones of a run from right to left or, before one, the first
            // ones of a run from left to right.
            int leftmost = fragment.IsRightToLeft ? end : start;
            if (leftmost != (fragment.IsRightToLeft ? fragment.End : fragment.Start))
                x = RunPlaces.Of(fragment, x, advances).StartOf(advances, fragment.Start, leftmost - fragment.Start);
            float baseline = rect.Y + font.Ascent;
            string text;
            float[] run;
            int[]? offsets = null;
            TextRunContext? context = null;
            if (fragment.Kind == LineFragmentKind.Hyphen)
            {
                text = "\u2010";
                run = [rect.Width];
                if (fragment.IsUpright)
                    context = TextRunContext.Upright;
                else if (fragment.IsRightToLeft)
                    context = TextRunContext.Of(text, 0, text.Length, isRightToLeft: true);
            }
            else
            {
                text = Visible(content.Text, start, end);
                run = advances[start..end];
                offsets = content.Source[start..end];
                context = fragment.IsUpright
                    ? TextRunContext.Upright
                    : content.Joining?.ContextOf(start, end - start, fragment.IsRightToLeft);
                if (hasCaps && (SmallCaps.RunEnd(text, 0, allSmall, out bool isSmall) < text.Length || isSmall))
                {
                    var whole = new TextRunItem(element, text, font.Handle, x, baseline, run, color)
                    {
                        Shadows = shadows,
                        Context = context,
                        Node = box.Node as HtmlTextNode,
                        Offsets = offsets,
                        LineTop = rect.Y,
                        LineBottom = rect.Bottom,
                    };
                    AddDecorations(element, box.Decorations, shadows, font, x, baseline, whole.Width, null, side, over: true);
                    AddSmallCaps(whole, style, allSmall, content, start);
                    AddDecorations(element, box.Decorations, shadows, font, x, baseline, whole.Width, null, side, over: false);
                    continue;
                }
            }
            var item = new TextRunItem(element, text, font.Handle, x, baseline, run, color)
            {
                Shadows = shadows,
                Context = context,
                Node = offsets is null ? null : box.Node as HtmlTextNode,
                Offsets = offsets,
                LineTop = rect.Y,
                LineBottom = rect.Bottom,
            };
            float width = item.Width;
            TextRunItem? skipped = box.Decorations.Count == 0 || fragment.IsUpright ? null : SkippedInk(item, run, box.Style);
            AddDecorations(element, box.Decorations, shadows, font, x, baseline, width, skipped, side, over: true);
            AddRun(item);
            AddDecorations(element, box.Decorations, shadows, font, x, baseline, width, null, side, over: false);
        }
        if (isVertical)
            Pop(1);
    }

    // A run for the characters of each size, of a run that starts at a place in the content.
    private void AddSmallCaps(TextRunItem whole, ComputedStyle style, bool all, InlineContent content, int first)
    {
        FontHandle small = _context.SmallFontOf(style);
        var places = RunPlaces.Of(whole);
        float x = whole.X;
        for (int start = 0; start < whole.Text.Length; )
        {
            int end = SmallCaps.RunEnd(whole.Text, start, all, out bool isSmall);
            string text = whole.Text[start..end];
            float[] advances = [.. whole.Advances.Skip(start).Take(end - start)];
            int[]? origins = null;
            if (isSmall)
                text = SmallCaps.Show(text, small, whole.Element, ref advances, out origins, _context);
            int[] offsets = new int[text.Length];
            for (int i = 0; i < offsets.Length; i++)
                offsets[i] = whole.Offsets![start + (origins?[i] ?? i)];
            float width = 0;
            foreach (float advance in advances)
                width += advance;
            var item = new TextRunItem(
                whole.Element,
                text,
                isSmall ? small : whole.Font,
                places.Across(x, x + width).Left,
                whole.Baseline,
                advances,
                whole.Color
            )
            {
                Shadows = whole.Shadows,
                Context = whole.Context is { IsUpright: true }
                    ? whole.Context
                    : content.Joining?.ContextOf(first + start, end - start, places.IsRightToLeft),
                Node = whole.Node,
                Offsets = offsets,
                LineTop = whole.LineTop,
                LineBottom = whole.LineBottom,
            };
            AddRun(item);
            x += width;
            start = end;
        }
    }

    // The characters as drawn: white space a font would show as a glyph becomes a space, a soft hyphen nothing.
    private static string Visible(string text, int start, int end)
    {
        ReadOnlySpan<char> span = text.AsSpan(start, end - start);
        if (span.IndexOfAny('\n', '\t', '\u00AD') < 0)
            return span.ToString();
        return string.Create(
            span.Length,
            (text, start),
            static (chars, state) =>
            {
                for (int i = 0; i < chars.Length; i++)
                {
                    char c = state.text[state.start + i];
                    chars[i] = c switch
                    {
                        '\n' or '\t' => ' ',
                        '\u00AD' => '\u200B',
                        _ => c,
                    };
                }
            }
        );
    }

    // Underlines and overlines go under the text, line-throughs over it (CSS Text Decoration 3 §2.3), each with the text's
    // shadows.
    private void AddDecorations(
        HtmlElement? element,
        IReadOnlyList<ComputedStyle> decorations,
        IReadOnlyList<TextShadow> shadows,
        FontInfo font,
        float x,
        float baseline,
        float width,
        TextRunItem? skipped,
        LineSide? side,
        bool over
    )
    {
        // Asked twice for each run, and most runs have none: the iterator alone outweighs the run.
        if (decorations.Count == 0)
            return;
        foreach (DecorationItem line in Decorations(element, decorations, shadows, font, x, baseline, width, skipped, side, over))
            Add(line);
    }

    internal static IEnumerable<DecorationItem> Decorations(
        HtmlElement? element,
        IReadOnlyList<ComputedStyle> decorations,
        IReadOnlyList<TextShadow> shadows,
        FontInfo font,
        float x,
        float baseline,
        float width,
        TextRunItem? skipped,
        LineSide? side,
        bool over
    )
    {
        foreach (ComputedStyle decorating in decorations)
        {
            // Chrome places and rounds the lines in device pixels.
            float ratio = (float)decorating.Lengths.DevicePixelRatio;
            float ascent = MathF.Floor(font.Metrics.Ascent * ratio + 0.5f);
            // In Chrome a line beside vertical text goes by that text's own size, and not by that of the element that draws it.
            double size = side is null ? decorating.FontSize : font.Size;
            float thickness = Thickness(decorating, size, font, ratio);
            float height = MathF.Floor(thickness);
            foreach (string line in LineKeywords(decorating.Get(BoxStyles.TextDecorationLine)))
            {
                bool through = line == "line-through";
                if (through == over || line is not ("underline" or "overline" or "line-through"))
                    continue;
                float top = line switch
                {
                    "underline" or "overline" when side is { } beside and not LineSide.Foot => TurnedText.TopOf(
                        line == "overline",
                        beside,
                        font,
                        height,
                        decorating.Get(PaintStyles.TextUnderlineOffset) is CssNumeric
                            ? UnderlineOffset(decorating, size, thickness, ratio)
                            : 0
                    ),
                    "underline" => UnderlineOffset(decorating, size, thickness, ratio),
                    "overline" => -ascent - height,
                    _ => -ascent / 3 - thickness / 2,
                };
                yield return new DecorationItem(
                    element,
                    new DisplayRect(x, baseline + top / ratio, width, height / ratio),
                    DecorationStyle(decorating.Keyword(PaintStyles.TextDecorationStyle)),
                    decorating.DecorationColor()
                )
                {
                    Shadows = shadows,
                    SkippedInk = skipped,
                    InkMargin = Math.Min(thickness, MostInkMargin) / ratio,
                };
            }
        }
    }

    // The letters a line under or over a run leaves gaps around: with auto, a line runs through Chinese, Japanese and Korean
    // characters and symbols, as in Chrome.
    internal static TextRunItem? InkOf(TextRunItem run, float[] advances, ComputedStyle style)
    {
        string skip = style.Keyword(PaintStyles.TextDecorationSkipInk);
        if (skip == "none")
            return null;
        if (skip == "all" || !run.Text.AsSpan().ContainsAnyInRange('\u1100', '\uFFFF'))
            return run;
        char[] text = run.Text.ToCharArray();
        bool changed = false;
        for (int i = 0; i < text.Length; )
        {
            if (Rune.DecodeFromUtf16(run.Text.AsSpan(i), out Rune rune, out int length) != OperationStatus.Done)
                length = 1;
            else if (IsIdeographOrSymbol(rune.Value))
            {
                text.AsSpan(i, length).Fill(' ');
                changed = true;
            }
            i += length;
        }
        if (!changed)
            return run;
        if (text.AsSpan().IsWhiteSpace())
            return null;
        return new TextRunItem(run.Element, new string(text), run.Font, run.X, run.Baseline, advances, run.Color)
        {
            PageFont = run.PageFont,
            Context = run.Context,
        };
    }

    private TextRunItem? SkippedInk(TextRunItem run, float[] advances, ComputedStyle style)
    {
        TextRunItem? ink = InkOf(run, advances, style);
        if (ink is null)
            return null;
        if (!ReferenceEquals(ink, run))
            Take((long)ink.Text.Length * sizeof(char));
        return _pageFonts is null ? ink : InFonts(ink, _pageFonts);
    }

    private static long BytesOf(TextRunItem run) =>
        (long)run.Text.Length * BytesPerCharacter + (run.Context is null ? 0 : BytesPerContext);

    private void AddRun(TextRunItem run)
    {
        if (_pageFonts is null)
        {
            Add(run, BytesOf(run));
            return;
        }
        TextRunItem shown = InFonts(run, _pageFonts);
        foreach (TextRunItem part in shown.Parts.Count > 0 ? shown.Parts : [shown])
            if (part.Text.Length > 0)
                Add(part, BytesOf(part));
    }

    // The run as it is painted: in the fonts of the page and of the host, and without the characters that wait for a font. The
    // parts are in their order from the left.
    private static TextRunItem InFonts(TextRunItem run, IPageTextMeasurer fonts)
    {
        IReadOnlyList<TextPart> parts = fonts.PartsOf(run.Font, run.Text);
        var made = new List<TextRunItem>(parts.Count);
        bool isUpright = run.Context is { IsUpright: true };
        float x = run.X;
        foreach (TextPart part in run.Context is { IsRightToLeft: true } ? parts.Reverse() : parts)
        {
            // Upright letters of every font have their middle where the first font's letters have it.
            float down = isUpright
                ? fonts.GetMetrics(run.Font).Middle - (part.Font?.Metrics ?? fonts.GetMetrics(part.Host)).Middle
                : 0;
            TextRunItem item = run.Part(part.Start, part.End, x).In(part.Host, part.Font, down: down);
            x += parts.Count > 1 ? item.Width : 0;
            if (!part.IsHidden)
                made.Add(item);
        }
        return made switch
        {
            [] => run.Part(0, 0, run.X).In(fonts.HostFontOf(run.Font), null),
            [var only] => only,
            _ => run.In(made[0].Font, null, made),
        };
    }

    private static bool IsIdeographOrSymbol(int c) =>
        c
            is (>= 0x1100 and <= 0x11FF)
                or (>= 0x2460 and <= 0x24FF)
                or (>= 0x2E80 and <= 0x9FFF)
                or (>= 0xAC00 and <= 0xD7FF)
                or (>= 0xF900 and <= 0xFAFF)
                or (>= 0xFE30 and <= 0xFE4F)
                or (>= 0xFF00 and <= 0xFFEF)
                or (>= 0x1F200 and <= 0x1FAFF)
                or (>= 0x20000 and <= 0x3FFFF);

    private static IEnumerable<string> LineKeywords(CssValue value)
    {
        if (value is CssKeyword keyword)
            yield return keyword.Name;
        else if (value is CssValueList list)
            foreach (CssValue item in list.Items)
                if (item is CssKeyword k)
                    yield return k.Name;
    }

    // In device pixels, as Chrome places a line by it; the line is painted that thick rounded down. Every kind of line takes
    // the font's underline thickness for from-font, and a tenth of the font size for auto whatever the font says.
    private static float Thickness(ComputedStyle style, double size, FontInfo font, float ratio)
    {
        if (style.Get(PaintStyles.TextDecorationThickness) is CssNumeric thickness)
            return Math.Max(1, Whole((float)thickness.Resolve(style.Lengths, size) * ratio));
        if (style.Keyword(PaintStyles.TextDecorationThickness) == "from-font")
            return Math.Max(1, font.Metrics.UnderlineThickness * ratio);
        return Math.Max(1, (float)size * ratio / 10);
    }

    private static float UnderlineOffset(ComputedStyle style, double size, float thickness, float ratio) =>
        style.Get(PaintStyles.TextUnderlineOffset) is CssNumeric offset
            ? Whole((float)offset.Resolve(style.Lengths, size) * ratio)
            : MathF.Ceiling(thickness / 2);

    private static float Whole(float value) => MathF.Round(value, MidpointRounding.AwayFromZero);

    private static DecorationLineStyle DecorationStyle(string keyword) =>
        keyword switch
        {
            "double" => DecorationLineStyle.Double,
            "dotted" => DecorationLineStyle.Dotted,
            "dashed" => DecorationLineStyle.Dashed,
            "wavy" => DecorationLineStyle.Wavy,
            _ => DecorationLineStyle.Solid,
        };

    // Replaced content.

    // As in Chrome, an image without a source is a thin frame, unless it is too small to hold one.
    private void PaintEmptyFrame(HtmlElement element, ComputedStyle style, DisplayRect content, BoxRadii corners)
    {
        float pixel = 1 / (float)style.Lengths.DevicePixelRatio;
        if (content.Width <= 2 * pixel || content.Height <= 2 * pixel)
            return;
        var side = new BorderSide(pixel, BorderLineStyle.Solid, new DisplayColor(192 / 255f, 192 / 255f, 192 / 255f, 1));
        if (!corners.IsSquare)
            Add(new PushClipItem(element, content, corners));
        Add(new BorderItem(element, content, default, side, side, side, side));
        if (!corners.IsSquare)
            _items.Add(PopItem.Instance);
    }

    private void PaintReplaced(LayoutBox box)
    {
        ComputedStyle style = box.Style;
        if (!style.IsVisible())
            return;
        BoxEdges border = box.Border;
        BoxEdges padding = box.Padding;
        var content = new DisplayRect(
            box.PaintX + border.Left + padding.Left,
            box.PaintY + border.Top + padding.Top,
            box.ContentWidth,
            box.ContentHeight
        );
        HtmlElement? element = box.Element;
        // Rounded corners clip what a replaced element shows, whatever its overflow (CSS Backgrounds 3 §4.3).
        BoxRadii corners = style
            .RadiiOf(box.Width, box.Height)
            .Shrink(
                border.Top + padding.Top,
                border.Right + padding.Right,
                border.Bottom + padding.Bottom,
                border.Left + padding.Left
            );
        switch (box.Replaced)
        {
            case ReplacedKind.Image when box.Picture is { } picture:
                if (_context.BackgroundSizes?.Invoke(picture, box.Origin) is { Width: > 0, Height: > 0 })
                    Add(
                        new ImageItem(box.Origin, picture.Address, content, content, style.Interpolation())
                        {
                            IsBackground = true,
                            Sheet = picture.Sheet,
                        }
                    );
                break;
            case ReplacedKind.Image when element is not null && ImageNameOf(element) is { } source:
                DisplayRect destination = content;
                if (_context.ImageSizes?.Invoke(element) is { Width: > 0, Height: > 0 } natural)
                    destination = ObjectFit(style, content, natural);
                FontInfo altFont = _context.FontOf(style);
                Add(
                    new ImageItem(element, source, destination, content, style.Interpolation())
                    {
                        ClipRadii = corners,
                        AltText = element.GetAttributeValue("alt"),
                        IsRightToLeft = style.Flow.IsRightToLeft,
                        AltFont = _pageFonts?.HostFontOf(altFont.Handle) ?? altFont.Handle,
                        AltBaseline = content.Y + altFont.HalfLeading(altFont.LineHeight) + altFont.Ascent,
                        AltColor = DisplayColor.Of(style.Color),
                    }
                );
                break;
            case ReplacedKind.Image
                when element is { LocalName: "img" } && string.IsNullOrEmpty(element.GetAttributeValue("alt")):
                PaintEmptyFrame(element, style, content, corners);
                break;
            // An inline svg is drawn by the page's image store from its serialized subtree, over its content box.
            case ReplacedKind.Svg when element is not null:
                Add(new ImageItem(element, "", content, content, style.Interpolation()) { ClipRadii = corners });
                break;
            case ReplacedKind.Embedded when element is { LocalName: "iframe" }:
                Add(new FrameItem(element, content, corners, style.UsesDarkScheme));
                break;
            case ReplacedKind.MarkerSymbol:
                PaintSymbol(box);
                break;
            case ReplacedKind.TextField when element is not null && TypedFields.IsFile(element):
                PaintFileInput(element, box, content);
                break;
            case ReplacedKind.TextField:
            case ReplacedKind.TextArea:
            case ReplacedKind.Select:
            case ReplacedKind.ListBox:
            case ReplacedKind.CheckBox:
            case ReplacedKind.Radio:
            case ReplacedKind.Range:
            case ReplacedKind.Color:
            case ReplacedKind.Progress:
            case ReplacedKind.Meter:
                // A select's arrow is drawn in its text colour, at the end of its padding box.
                bool isSelect = box.Replaced == ReplacedKind.Select;
                bool accentSet = !isSelect && style.Get(PaintStyles.AccentColor) is CssColorValue;
                bool isRightToLeft = style.Flow.IsRightToLeft;
                DisplayRect fieldBounds =
                    !isSelect ? content
                    : isRightToLeft ? content with { X = content.X - padding.Left, Width = content.Width + padding.Left }
                    : content with { Width = content.Width + padding.Right };
                DisplayColor accent = accentSet ? style.Color(PaintStyles.AccentColor) : DisplayColor.Of(style.Color);
                FieldPaint? field = element is null ? null : _context.Fields?.Invoke(element);
                Gauge gauge =
                    element is null ? default
                    : box.Replaced == ReplacedKind.Progress ? Gauge.Progress(element)
                    : box.Replaced == ReplacedKind.Meter ? Gauge.Meter(element)
                    : default;
                if (!isSelect || ReplacedLayout.DrawsArrow(box))
                    Add(
                        new FormFieldItem(element, FieldKind(box.Replaced), fieldBounds, accent)
                        {
                            HasAccentColor = accentSet,
                            IsRightToLeft = isRightToLeft,
                            UsesDarkScheme = style.UsesDarkScheme,
                            IsChecked = field?.IsChecked ?? element?.HasAttribute("checked") == true,
                            IsIndeterminate = field?.IsIndeterminate ?? false,
                            IsDisabled = element is not null && FormStates.IsDisabled(element),
                            Value = field?.Fraction ?? gauge.Fraction,
                            Level = gauge.Level,
                            Text = field?.Text,
                            IsPlaceholder = field?.IsPlaceholder ?? false,
                        }
                    );
                if (field?.List is { } list)
                    PaintOptions(element!, box, content, list);
                if (field?.Text is { Length: > 0 } text && box.Replaced is not (ReplacedKind.ListBox or ReplacedKind.Range))
                    PaintFieldText(element!, box, content, text, field.Value.TextStyle ?? style);
                break;
        }
    }

    // A file input shows a button, whose style is its own, and the words for no file beside it. In Chrome the input's
    // text-indent moves both, and its overflow clip is that of its padding box.
    private void PaintFileInput(HtmlElement element, LayoutBox box, DisplayRect content)
    {
        ComputedStyle style = box.Style;
        FileLine line = TypedFields.FileLineOf(element, style, _context, content.Width);
        BoxEdges padding = box.Padding;
        BoxEdges border = box.Border;
        BoxRadii radii = style.RadiiOf(box.Width, box.Height).Shrink(border.Top, border.Right, border.Bottom, border.Left);
        OpenClip(new PushClipItem(element, content.Inflate(padding.Top, padding.Right, padding.Bottom, padding.Left), radii));
        bool isRightToLeft = style.Flow.IsRightToLeft;
        float room = content.Width - InlineLayout.Indent(style, content.Width);
        float x = isRightToLeft ? content.X : content.X + InlineLayout.Indent(style, content.Width);
        float baseline = content.Y + line.Baseline;
        if (line.Button is { } button)
        {
            float taken = button.Margin.Horizontal + button.Width;
            room -= taken;
            PaintFileButton(element, button, (isRightToLeft ? x + room : x) + button.Margin.Left, baseline);
            if (!isRightToLeft)
                x += taken;
        }
        string words = TypedFields.FileWords(element, style, _context);
        PaintFieldLine(element, style, words, null, x, baseline, style.TextColor(), room, isRightToLeft ? 1 : 0);
        Pop(1);
    }

    private void PaintFileButton(HtmlElement element, in FileButton button, float x, float baseline)
    {
        ComputedStyle style = button.Style;
        var box = new LayoutBox(BoxKind.Atomic, style, element)
        {
            IsButton = true,
            PaintX = x,
            PaintY = baseline - button.Baseline,
            Width = button.Width,
            Height = button.Height,
            Border = button.Border,
            Padding = button.Padding,
        };
        bool isTransformed = _isTransformed;
        int effects = PushEffects(new Layer(box, null, null, stackingContext: true, z: 0, order: 0));
        PaintDecorations(box);
        if (style.IsVisible())
        {
            bool isClipped = PushOverflowClip(box);
            float indent = InlineLayout.Indent(style, box.ContentWidth);
            PaintFieldLine(
                element,
                style,
                button.Text,
                null,
                x + box.ContentLeft + (style.Flow.IsRightToLeft ? 0 : indent),
                baseline,
                style.TextColor(),
                box.ContentWidth - indent,
                style.FieldAlign()
            );
            if (isClipped)
                Pop(1);
        }
        Pop(effects);
        _isTransformed = isTransformed;
    }

    // A field's text in its font, clipped to its content box: one line centred in a text field or a select. A text area's
    // lines run from the top, moved by its scroll offset, and show through its padding; text-indent moves the first one.
    private void PaintFieldText(HtmlElement element, LayoutBox box, DisplayRect content, string text, ComputedStyle style)
    {
        DisplayColor color = style.TextColor();
        if (style != box.Style)
            color = color with { A = color.A * style.OpacityOf() };
        FontInfo font = _context.FontOf(style);
        BoxEdges padding = box.Padding;
        float align = style.FieldAlign();
        bool isRightToLeft = style.Flow.IsRightToLeft;
        DisplayRect clip =
            box.Replaced == ReplacedKind.TextArea
                ? content.Inflate(padding.Top, padding.Right, padding.Bottom, padding.Left)
                : content;
        Add(new PushClipItem(element, clip, default));
        if (box.Replaced == ReplacedKind.TextArea)
        {
            float first = content.Y + font.HalfLeading(font.LineHeight) - box.ScrollY;
            FieldLines lines = _layout.LinesOf(box, text, style);
            int above = font.LineHeight > 0 ? (int)Math.Max(0, (clip.Y - content.Y + box.ScrollY) / font.LineHeight) : 0;
            for (int i = above; lines[i] is var (start, length); i++)
            {
                float top = first + i * font.LineHeight;
                if (top >= clip.Bottom)
                    break;
                (string shown, int[]? places) = lines.Shown(text, start, length);
                float indent = InlineLayout.Indent(style, content.Width, isFirst: i == 0);
                float x = isRightToLeft ? content.X : content.X + indent;
                PaintFieldLine(element, style, shown, places, x, top + font.Ascent, color, content.Width - indent, align, start);
            }
        }
        else
        {
            float baseline = content.Y + ReplacedLayout.TextBaseline(box, font);
            bool arrow = ReplacedLayout.DrawsArrow(box);
            float start = arrow ? ReplacedLayout.SelectStart(style) : 0;
            float end = arrow ? ReplacedLayout.SelectEnd(style) : 0;
            float room = content.Width - (arrow ? start + end : 0);
            float indent = InlineLayout.Indent(style, room);
            float x = isRightToLeft ? content.X + end : content.X + start + indent;
            string shown = _context.Transform(text.ReplaceLineEndings(" "), style, element, '\0', out int[]? places);
            PaintFieldLine(element, style, shown, places, x, baseline, color, room - indent, align);
        }
        _items.Add(PopItem.Instance);
    }

    // Chrome's fill behind a list box's chosen option, light and dark, and its inset of the options' text.
    private static readonly DisplayColor ChosenOption = new(206 / 255f, 206 / 255f, 206 / 255f, 1);
    private static readonly DisplayColor ChosenOptionDark = new(84 / 255f, 84 / 255f, 84 / 255f, 1);
    private const float OptionInset = 2;

    // A list box's options, one to a row of the height its size counts, the chosen one kept in view.
    private void PaintOptions(HtmlElement element, LayoutBox box, DisplayRect content, FieldOptions list)
    {
        ComputedStyle style = box.Style;
        FontInfo font = _context.FontOf(style);
        bool isRightToLeft = style.Flow.IsRightToLeft;
        float indent = InlineLayout.Indent(style, content.Width - 2 * OptionInset);
        float x = isRightToLeft ? content.X + OptionInset : content.X + OptionInset + indent;
        float room = content.Width - 2 * OptionInset - indent;
        list.RowHeight = ReplacedLayout.OptionHeight(font);
        int rows = Math.Max(1, (int)MathF.Round(content.Height / list.RowHeight));
        if (list.Selected >= 0)
            list.Top = Math.Clamp(list.Top, Math.Max(0, list.Selected - rows + 1), list.Selected);
        DisplayColor color = style.TextColor();
        Add(new PushClipItem(element, content, default));
        for (int row = 0; row < rows && list.Top + row < list.Labels.Count; row++)
        {
            int option = list.Top + row;
            float top = content.Y + row * list.RowHeight;
            if (list.IsChosen(option))
                Add(
                    new FillItem(
                        element,
                        new DisplayRect(content.X, top, content.Width, list.RowHeight),
                        default,
                        style.UsesDarkScheme ? ChosenOptionDark : ChosenOption
                    )
                );
            float baseline = top + font.HalfLeading(font.NormalLineHeight) + font.Ascent;
            DisplayColor text = list.Disabled[option] ? color with { A = color.A / 2 } : color;
            string label = _context.Transform(list.Labels[option], style, element, '\0', out _);
            PaintFieldLine(element, style, label, null, x, baseline, text, room, isRightToLeft ? 1 : 0);
        }
        _items.Add(PopItem.Instance);
    }

    // A line of a field's text as it is shown, with the spacing, shadows and decorations of the field's style; places are
    // those of its characters in the field's value where case mapping moved them, and else the line starts at a place there.
    // Room is the width the text is aligned in: a wider one starts where the field's lines do.
    private void PaintFieldLine(
        HtmlElement element,
        ComputedStyle style,
        string text,
        int[]? places,
        float x,
        float baseline,
        DisplayColor color,
        float room = 0,
        float align = 0,
        int first = 0
    )
    {
        if (text.Length == 0)
            return;
        FontInfo font = _context.FontOf(style);
        if (FieldRuns.Of(_context, style, font, text) is { } parts)
        {
            x += Before(parts.Sum(part => part.Advances.Sum()));
            foreach (FieldRuns.Part part in parts)
            {
                int[] offsets = places is null
                    ? [.. Enumerable.Range(first + part.Start, part.Text.Length)]
                    : places[part.Start..(part.Start + part.Text.Length)];
                x += PaintFieldRun(element, style, font, part.Text, part.Advances, part.Context, offsets, x, baseline, color);
            }
            return;
        }
        // In the fonts of a page the line may come apart, and each part has to know where it is in the value.
        if (_pageFonts is not null)
            places ??= [.. Enumerable.Range(first, text.Length)];
        float[] advances = _context.SpacedAdvances(font, text, TextSpacing.Of(style), out _);
        x += Before(advances.Sum());
        PaintFieldRun(element, style, font, text, advances, null, places, x, baseline, color);

        float Before(float width) => room < width && style.Flow.IsRightToLeft ? room - width : Math.Max(0, room - width) * align;
    }

    // Returns the run's width.
    private float PaintFieldRun(
        HtmlElement element,
        ComputedStyle style,
        FontInfo font,
        string text,
        float[] advances,
        TextRunContext? context,
        int[]? offsets,
        float x,
        float baseline,
        DisplayColor color
    )
    {
        float width = advances.Sum();
        IReadOnlyList<ComputedStyle> decorations = style.HasTextDecoration() ? [style] : [];
        IReadOnlyList<TextShadow> shadows = style.TextShadows();
        Take((long)shadows.Count * BytesPerShadow);
        var run = new TextRunItem(element, text, font.Handle, x, baseline, advances, color)
        {
            Shadows = shadows,
            Context = context,
            Offsets = offsets,
        };
        TextRunItem? skipped = decorations.Count == 0 ? null : SkippedInk(run, advances, style);
        AddDecorations(element, decorations, shadows, font, x, baseline, width, skipped, side: null, over: true);
        AddRun(run);
        AddDecorations(element, decorations, shadows, font, x, baseline, width, null, side: null, over: false);
        return width;
    }

    private static FormFieldKind FieldKind(ReplacedKind kind) =>
        kind switch
        {
            ReplacedKind.TextArea => FormFieldKind.TextArea,
            ReplacedKind.Select => FormFieldKind.Select,
            ReplacedKind.ListBox => FormFieldKind.ListBox,
            ReplacedKind.CheckBox => FormFieldKind.CheckBox,
            ReplacedKind.Radio => FormFieldKind.Radio,
            ReplacedKind.Range => FormFieldKind.Range,
            ReplacedKind.Color => FormFieldKind.Color,
            ReplacedKind.Progress => FormFieldKind.Progress,
            ReplacedKind.Meter => FormFieldKind.Meter,
            _ => FormFieldKind.TextField,
        };

    // object-fit and object-position (CSS Images 3 §5.5-5.6) for an image of a natural size in its content box.
    private static DisplayRect ObjectFit(ComputedStyle style, DisplayRect content, ImageSize natural)
    {
        float width = content.Width;
        float height = content.Height;
        string fit = style.Keyword(PaintStyles.ObjectFit);
        if (fit != "fill")
        {
            float contain = Math.Min(content.Width / natural.Width, content.Height / natural.Height);
            float cover = Math.Max(content.Width / natural.Width, content.Height / natural.Height);
            float scale = fit switch
            {
                "contain" => contain,
                "cover" => cover,
                "scale-down" => Math.Min(1, contain),
                _ => 1,
            };
            width = natural.Width * scale;
            height = natural.Height * scale;
        }
        float x = content.X;
        float y = content.Y;
        if (style.Get(PaintStyles.ObjectPosition) is CssPosition position)
        {
            x += (float)position.X.Resolve(style.Lengths, content.Width - width);
            y += (float)position.Y.Resolve(style.Lengths, content.Height - height);
        }
        return new DisplayRect(x, y, width, height);
    }

    // A disc, circle or square: Chrome draws its symbol a little above the baseline, centred on half the x-height. A
    // disclosure triangle's square box stands on the baseline.
    private void PaintSymbol(LayoutBox box)
    {
        MarkerShape? shape = box.Text switch
        {
            "\u2022" => MarkerShape.Disc,
            "\u25E6" => MarkerShape.Circle,
            "\u25AA" => MarkerShape.Square,
            ListMarkers.DisclosureOpen => MarkerShape.DisclosureOpen,
            ListMarkers.DisclosureClosed when box.Flow.IsRightToLeft => MarkerShape.DisclosureClosedLeft,
            ListMarkers.DisclosureClosed => MarkerShape.DisclosureClosed,
            _ => null,
        };
        if (shape is not { } s)
            return;
        FontInfo font = _context.FontOf(box.Style);
        var place = new DisplayRect(box.PaintX, box.PaintY, box.Width, box.Height);
        if (box.Flow.IsVertical)
            place = TurnedText.FromPage(place);
        float baseline = place.Y + (box.Baseline ?? place.Height);
        if (InlineOrientations.HasCentralBaseline(box))
            baseline += font.Ascent - font.Central.Ascent;
        DisplayRect bounds;
        if (ListMarkers.IsDisclosure(box))
            bounds = new DisplayRect(place.X, baseline - place.Width, place.Width, place.Width);
        else
        {
            float pixel = 1 / font.DevicePixelRatio;
            float size = Math.Max(pixel, place.Width - 2 * pixel);
            bounds = new DisplayRect(place.X + pixel, baseline - font.Ascent + ListMarkers.SymbolTop(font), size, size);
        }
        var marker = new MarkerItem(box.Element, bounds, s, DisplayColor.Of(box.Style.Color));
        if (box.Flow.IsVertical)
            PaintTurnedSymbol(box, marker);
        else
            Add(marker);
    }

    // A triangle turns with the text, one that is open to the side the lines go on to.
    private void PaintTurnedSymbol(LayoutBox box, MarkerItem marker)
    {
        DisplayRect bounds = TurnedText.ToPage(marker.Bounds);
        if (!ListMarkers.IsDisclosure(box))
        {
            Add(new MarkerItem(marker.Element, bounds, marker.Shape, marker.Color));
            return;
        }
        bool isMirrored = box.Flow.Mode == WritingMode.VerticalLr;
        OpenGroup(new PushTransformItem(marker.Element, isMirrored ? TurnedText.Mirrored : TurnedText.Matrix));
        Add(
            isMirrored
                ? new MarkerItem(
                    marker.Element,
                    new DisplayRect(bounds.Y, bounds.X, bounds.Height, bounds.Width),
                    marker.Shape,
                    marker.Color
                )
                : marker
        );
        Pop(1);
    }
}
