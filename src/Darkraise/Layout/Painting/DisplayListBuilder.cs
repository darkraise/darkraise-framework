using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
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
internal sealed class DisplayListBuilder
{
    private readonly DocumentLayout _layout;
    private readonly LayoutContext _context;
    private readonly List<DisplayItem> _items = [];
    private readonly List<HitRegion> _hits = [];
    private readonly Dictionary<LayoutBox, Layer> _layers = new(ReferenceEqualityComparer.Instance);

    // The clips open in the stacking context being painted, which an outline painted at its end reopens.
    private readonly List<DisplayItem> _clips = [];
    private readonly List<Outline> _outlines = [];

    // Every group open, innermost last; where the current stacking context's clips start in _clips.
    private readonly List<DisplayItem> _groups = [];
    private int _clipBase;

    // The body whose background went to the canvas: its own box paints none.
    private LayoutBox? _canvasSource;

    // Inside a transform a fixed background moves with its box, as in browsers.
    private bool _isTransformed;

    private readonly Dictionary<LayoutBox, Dictionary<LayoutBox, List<(LineBox Line, LineFragment Fragment)>>> _texts = new(
        ReferenceEqualityComparer.Instance
    );

    // The atomic inlines an ellipsis hides, of the containers in _texts.
    private readonly HashSet<LayoutBox> _afterEllipsis = new(ReferenceEqualityComparer.Instance);

    // What the background-clip: text backgrounds around the content being painted show through its letters, as one
    // colour: transparent outside them.
    private DisplayColor _textBacking;

    // What a gradient's stop, a text's shadow and a character with its advance and offset take.
    private const int BytesPerStop = 32;
    private const int BytesPerShadow = 32;
    private const int BytesPerCharacter = 12;

    private long _room;

    private DisplayListBuilder(DocumentLayout layout, LayoutContext context, long room)
    {
        _room = room;
        _layout = layout;
        _context = context;
    }

    internal static DisplayList Build(DocumentLayout layout, long most)
    {
        DisplayItem[] items = [];
        HitRegion[] hits = [];
        var cut = DisplayListCut.None;
        if (layout.Root is { } root && layout.Context is { } context)
        {
            var builder = new DisplayListBuilder(layout, context, most);
            cut = builder.Paint(root);
            items = [.. builder._items];
            hits = [.. builder._hits];
        }
        return new DisplayList(items, hits, layout.ViewportWidth, layout.ViewportHeight)
        {
            ScrollX = layout.ScrollX,
            ScrollY = layout.ScrollY,
            ScrollWidth = layout.ScrollWidth,
            ScrollHeight = layout.ScrollHeight,
            UsesDarkScheme = layout.Root?.Style.UsesDarkScheme ?? false,
            Cut = cut,
        };
    }

    private DisplayListCut Paint(LayoutBox root)
    {
        try
        {
            var top = new Layer(root, null, stackingContext: true, z: 0, order: 0);
            _layers[root] = top;
            CollectLayers(root, top, null, []);
            PaintCanvas(root);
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
                PushClipItem or PushScrollItem or PushOpacityItem or PushTransformItem => 1,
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
        var layer = new Layer(box, null, stackingContext: true, z: 0, _layers.Count);
        _layers[box] = layer;
        CollectLayers(box, layer, null, []);
        PaintLayer(layer);
    }

    // A positioned box or one making a stacking context. Clips are the ancestors whose overflow clip applies to it,
    // outermost first, between it and its stacking context (that one included); Container is the line container whose
    // lines hold an inline layer.
    private sealed class Layer(LayoutBox box, LayoutBox? container, bool stackingContext, int z, int order)
    {
        internal LayoutBox Box { get; } = box;

        internal LayoutBox? Container { get; } = container;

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
        bool stacking =
            !child.IsAnonymous
            && (
                (positioned && (z is not null || position is "fixed" or "sticky"))
                || style.OpacityOf() < 1
                || (atomicOrBlock && style.HasTransform())
                || style.HasClipPath()
                || (z is not null && parent.Style.BlockifiesChildren)
            );
        if (!positioned && !stacking)
        {
            CollectLayers(child, context, container, path);
            return;
        }
        var layer = new Layer(child, container, stacking, stacking ? z ?? 0 : 0, _layers.Count);
        _layers[child] = layer;
        _context.Step(path.Count);
        layer.Clips = ClipChain(child, context.Box, path);
        List<Layer> list =
            layer.Z < 0 ? context.Negative ??= []
            : layer.Z > 0 ? context.Positive ??= []
            : context.Normal ??= [];
        list.Add(layer);
        CollectLayers(child, stacking ? layer : context, container, path);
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
            if (ClipsOverflow(ancestor))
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

    private static bool ClipsOverflow(LayoutBox box) =>
        box.IsScrollContainer
        || (
            box.Replaced == ReplacedKind.None
            && box.Kind != BoxKind.Inline
            && !box.IsAnonymous
            && (box.Style.Keyword(BoxStyles.OverflowX) == "clip" || box.Style.Keyword(BoxStyles.OverflowY) == "clip")
        );

    private bool IsLayer(LayoutBox box) => _layers.ContainsKey(box);

    // Painting a stacking context or a positioned layer.

    private void PaintLayer(Layer layer)
    {
        int clips = 0;
        foreach (LayoutBox clipper in layer.Clips)
            if (PushOverflowClip(clipper))
                clips++;
        LayoutBox box = layer.Box;
        int effects = 0;
        bool isTransformed = _isTransformed;
        int clipBase = _clipBase;
        int outlineBase = _outlines.Count;
        if (layer.IsStackingContext)
        {
            effects = PushEffects(box);
            _clipBase = _clips.Count;
        }
        if (box.Kind == BoxKind.Inline)
        {
            if (layer.IsStackingContext)
                PaintLayers(layer.Negative);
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
        _isTransformed = isTransformed;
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
    private int PushEffects(LayoutBox box)
    {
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
        if (style.ClipPathOf(border) is var (bounds, radii))
        {
            OpenClip(new PushClipItem(element, bounds, radii));
            count++;
        }
        float opacity = style.OpacityOf();
        if (opacity < 1)
        {
            OpenGroup(new PushOpacityItem(element, opacity));
            count++;
        }
        return count;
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
        BoxEdges border = box.Border;
        var padding = new DisplayRect(box.PaintX + border.Left, box.PaintY + border.Top, box.ClientWidth, box.ClientHeight);
        BoxRadii radii = box.Style.RadiiOf(box.Width, box.Height).Shrink(border.Top, border.Right, border.Bottom, border.Left);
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
        bool clipX = box.Style.Keyword(BoxStyles.OverflowX) == "clip";
        bool clipY = box.Style.Keyword(BoxStyles.OverflowY) == "clip";
        var bounds = new DisplayRect(
            clipX ? padding.X : -Far,
            clipY ? padding.Y : -Far,
            clipX ? padding.Width : 2 * Far,
            clipY ? padding.Height : 2 * Far
        );
        OpenClip(new PushClipItem(box.Element, bounds, clipX && clipY ? radii : default));
        return true;
    }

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
            PaintTableBlocks(grid);
            return;
        }
        foreach (LayoutBox child in box.Children)
        {
            if (child.Kind != BoxKind.Block || child.IsOutOfFlow || child.HidesContent || IsLayer(child))
                continue;
            PaintBlock(child);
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
    private void PaintTableBlocks(TableGrid grid)
    {
        foreach (LayoutBox caption in grid.Captions)
            if (!caption.IsOutOfFlow && !IsLayer(caption))
                PaintBlock(caption);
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
    }

    private void PaintContent(LayoutBox box)
    {
        if (box.Replaced != ReplacedKind.None)
        {
            PaintReplaced(box);
            return;
        }
        DisplayColor outerBacking = _textBacking;
        _textBacking = TextBacking(box);
        if (box.Marker is { } marker && !IsLayer(marker))
            PaintAtomic(marker);
        if (box.ChildrenInline)
            PaintInline(box);
        else
            foreach (LayoutBox child in box.Children)
            {
                if (child.Kind != BoxKind.Block || child.IsOutOfFlow || child.HidesContent || IsLayer(child))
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
        _textBacking = outerBacking;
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
        var rect = new DisplayRect(box.PaintX, box.PaintY, box.Width, box.Height);
        ComputedStyle style = box.Style;
        if ((box.Element ?? box.HitElement) is { } element && style.TakesPointer())
            AddHit(new HitRegion(_items.Count, rect, style.RadiiOf(rect.Width, rect.Height), element));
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
            rect = new DisplayRect(
                box.PaintX + box.GridArea.X,
                box.PaintY + box.GridArea.Y,
                box.GridArea.Width,
                box.GridArea.Height
            );
        BoxRadii radii = style.RadiiOf(rect.Width, rect.Height);
        int first = _items.Count;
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
            box.CollapsedEdges
        );
        if (box.Legend is { } legend && _items.Count > first && _items[^1] is BorderItem border)
            CutBorder(border, new DisplayRect(legend.PaintX, legend.PaintY, legend.Width, legend.Height));
        AddOutline(box.Element, style, rect, radii);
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

    // Shadows, background and border of a border box; an inline box's fragment leaves out the start or end side it
    // does not hold.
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
        (ComputedStyle Style, int Side)[]? collapsed = null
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
                AddShadow(element, style, shadow, rect, radii);
        if (background)
            PaintBackground(element, style, rect, radii, border, padding, null);
        for (int i = shadows.Count - 1; i >= 0; i--)
            if (shadows[i] is CssShadow { Inset: true } shadow)
                AddShadow(element, style, shadow, paddingBox, paddingRadii);
        BorderSide top = Side(style, collapsed, 0, border.Top);
        BorderSide right = Side(style, collapsed, 1, border.Right);
        BorderSide bottom = Side(style, collapsed, 2, border.Bottom);
        BorderSide left = Side(style, collapsed, 3, border.Left);
        if (top.IsVisible || right.IsVisible || bottom.IsVisible || left.IsVisible)
            Add(new BorderItem(element, rect, radii, top, right, bottom, left));
    }

    // A side in its own style, or in a collapsed table's or cell's in the style of the border that won its edge.
    private static BorderSide Side(ComputedStyle style, (ComputedStyle Style, int Side)[]? collapsed, int side, float width) =>
        collapsed is null ? style.Side(side, width) : collapsed[side].Style.Side(collapsed[side].Side, width);

    private void AddShadow(HtmlElement? element, ComputedStyle style, CssShadow shadow, DisplayRect rect, BoxRadii radii)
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
        );
    }

    private void AddOutline(HtmlElement? element, ComputedStyle style, DisplayRect rect, BoxRadii radii)
    {
        BorderLineStyle line = PaintStyles.LineStyle(style.Keyword(PaintStyles.OutlineStyle));
        float width = style.Length(PaintStyles.OutlineWidth, 0);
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

    // The background colour under the image layers, bottom layer last (CSS Backgrounds 3 §2.11); positioned against
    // `origin` (the root's box for the canvas) when given.
    private void PaintBackground(
        HtmlElement? element,
        ComputedStyle style,
        DisplayRect rect,
        BoxRadii radii,
        BoxEdges border,
        BoxEdges padding,
        (DisplayRect Area, DisplayRect Origin)? canvas
    )
    {
        IReadOnlyList<CssValue> images = style.Layers(PaintStyles.BackgroundImage);
        IReadOnlyList<CssValue> clips = style.Layers(PaintStyles.BackgroundClip);
        DisplayColor color = style.Color(PaintStyles.BackgroundColor);
        if (!color.IsTransparent && (canvas is not null || !PaintStyles.IsTextClip(Pick(clips, images.Count - 1))))
        {
            (DisplayRect area, BoxRadii areaRadii) = canvas is { } c
                ? (c.Area, default)
                : ClipBox(Pick(clips, images.Count - 1), rect, radii, border, padding);
            Add(new FillItem(element, area, areaRadii, color));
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
            if (images[i] is CssKeyword || (canvas is null && PaintStyles.IsTextClip(Pick(clips, i))))
                continue;
            (DisplayRect area, BoxRadii areaRadii) = canvas is { } c
                ? (c.Area, default)
                : ClipBox(Pick(clips, i), rect, radii, border, padding);
            DisplayRect positioning =
                !_isTransformed && Pick(attachments, i) is CssKeyword { Name: "fixed" }
                    ? Viewport
                    : canvas?.Origin ?? ClipBox(Pick(origins, i), rect, radii, border, padding).Bounds;
            var layer = new BackgroundLayer(Pick(sizes, i), Pick(xs, i), Pick(ys, i), Pick(repeats, i), positioning);
            if (images[i] is CssGradient gradient)
                AddGradient(element, style, gradient, area, areaRadii, layer);
            else if (images[i] is CssUrl url)
                AddBackgroundImage(element, style, url, area, areaRadii, layer);
        }
    }

    // The letters are not clipped out of a background-clip: text background: what they would show of it is its colour
    // under its gradients' average colours, so that text in a transparent colour stays readable.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private DisplayColor TextBacking(LayoutBox box)
    {
        ComputedStyle style = box.Style;
        DisplayColor backing = _textBacking;
        if (
            box.IsAnonymous
            || !style.ClipsBackgroundToText()
            || !style.IsVisible()
            || ReferenceEquals(box, _canvasSource)
            || ReferenceEquals(box, _layout.Root)
        )
            return backing;
        IReadOnlyList<CssValue> images = style.Layers(PaintStyles.BackgroundImage);
        IReadOnlyList<CssValue> clips = style.Layers(PaintStyles.BackgroundClip);
        foreach (CssValue image in images)
            _context.Step(1 + ((image as CssGradient)?.Stops.Count ?? 0));
        if (PaintStyles.IsTextClip(Pick(clips, images.Count - 1)))
            backing = style.Color(PaintStyles.BackgroundColor).Over(backing);
        for (int i = images.Count - 1; i >= 0; i--)
            if (
                images[i] is CssGradient gradient
                && PaintStyles.IsTextClip(Pick(clips, i))
                && GradientResolver.Resolve(gradient, style, 1, 1) is { } resolved
            )
                backing = resolved.Average().Over(backing);
        return backing;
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
        _context.Step(gradient.Stops.Count);
        if (
            Tiles(style, layer, null) is not { } tiles
            || GradientResolver.Resolve(gradient, style, tiles.First.Width, tiles.First.Height) is not { } resolved
        )
            return;
        Add(
            new GradientItem(element, area, radii, tiles.First, resolved)
            {
                RepeatX = tiles.RepeatX,
                RepeatY = tiles.RepeatY,
                SpacingX = tiles.SpacingX,
                SpacingY = tiles.SpacingY,
            },
            (long)resolved.Stops.Count * BytesPerStop
        );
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
        if (
            area.IsEmpty
            || _context.BackgroundSizes?.Invoke(url, element ?? _layout.Root?.Element) is not { Width: > 0, Height: > 0 } natural
            || Tiles(style, layer, natural) is not { } tiles
        )
            return;
        Add(
            new ImageItem(element, url.Address, tiles.First, area, style.Interpolation())
            {
                IsBackground = true,
                Sheet = url.Sheet,
                ClipRadii = radii,
                RepeatX = tiles.RepeatX,
                RepeatY = tiles.RepeatY,
                SpacingX = tiles.SpacingX,
                SpacingY = tiles.SpacingY,
            }
        );
    }

    // CSS Backgrounds 3 §3.6-3.9; null for a layer that shows nothing.
    private static BackgroundTiles? Tiles(ComputedStyle style, BackgroundLayer layer, ImageSize? natural)
    {
        DisplayRect positioning = layer.Positioning;
        float width = natural?.Width ?? positioning.Width;
        float height = natural?.Height ?? positioning.Height;
        bool autoWidth = false;
        bool autoHeight = false;
        if (layer.Size is CssValueList { Items: [var w, var h] })
        {
            float? sw = w is CssNumeric nw ? (float)nw.Resolve(style.Lengths, positioning.Width) : null;
            float? sh = h is CssNumeric nh ? (float)nh.Resolve(style.Lengths, positioning.Height) : null;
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
            float x = positioning.Width / size.Width;
            float y = positioning.Height / size.Height;
            float scale = fit.Name == "cover" ? Math.Max(x, y) : Math.Min(x, y);
            (width, height) = (size.Width * scale, size.Height * scale);
        }
        else
            (autoWidth, autoHeight) = (true, true);
        (string repeatX, string repeatY) = layer.Repeat is CssValueList { Items: [CssKeyword rx, CssKeyword ry] }
            ? (rx.Name, ry.Name)
            : ("repeat", "repeat");
        if (!(width > 0) || !(height > 0))
            return null;
        // Rounding one axis keeps the image's ratio through the other when that one is auto.
        float beforeX = width;
        float beforeY = height;
        if (repeatX == "round")
            width = Rounded(positioning.Width, width);
        if (repeatY == "round")
            height = Rounded(positioning.Height, height);
        if (natural is not null && repeatX == "round" && repeatY != "round" && autoHeight)
            height = beforeY * width / beforeX;
        if (natural is not null && repeatY == "round" && repeatX != "round" && autoWidth)
            width = beforeX * height / beforeY;
        if (!(width > 0) || !(height > 0) || !float.IsFinite(width) || !float.IsFinite(height))
            return null;
        (float left, float spacingX, bool tileX) = Axis(repeatX, layer.X, style, positioning.X, positioning.Width, width);
        (float top, float spacingY, bool tileY) = Axis(repeatY, layer.Y, style, positioning.Y, positioning.Height, height);
        return new BackgroundTiles(new DisplayRect(left, top, width, height), tileX, tileY, spacingX, spacingY);
    }

    private static float Rounded(float extent, float tile) => extent / Math.Max(1, MathF.Floor(extent / tile + 0.5f));

    private static (float Start, float Spacing, bool Repeats) Axis(
        string repeat,
        CssValue position,
        ComputedStyle style,
        float start,
        float extent,
        float tile
    )
    {
        if (repeat == "space")
        {
            int count = (int)MathF.Floor(extent / tile);
            if (count > 1)
                return (start, (extent - count * tile) / (count - 1), true);
        }
        float offset = position is CssNumeric numeric ? (float)numeric.Resolve(style.Lengths, extent - tile) : 0;
        return (start + offset, 0, repeat is "repeat" or "round");
    }

    private DisplayRect Viewport => new(0, 0, _layout.ViewportWidth, _layout.ViewportHeight);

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
            FontInfo font = _context.FontOf(container.Style);
            float advance = _context.AdvanceOf(font, "\u2026");
            Add(
                new TextRunItem(
                    container.Element,
                    "\u2026",
                    font.Handle,
                    container.PaintX + line.EllipsisX,
                    container.PaintY + line.Baseline,
                    [advance],
                    DisplayColor.Of(container.Style.Color).Over(_textBacking)
                )
                {
                    Shadows = container.Style.TextShadows(),
                }
            );
        }
    }

    private void PaintInlineChildren(LayoutBox container, List<LayoutBox> children, HtmlElement? element)
    {
        foreach (LayoutBox child in children)
        {
            if (child.IsOutOfFlow || IsLayer(child))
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

    // An inline box's fragments (start and end edges on its first and last), then its content.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PaintInlineBox(LayoutBox container, LayoutBox box, HtmlElement? parent)
    {
        ComputedStyle style = box.Style;
        List<LayoutRect> fragments = box.Fragments ?? [];
        bool visible = style.IsVisible() && !box.IsAnonymous;
        BoxEdges border = style.BorderWidths();
        BoxEdges padding = style.PaddingEdges(container.ContentWidth);
        for (int i = 0; i < fragments.Count; i++)
        {
            DisplayRect rect = DisplayRect.Of(fragments[i].Offset(box.PaintX, box.PaintY));
            BoxRadii radii = style.RadiiOf(rect.Width, rect.Height);
            if (box.Element is { } element && style.TakesPointer() && !rect.IsEmpty)
                AddHit(new HitRegion(_items.Count, rect, radii, element));
            if (!visible)
                continue;
            PaintBox(box.Element, style, rect, radii, border, padding, i == 0, i == fragments.Count - 1);
            if (i == 0)
                AddOutline(box.Element, style, rect, radii);
        }
        DisplayColor outerBacking = _textBacking;
        _textBacking = TextBacking(box);
        PaintInlineChildren(container, box.Children, box.Element ?? parent);
        _textBacking = outerBacking;
    }

    // The fragments of the container's lines, by the text box they belong to; notes the atomic inlines an ellipsis hides.
    private Dictionary<LayoutBox, List<(LineBox Line, LineFragment Fragment)>> TextsOf(LayoutBox container)
    {
        if (_texts.TryGetValue(container, out var map))
            return map;
        map = new(ReferenceEqualityComparer.Instance);
        foreach (LineBox line in container.Lines ?? [])
        foreach (LineFragment fragment in line.Fragments)
        {
            if (fragment.Kind == LineFragmentKind.Atomic)
            {
                if (line.EllipsisAt >= 0 && fragment.Start >= line.EllipsisAt)
                    _afterEllipsis.Add(fragment.Box);
                continue;
            }
            if (!map.TryGetValue(fragment.Box, out var list))
                map[fragment.Box] = list = [];
            list.Add((line, fragment));
        }
        _texts[container] = map;
        return map;
    }

    private void PaintText(LayoutBox container, LayoutBox box, HtmlElement? parent)
    {
        HtmlElement? element = box.Node?.ParentNode as HtmlElement ?? parent;
        if (!TextsOf(container).TryGetValue(box, out var fragments) || container.Inline is not { } content)
            return;
        ComputedStyle style = box.Style;
        bool visible = style.IsVisible();
        bool hits = element is not null && style.TakesPointer();
        FontInfo font = _context.FontOf(style);
        float[] advances = container.PlacedAdvances ?? content.Advance;
        DisplayColor color = DisplayColor.Of(style.Color).Over(_textBacking);
        IReadOnlyList<TextShadow> shadows = style.TextShadows();
        Take((long)shadows.Count * BytesPerShadow);
        foreach ((LineBox line, LineFragment fragment) in fragments)
        {
            DisplayRect rect = DisplayRect.Of(fragment.Rect.Offset(box.PaintX, box.PaintY));
            if (hits && !rect.IsEmpty)
                AddHit(new HitRegion(_items.Count, rect, default, element!));
            if (!visible)
                continue;
            int end = line.EllipsisAt >= 0 ? Math.Min(fragment.End, line.EllipsisAt) : fragment.End;
            if (end <= fragment.Start)
                continue;
            float baseline = rect.Y + font.Ascent;
            string text;
            float[] run;
            int[]? offsets = null;
            if (fragment.Kind == LineFragmentKind.Hyphen)
            {
                text = "\u2010";
                run = [rect.Width];
            }
            else
            {
                text = Visible(content.Text, fragment.Start, end);
                run = advances[fragment.Start..end];
                offsets = content.Source[fragment.Start..end];
            }
            var item = new TextRunItem(element, text, font.Handle, rect.X, baseline, run, color)
            {
                Shadows = shadows,
                Node = offsets is null ? null : box.Node as HtmlTextNode,
                Offsets = offsets,
                LineTop = rect.Y,
                LineBottom = rect.Bottom,
            };
            float width = item.Width;
            AddDecorations(element, box, font, rect.X, baseline, width, over: true);
            Add(item, (long)text.Length * BytesPerCharacter);
            AddDecorations(element, box, font, rect.X, baseline, width, over: false);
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

    // Underlines and overlines go under the text, line-throughs over it (CSS Text Decoration 3 §2.3).
    private void AddDecorations(
        HtmlElement? element,
        LayoutBox box,
        FontInfo font,
        float x,
        float baseline,
        float width,
        bool over
    )
    {
        foreach (ComputedStyle decorating in box.Decorations)
        {
            foreach (string line in LineKeywords(decorating.Get(BoxStyles.TextDecorationLine)))
            {
                bool through = line == "line-through";
                if (through == over || line is not ("underline" or "overline" or "line-through"))
                    continue;
                float thickness = Thickness(decorating, font, through);
                float top = line switch
                {
                    "underline" => baseline + UnderlineOffset(decorating),
                    "overline" => baseline - font.Ascent,
                    _ => baseline - font.Ascent / 3 - AutoThickness(decorating) / 2,
                };
                Add(
                    new DecorationItem(
                        element,
                        new DisplayRect(x, top, width, thickness),
                        DecorationStyle(decorating.Keyword(PaintStyles.TextDecorationStyle)),
                        decorating.Color(PaintStyles.TextDecorationColor).Over(_textBacking)
                    )
                );
            }
        }
    }

    private static IEnumerable<string> LineKeywords(CssValue value)
    {
        if (value is CssKeyword keyword)
            yield return keyword.Name;
        else if (value is CssValueList list)
            foreach (CssValue item in list.Items)
                if (item is CssKeyword k)
                    yield return k.Name;
    }

    private static float Thickness(ComputedStyle style, FontInfo font, bool through)
    {
        if (style.Get(PaintStyles.TextDecorationThickness) is CssNumeric thickness)
            return Math.Max(1, (float)thickness.Resolve(style.Lengths, style.FontSize));
        if (style.Keyword(PaintStyles.TextDecorationThickness) == "from-font")
            return Math.Max(1, MathF.Round(through ? font.Metrics.StrikeoutThickness : font.Metrics.UnderlineThickness));
        return MathF.Floor(AutoThickness(style));
    }

    // Chrome's auto thickness, a tenth of the font size, whatever the font's own metrics say.
    private static float AutoThickness(ComputedStyle style) => Math.Max(1, (float)style.FontSize / 10);

    private static float UnderlineOffset(ComputedStyle style) =>
        style.Get(PaintStyles.TextUnderlineOffset) is CssNumeric offset
            ? MathF.Round((float)offset.Resolve(style.Lengths, style.FontSize))
            : Math.Max(1, MathF.Ceiling(AutoThickness(style) / 2));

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
            case ReplacedKind.Image when element?.GetAttributeValue("src") is { Length: > 0 } source:
                DisplayRect destination = content;
                if (_context.ImageSizes?.Invoke(element) is { Width: > 0, Height: > 0 } natural)
                    destination = ObjectFit(style, content, natural);
                FontInfo altFont = _context.FontOf(style);
                Add(
                    new ImageItem(element, source, destination, content, style.Interpolation())
                    {
                        ClipRadii = corners,
                        AltText = element.GetAttributeValue("alt"),
                        AltFont = altFont.Handle,
                        AltBaseline =
                            content.Y + MathF.Floor((altFont.LineHeight - altFont.Ascent - altFont.Descent) / 2) + altFont.Ascent,
                        AltColor = DisplayColor.Of(style.Color),
                    }
                );
                break;
            // An inline svg is drawn by the page's image store from its serialized subtree, over its content box.
            case ReplacedKind.Svg when element is not null:
                Add(new ImageItem(element, "", content, content, style.Interpolation()) { ClipRadii = corners });
                break;
            case ReplacedKind.MarkerSymbol:
                PaintSymbol(box);
                break;
            case ReplacedKind.TextField when element is not null && TypedFields.IsFile(element):
                PaintFileButton(element, style, content);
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
                DisplayRect fieldBounds = isSelect ? content with { Width = content.Width + padding.Right } : content;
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
                            UsesDarkScheme = style.UsesDarkScheme,
                            IsChecked = field?.IsChecked ?? element?.HasAttribute("checked") == true,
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
                    PaintFieldText(element!, box, content, text, field.Value.TextColor ?? DisplayColor.Of(style.Color));
                break;
        }
    }

    // A file input shows a button and, as a page never has a file to show, the words for none.
    private void PaintFileButton(HtmlElement element, ComputedStyle style, DisplayRect content)
    {
        FontInfo font = _context.FontOf(style);
        bool dark = style.UsesDarkScheme;
        bool disabled = FormStates.IsDisabled(element);
        DisplayColor Paint(string name)
        {
            DisplayColor color = DisplayColor.Of(CssSystemColor.ByName[name].Resolve(style.Color, dark));
            return disabled ? color with { A = color.A * DisabledOpacity } : color;
        }
        float baseline = content.Y + TypedFields.FileButtonEdge + font.Ascent;
        var button = new DisplayRect(
            content.X,
            content.Y,
            _context.AdvanceOf(font, TypedFields.FileButton) + 2 * TypedFields.FileButtonSide,
            font.NormalLineHeight + 2 * TypedFields.FileButtonEdge
        );
        var side = new BorderSide(2, BorderLineStyle.Outset, Paint("buttonborder"));
        _items.Add(new PushClipItem(element, content, default));
        Add(new FillItem(element, button, default, Paint("buttonface")));
        Add(new BorderItem(element, button, default, side, side, side, side));
        Add(
            FieldRun(element, font, TypedFields.FileButton, button.X + TypedFields.FileButtonSide, baseline, Paint("buttontext"))
        );
        float label = button.Right + TypedFields.FileButtonGap;
        AddFieldRun(FieldRun(element, font, TypedFields.NoFile, label, baseline, DisplayColor.Of(style.Color)));
        _items.Add(PopItem.Instance);
    }

    private const float DisabledOpacity = 0.3f;

    // Chrome's inset of a drop-down select's text from its content box.
    private const float SelectTextInset = 4;

    // A field's text in its font, clipped to its content box: one line centred in a text field or a select. A text area's
    // lines run from the top, moved by its scroll offset, and show through its padding.
    private void PaintFieldText(HtmlElement element, LayoutBox box, DisplayRect content, string text, DisplayColor color)
    {
        FontInfo font = _context.FontOf(box.Style);
        BoxEdges padding = box.Padding;
        float align = box.Style.FieldAlign();
        DisplayRect clip =
            box.Replaced == ReplacedKind.TextArea
                ? content.Inflate(padding.Top, padding.Right, padding.Bottom, padding.Left)
                : content;
        Add(new PushClipItem(element, clip, default));
        if (box.Replaced == ReplacedKind.TextArea)
        {
            float first = content.Y + MathF.Floor((font.LineHeight - font.Ascent - font.Descent) / 2) - box.ScrollY;
            FieldLines lines = _layout.LinesOf(box, text);
            int above = font.LineHeight > 0 ? (int)Math.Max(0, (clip.Y - content.Y + box.ScrollY) / font.LineHeight) : 0;
            for (int i = above; lines[i] is var (start, length); i++)
            {
                float top = first + i * font.LineHeight;
                if (top >= clip.Bottom)
                    break;
                if (length > 0)
                    AddFieldRun(
                        FieldRun(
                            element,
                            font,
                            text.Substring(start, length),
                            content.X,
                            top + font.Ascent,
                            color,
                            content.Width,
                            align
                        )
                    );
            }
        }
        else
        {
            float baseline = content.Y + MathF.Floor((content.Height - font.Ascent - font.Descent) / 2) + font.Ascent;
            bool arrow = ReplacedLayout.DrawsArrow(box);
            float x = content.X + (arrow ? SelectTextInset : 0);
            float room = content.Width - (arrow ? ReplacedLayout.SelectArrow : 0);
            AddFieldRun(FieldRun(element, font, text.ReplaceLineEndings(" "), x, baseline, color, room, align));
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
        FontInfo font = _context.FontOf(box.Style);
        list.RowHeight = ReplacedLayout.OptionHeight(font);
        int rows = Math.Max(1, (int)MathF.Round(content.Height / list.RowHeight));
        if (list.Selected >= 0)
            list.Top = Math.Clamp(list.Top, Math.Max(0, list.Selected - rows + 1), list.Selected);
        DisplayColor color = DisplayColor.Of(box.Style.Color);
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
                        box.Style.UsesDarkScheme ? ChosenOptionDark : ChosenOption
                    )
                );
            if (list.Labels[option].Length == 0)
                continue;
            float baseline = top + MathF.Floor((font.NormalLineHeight - font.Ascent - font.Descent) / 2) + font.Ascent;
            DisplayColor text = list.Disabled[option] ? color with { A = color.A / 2 } : color;
            AddFieldRun(FieldRun(element, font, list.Labels[option], content.X + OptionInset, baseline, text));
        }
        _items.Add(PopItem.Instance);
    }

    private void AddFieldRun(TextRunItem run) => Add(run, (long)run.Text.Length * BytesPerCharacter);

    // Room: the width the text is aligned in; the text that is wider starts at its left.
    private TextRunItem FieldRun(
        HtmlElement element,
        FontInfo font,
        string text,
        float x,
        float baseline,
        DisplayColor color,
        float room = 0,
        float align = 0
    )
    {
        float[] carets = new float[text.Length + 1];
        _context.Measurer.MeasureRun(font.Handle, text, carets, out _);
        float[] advances = new float[text.Length];
        for (int i = 0; i < text.Length; i++)
            advances[i] = carets[i + 1] - carets[i];
        if (align > 0)
            x += Math.Max(0, room - carets[text.AsSpan().TrimEnd(' ').Length]) * align;
        return new TextRunItem(element, text, font.Handle, x, baseline, advances, color);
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
            ListMarkers.DisclosureClosed => MarkerShape.DisclosureClosed,
            _ => null,
        };
        if (shape is not { } s)
            return;
        FontInfo font = _context.FontOf(box.Style);
        float baseline = box.PaintY + (box.Baseline ?? box.Height);
        DisplayRect bounds;
        if (ListMarkers.IsDisclosure(box))
            bounds = new DisplayRect(box.PaintX, baseline - box.Width, box.Width, box.Width);
        else
        {
            float size = Math.Max(1, box.Width - 2);
            float centre = baseline - font.Metrics.XHeight / 2;
            bounds = new DisplayRect(box.PaintX + 1, centre - size / 2, size, size);
        }
        Add(new MarkerItem(box.Element, bounds, s, DisplayColor.Of(box.Style.Color)));
    }
}
