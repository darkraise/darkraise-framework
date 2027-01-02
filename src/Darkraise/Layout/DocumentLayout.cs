using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Layout.Paging;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>
/// Lays out a styled document in a viewport: builds the box tree, lays out the root in the initial containing block,
/// and answers each element's border box (the union of its boxes' and fragments', as <c>getBoundingClientRect()</c>, at
/// the current scroll offsets) and the number of lines its own text runs over. Scrolling the page or a scroll container
/// moves the boxes without laying them out again.
/// </summary>
internal sealed class DocumentLayout
{
    // What the boxes of an element came to in the last walk that met one of them: the rectangle around them, null where they show
    // none, and its principal box, the first that is its own.
    private struct Place
    {
        internal int Walk;
        internal LayoutRect? Rect;
        internal LayoutBox? Principal;
    }

    // A layout that takes boxes over takes the places of what is in them from the one before it, which answers nothing then.
    private Dictionary<HtmlElement, Place> _places = new(ReferenceEqualityComparer.Instance);
    private Dictionary<HtmlElement, LayoutBox> _scrollers = new(ReferenceEqualityComparer.Instance);
    private int _walk;

    // Where the content of each positioned or transformed box collected so far is moved by scrolling and sticky offsets, and the
    // scroll container it scrolls in: what its out-of-flow descendants take.
    private Dictionary<LayoutBox, (float X, float Y, Scrollport Port)> _shifts = new(ReferenceEqualityComparer.Instance);

    private DocumentLayout(LayoutBox? root, float viewportWidth, float viewportHeight)
    {
        Root = root;
        ViewportWidth = viewportWidth;
        ViewportHeight = viewportHeight;
    }

    internal LayoutBox? Root { get; }

    // The modal dialogs' boxes, the lowest first, each after its backdrop's.
    internal IReadOnlyList<LayoutBox> TopLayer { get; private init; } = [];

    internal IReadOnlyList<LayoutIssue> Issues { get; private set; } = [];

    // What the pass resolved fonts and image sizes with; painting reads the same.
    internal LayoutContext? Context { get; private init; }

    private StyleEngine? Styles { get; init; }

    private HtmlDocument? Document { get; init; }

    private IReadOnlyList<HtmlElement> TopElements { get; init; } = [];

    // Boxes, text, lines or items of its display list were left out for their size.
    internal bool IsCut =>
        Issues.Any(issue => issue.Kind is LayoutIssueKind.ContentSize or LayoutIssueKind.LineSize or LayoutIssueKind.DisplaySize);

    private bool RunsScripts { get; init; }

    private long LinesTaken { get; set; }

    // What its boxes, text and lines are counted at.
    internal long HeldBytes => ContentTaken + LinesTaken;

    private long ContentTaken { get; init; }

    private bool ReadsListItems { get; init; }

    // Whether the next layout may take over what did not change since: it is whole, remembered what that needs, and nothing
    // has moved its boxes.
    internal bool IsReusable { get; private set; }

    // Whether boxes of it may be in a later layout: it is of no use where that one did not come to its end.
    internal bool IsTaken { get; private set; }

    internal float ViewportWidth { get; }

    internal float ViewportHeight { get; }

    // The page's scroll offset, and the size of the document's scrollable area (at least the viewport's).
    internal float ScrollX { get; private set; }

    internal float ScrollY { get; private set; }

    internal float ScrollWidth { get; private set; }

    internal float ScrollHeight { get; private set; }

    internal static DocumentLayout Run(
        HtmlDocument document,
        StyleEngine styles,
        ITextMeasurer measurer,
        ILineBreaker breaker,
        float viewportWidth,
        float viewportHeight,
        Func<HtmlElement, ImageSize?>? imageSizes = null,
        int maxBoxLayouts = LayoutLimits.MaxBoxLayouts,
        Func<HtmlElement, FieldPaint?>? fields = null,
        IReadOnlyList<HtmlElement>? topLayer = null,
        Func<CssUrl, HtmlElement?, ImageSize?>? backgroundSizes = null,
        LayoutBudget? budget = null,
        bool scripting = false,
        DocumentLayout? last = null,
        bool keeps = false,
        Func<HtmlElement, bool>? isBroken = null
    )
    {
        // What no element's font is known for, such as the root's own font size, follows the measurer's default one.
        FontLineMetrics metrics = measurer.GetMetrics(measurer.ResolveFont(new FontQuery(["sans-serif"], 16)));
        float normalLine =
            FontInfo.Rounded(metrics.Ascent, 1) + FontInfo.Rounded(metrics.Descent, 1) + FontInfo.Rounded(metrics.LineGap, 1);
        (double Ex, double Ch, double NormalLine) ratios = (metrics.XHeight / 16, metrics.ZeroAdvance / 16, normalLine / 16);
        if (styles.FontRatios != ratios)
            styles.FontRatios = ratios;
        if (!styles.MeasuresFontsWith(measurer))
            styles.MeasureFonts(measurer, font => LayoutContext.UnitsOf(font, measurer));
        styles.AllowsVertical = measurer.ShapesVertically;
        budget ??= new LayoutBudget(styles.Meter);
        for (int pass = 1; ; pass++)
        {
            DocumentLayout layout = last = Once();
            bool isLast = pass == LayoutLimits.MaxContainerPasses;
            if (!styles.HasContainers || !styles.Measured(element => Containment.SizeOf(layout.BoxOf(element)), isLast))
                return layout;
            if (isLast)
            {
                layout.Report(LayoutIssueKind.ContainerPasses, "");
                return layout;
            }
            StyleVersions made = styles.Versions;
            styles.Update();
            StyleVersions now = styles.Versions;
            if (now == made || now.Layout == made.Layout && layout.Restyle(now.Overflow != made.Overflow, budget))
                return layout;
            budget = budget.Renewed();
        }

        DocumentLayout Once() =>
            RunOnce(
                document,
                styles,
                measurer,
                breaker,
                viewportWidth,
                viewportHeight,
                imageSizes,
                maxBoxLayouts,
                fields,
                topLayer,
                backgroundSizes,
                budget,
                scripting,
                last,
                keeps,
                isBroken
            );
    }

    // The boxes of the last layout that nothing touched since; null where it is of no use.
    private LayoutReuse? TakeBoxes(
        HtmlDocument document,
        StyleEngine styles,
        float viewportWidth,
        float viewportHeight,
        IReadOnlyList<HtmlElement>? topLayer,
        bool scripting
    )
    {
        if (
            !IsReusable
            || Root is null
            || !ReferenceEquals(document, Document)
            || !ReferenceEquals(styles, Styles)
            || (document.IsQuirksMode, document.HasQuirkyLines) != (Context!.IsQuirky, Context.HasQuirkyLines)
            || (viewportWidth, viewportHeight, scripting) != (ViewportWidth, ViewportHeight, RunsScripts)
            || !TopElements.SequenceEqual(topLayer ?? [])
        )
            return null;
        IsReusable = false;
        foreach ((HtmlElement image, ImageSize? size) in Context.AskedImages)
        {
            styles.Meter?.Step(1);
            if (Context.ImageSizes?.Invoke(image) != size)
                styles.Touch(image);
        }
        foreach (((CssUrl picture, HtmlElement? origin), ImageSize? size) in Context.AskedPictures)
        {
            styles.Meter?.Step(1);
            if (Context.BackgroundSizes?.Invoke(picture, origin) != size)
                styles.Touch(origin);
        }
        foreach ((HtmlElement image, bool isBroken) in Context.AskedBroken)
        {
            styles.Meter?.Step(1);
            if (Context.IsBroken!(image) != isBroken)
                styles.Touch(image);
        }
        styles.Update();
        if (Context.Measurer is IPageTextMeasurer fonts)
            TouchFonts(fonts, styles);
        if (Context.Measurer is IPageTextMeasurer { HasMoved: true } moved)
            Settle(moved, styles);
        return styles.TakeTouched() is { } touched ? new LayoutReuse(Root, touched) : null;
    }

    // Lengths may be parts of the fonts that came.
    private static void Settle(IPageTextMeasurer fonts, StyleEngine styles)
    {
        if (!fonts.HasMoved)
            return;
        fonts.Settle();
        styles.FontsMoved();
        styles.Update();
    }

    // What is set in a font that came, or went, since is measured again.
    private void TouchFonts(IPageTextMeasurer fonts, StyleEngine styles)
    {
        if (!fonts.HasMoved)
            return;
        var known = new Dictionary<(CssValue, CssValue, CssValue, CssValue), bool>();
        var boxes = new Stack<(LayoutBox Box, HtmlElement? Element)>();
        foreach (LayoutBox box in TopLayer)
            boxes.Push((box, null));
        boxes.Push((Root!, null));
        while (boxes.TryPop(out (LayoutBox Box, HtmlElement? Element) at))
        {
            styles.Meter?.Step(1);
            HtmlElement? element = at.Box.Element ?? at.Element;
            ComputedStyle style = at.Box.Style;
            var key = (
                style.Get(BoxStyles.FontFamily),
                style.Get(BoxStyles.FontWeight),
                style.Get(BoxStyles.FontStyle),
                style.Get(BoxStyles.FontStretch)
            );
            if (!known.TryGetValue(key, out bool isMoved))
                known[key] = isMoved = fonts.IsMoved(LayoutContext.QueryOf(style));
            if (isMoved)
                styles.Touch(element);
            foreach (LayoutBox child in at.Box.Children)
                boxes.Push((child, element));
        }
    }

    private static DocumentLayout RunOnce(
        HtmlDocument document,
        StyleEngine styles,
        ITextMeasurer measurer,
        ILineBreaker breaker,
        float viewportWidth,
        float viewportHeight,
        Func<HtmlElement, ImageSize?>? imageSizes,
        int maxBoxLayouts,
        Func<HtmlElement, FieldPaint?>? fields,
        IReadOnlyList<HtmlElement>? topLayer,
        Func<CssUrl, HtmlElement?, ImageSize?>? backgroundSizes,
        LayoutBudget budget,
        bool scripting,
        DocumentLayout? last,
        bool keeps,
        Func<HtmlElement, bool>? isBroken
    )
    {
        LayoutReuse? boxes = last?.TakeBoxes(document, styles, viewportWidth, viewportHeight, topLayer, scripting);
        if (measurer is IPageTextMeasurer pageFonts)
        {
            // Its rules may name fonts.
            styles.Update();
            Settle(pageFonts, styles);
        }
        if (last is not null && boxes is { } reuse)
        {
            last.IsTaken = true;
            LayoutContext after = LayoutContext.After(last.Context!, budget);
            budget.TakeLines(last.LinesTaken);
            var over = new BoxTreeBuilder(
                styles,
                topLayer is { Count: > 0 } ? topLayer : null,
                scripting,
                budget,
                reuse,
                last.ReadsListItems,
                after.IsBroken is null ? null : after.IsShownBroken,
                after.PictureSizeOf
            );
            if (LayOut(over, after) is { } partial)
                return partial;
            budget = budget.Renewed();
        }
        if (keeps)
        {
            styles.Update();
            styles.TakeTouched();
        }
        var context = new LayoutContext(measurer, breaker, viewportWidth, viewportHeight)
        {
            Keeps = keeps,
            Budget = budget,
            ImageSizes = imageSizes,
            MaxBoxLayouts = maxBoxLayouts,
            Fields = fields,
            BackgroundSizes = backgroundSizes,
            IsBroken = isBroken,
            IsQuirky = document.IsQuirksMode,
            HasQuirkyLines = document.HasQuirkyLines,
        };
        return LayOut(
            new BoxTreeBuilder(
                styles,
                topLayer is { Count: > 0 } ? topLayer : null,
                scripting,
                budget,
                reuse: null,
                last?.ReadsListItems == true,
                context.IsBroken is null ? null : context.IsShownBroken,
                context.PictureSizeOf
            ),
            context
        )!;

        // Null where boxes were taken over and the layout is not the one that new boxes have.
        DocumentLayout? LayOut(BoxTreeBuilder builder, LayoutContext context)
        {
            bool isOver = context.Since != context.Pass;
            LayoutBox? root = builder.Build(document);
            if (isOver && builder.IsMisled)
                return null;
            context.Keeps &= !builder.HasFlows;
            context.IsVertical = builder.IsVertical;
            bool stand = true;
            if (root is not null)
            {
                // The lines of a vertical page are as long as the viewport is high.
                (float line, float height) = root.Flow.IsVertical
                    ? (viewportHeight, viewportWidth)
                    : (viewportWidth, viewportHeight);
                stand &= StyledHeights.Assign(root, height, context);
                foreach (LayoutBox box in builder.TopLayer)
                    stand &= StyledHeights.Assign(box, viewportHeight, context);
                if (!stand)
                    return null;
                BlockLayout.Layout(root, line, height, context, formattingRoot: true);
                root.X = root.Margin.Left;
                root.Y = root.Margin.Top;
                if (context.IsVertical)
                    VerticalFlow.TurnPage(root, context);
                Positioning.Run(root, context);
                foreach (LayoutBox box in builder.TopLayer)
                    Positioning.RunTop(box, context);
            }
            LayoutBudget budget = context.Budget;
            bool isCut = context.BudgetSpent || budget.IsContentCut || budget.AreLinesCut;
            if (isOver && (isCut || context.IsUnsettled))
                return null;
            var layout = new DocumentLayout(root, viewportWidth, viewportHeight)
            {
                Issues = builder.Issues,
                Context = context,
                Styles = styles,
                TopLayer = builder.TopLayer,
                Document = document,
                TopElements = topLayer ?? [],
                RunsScripts = scripting,
                LinesTaken = budget.LinesTaken,
                ContentTaken = budget.ContentTaken,
                ReadsListItems = builder.ReadsListItems,
                IsReusable = context.Keeps && !isCut && !builder.IsMisled && context.AskedCount <= LayoutLimits.MaxAskedImages,
                ScrollWidth = viewportWidth,
                ScrollHeight = viewportHeight,
            };
            if (root is not null)
            {
                if (isOver)
                    layout.LinesTaken -= layout.TakePlaces(last!);
                layout.MeasureOverflow(root, resetsScrolling: isOver);
            }
            if (context.BudgetSpent)
                layout.Report(LayoutIssueKind.LayoutBudget, "flex, grid or floats");
            if (budget.IsContentCut)
                layout.Report(LayoutIssueKind.ContentSize, "");
            if (budget.AreLinesCut)
                layout.Report(LayoutIssueKind.LineSize, "");
            return layout;
        }
    }

    // With resetsScrolling the scroll offsets of boxes of the last layout go, as new ones have none, and what stands where it did
    // is not walked again.
    private void MeasureOverflow(LayoutBox root, bool resetsScrolling = false)
    {
        LayoutRect area = ScrollableOverflow.Measure(root, ViewportWidth, ViewportHeight, asksAll: !resetsScrolling);
        double ratio = root.Style.Lengths.DevicePixelRatio;
        ScrollWidth = ScrollableOverflow.Length(ViewportWidth, area.Right, ratio);
        ScrollHeight = ScrollableOverflow.Length(ViewportHeight, area.Bottom, ratio);
        _resetsScrolling = resetsScrolling;
        Collect();
        _resetsScrolling = false;
    }

    // What stands where it did goes over; what the lines of the boxes that are gone were counted at comes back.
    private long TakePlaces(DocumentLayout last)
    {
        (_places, _scrollers, _shifts, _transformed, _walk) = (
            last._places,
            last._scrollers,
            last._shifts,
            last._transformed,
            last._walk
        );
        _isRebound = last._isRebound;
        (last._places, last._scrollers, last._shifts, last._transformed) = (
            new(ReferenceEqualityComparer.Instance),
            new(ReferenceEqualityComparer.Instance),
            new(ReferenceEqualityComparer.Instance),
            null
        );
        // The boxes that the last layout had and this one has not.
        long lines = 0;
        var gone = new Stack<LayoutBox>(last.TopLayer);
        gone.Push(last.Root!);
        while (gone.TryPop(out LayoutBox? box))
        {
            if (box.IsTakenOver)
            {
                box.IsTakenOver = false;
                continue;
            }
            lines += box.LineBytes + (box.Slices is { } slices ? ColumnLayout.BytesOf(slices.Count) : 0);
            _shifts.Remove(box);
            if (box.Element is { } element)
            {
                _places.Remove(element);
                _scrollers.Remove(element);
                _transformed?.Remove(element);
            }
            foreach (LayoutBox child in box.Children)
                gone.Push(child);
        }
        return lines;
    }

    // The boxes have other styles than when they were last walked, by which an inline one may count otherwise.
    private bool _isRebound;

    // Takes the styles of a restyle after which every box stays where it is: with movesOverflow what the boxes reach over
    // changed. False when the page has to be laid out all the same, and this layout is no longer of use.
    internal bool Restyle(bool movesOverflow, LayoutBudget budget)
    {
        if (Root is null || Styles is null || Context is null)
            return true;
        if (!new StyleRebinding(Styles, budget).Run(Root, TopLayer))
            return false;
        Context.ForgetStyles();
        // The boxes have the styles that the restyle touched their elements for.
        if (Context.Keeps)
            Styles.TakeTouched();
        _drawings.Clear();
        _drawingPoints = SvgDrawing.MaxPoints;
        _transformed = null;
        _isRebound = true;
        if (movesOverflow)
        {
            _scrollSizes.Clear();
            MeasureOverflow(Root);
        }
        return true;
    }

    private PageAxis _pageAxis;

    // How high all pages are together, or how wide where their lines are vertical; null when there are none.
    internal float? PagedHeight { get; private set; }

    // What all pages cover together, and the canvas with them.
    internal DisplayRect? PagedArea =>
        PagedHeight is { } height ? _pageAxis.RectOf(0, height, 0, _pageAxis.IsVertical ? ViewportHeight : ViewportWidth) : null;

    // Parts the document into pages, each as high as told, or as wide where its lines are vertical: its boxes move, and its
    // strips are the pages from then on.
    internal PageStack Paginate(PageStack pages)
    {
        if (Root is null || Context is null)
            return pages;
        IsReusable = false;
        pages.Axis = _pageAxis = new PageAxis(Root.Flow.Mode, ViewportWidth);
        if (_pageAxis.IsVertical)
            VerticalFlow.ToFrame(Root, Context);
        Paginator.Run(Root, pages, Context);
        if (_pageAxis.IsVertical)
            VerticalFlow.FromFrame(Root, Context);
        PagedHeight = pages.TopOf(pages.Count);
        MeasureOverflow(Root);
        return pages;
    }

    private void Report(LayoutIssueKind kind, string subject) => Issues = [.. Issues, new LayoutIssue(kind, subject)];

    // The display list of the current frame, at the current scroll offsets, cut short past `most` bytes.
    internal DisplayList Paint(long most = LayoutLimits.MaxDisplayBytes, bool whole = true)
    {
        DisplayList frame = DisplayListBuilder.Build(this, most, whole);
        if (frame.Cut == DisplayListCut.Size && Issues.All(issue => issue.Kind != LayoutIssueKind.DisplaySize))
            Report(LayoutIssueKind.DisplaySize, "");
        return frame;
    }

    // The element's border box from the viewport's top left, or the box of a shape of an inline svg; null for one with no box.
    internal LayoutRect? BorderBox(HtmlElement element)
    {
        HtmlElement holder = element;
        if (UntransformedBox(element) is not { } rect)
        {
            if (SvgAround(element) is not { Element: { } svg } around || DrawingOf(around)?.BoxOf(element) is not { } shape)
                return null;
            holder = svg;
            rect = shape.Offset(around.PaintX + around.ContentLeft, around.PaintY + around.ContentTop);
        }
        _transformed ??= Transformed();
        return _transformed.Count == 0 ? rect : Transform(holder, rect);
    }

    // A rectangle of an element's own box as its transforms and those around it leave it, upright.
    internal LayoutRect Placed(HtmlElement element, LayoutRect rect)
    {
        _transformed ??= Transformed();
        return _transformed.Count == 0 ? rect : Transform(element, rect);
    }

    // The box of the inline svg an element is a part of; null for any other.
    internal LayoutBox? SvgAround(HtmlElement element)
    {
        for (HtmlElement? e = FlatTree.Parent(element); e is not null; e = FlatTree.Parent(e))
            if (UntransformedBox(e) is not null)
                return e.LocalName == "svg" && BoxOf(e) is { Replaced: ReplacedKind.Svg } box ? box : null;
        return null;
    }

    private readonly Dictionary<LayoutBox, SvgDrawing> _drawings = new(ReferenceEqualityComparer.Instance);
    private int _drawingPoints = SvgDrawing.MaxPoints;

    // The shapes of an inline svg, read when they are first asked for.
    internal SvgDrawing? DrawingOf(LayoutBox svg)
    {
        if (svg.Element is not { } element || Styles is null)
            return null;
        if (!_drawings.TryGetValue(svg, out SvgDrawing? drawing))
        {
            _drawings[svg] = drawing = new SvgDrawing(element, Styles, svg.ContentWidth, svg.ContentHeight, _drawingPoints);
            _drawingPoints = Math.Max(0, _drawingPoints - drawing.Cost);
        }
        return drawing;
    }

    // The box of an element's shapes in its own units, for an svg or a part of one; null for any other.
    internal LayoutRect? ShapeBox(HtmlElement element) =>
        (BoxOf(element) is { Replaced: ReplacedKind.Svg } own ? own : SvgAround(element)) is { } svg
            ? DrawingOf(svg)?.OwnBoxOf(element)
            : null;

    // The boxes a transform applies to (block-level and atomic ones, CSS Transforms 1 §3), found once for the
    // styles the boxes have.
    private Dictionary<HtmlElement, ComputedStyle>? _transformed;

    private Dictionary<HtmlElement, ComputedStyle> Transformed()
    {
        var found = new Dictionary<HtmlElement, ComputedStyle>(ReferenceEqualityComparer.Instance);
        if (Root is null)
            return found;
        var pending = new Stack<LayoutBox>(TopLayer);
        pending.Push(Root);
        while (pending.TryPop(out LayoutBox? box))
        {
            if (TransformOf(box) is { } style)
                found[box.Element!] = style;
            foreach (LayoutBox child in box.Children)
                pending.Push(child);
        }
        return found;
    }

    private static ComputedStyle? TransformOf(LayoutBox box) =>
        box.Element is not null && !box.IsAnonymous && box.Kind != BoxKind.Inline && box.Style.HasTransform() ? box.Style : null;

    // The bounding box of a rect under the transforms of an element and its ancestors, the innermost first, each about
    // its element's untransformed border box.
    private LayoutRect Transform(HtmlElement element, LayoutRect rect)
    {
        Vector2[] corners =
        [
            new(rect.X, rect.Y),
            new(rect.Right, rect.Y),
            new(rect.X, rect.Bottom),
            new(rect.Right, rect.Bottom),
        ];
        for (HtmlElement? ancestor = element; ancestor is not null; ancestor = FlatTree.Parent(ancestor))
        {
            if (_transformed!.TryGetValue(ancestor, out ComputedStyle? style) && UntransformedBox(ancestor) is { } box)
            {
                Matrix3x2 matrix = style.TransformOf(box.X, box.Y, box.Width, box.Height);
                for (int i = 0; i < corners.Length; i++)
                    corners[i] = Vector2.Transform(corners[i], matrix);
            }
            // The transforms around a modal dialog's element do not reach it.
            if (InTopLayer(ancestor))
                break;
        }
        float left = corners.Min(c => c.X),
            top = corners.Min(c => c.Y);
        return new LayoutRect(left, top, corners.Max(c => c.X) - left, corners.Max(c => c.Y) - top);
    }

    private bool InTopLayer(HtmlElement element)
    {
        foreach (LayoutBox box in TopLayer)
            if (ReferenceEquals(box.Element, element))
                return true;
        return false;
    }

    // The element's border box before any transform, which offsetWidth and offsetLeft read.
    internal LayoutRect? UntransformedBox(HtmlElement element) => _places.GetValueOrDefault(element).Rect;

    // The element's boxes as they are placed before any transform: one for each line an inline element is on.
    internal IEnumerable<LayoutRect> PartsOf(HtmlElement element) =>
        BoxOf(element) switch
        {
            { Kind: BoxKind.Inline } inline => (inline.Fragments ?? []).Select(rect => rect.Offset(inline.PaintX, inline.PaintY)),
            { IsAnnotation: true, Fragments: not null } annotation => annotation.AnnotationParts,
            { } => UntransformedBox(element) is { } rect ? [rect] : [],
            null => [],
        };

    // Whether content-visibility leaves out what is in an element.
    internal bool HidesContentOf(HtmlElement element) =>
        BoxOf(element) is { IsAnonymous: false } box && Containment.HidesContent(box);

    // The element's principal box, or null for one without (display: none or contents).
    internal LayoutBox? BoxOf(HtmlElement element) => _places.GetValueOrDefault(element).Principal;

    private readonly Dictionary<LayoutBox, (float Width, float Height)> _scrollSizes = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<LayoutBox, FieldLines> _areaLines = new(ReferenceEqualityComparer.Instance);

    // The lines of the text a text area shows, found once for a text.
    internal FieldLines LinesOf(LayoutBox area, string text, ComputedStyle? style = null)
    {
        style ??= area.Style;
        if (!_areaLines.TryGetValue(area, out FieldLines? lines) || !lines.IsOf(text, style))
            _areaLines[area] = lines = new FieldLines(Context!, area, style, text);
        return lines;
    }

    // A text area's own text, which its placeholder is not.
    private string AreaText(LayoutBox area) =>
        area.Element is { } element && Context?.Fields?.Invoke(element) is { IsPlaceholder: false, Text: { } text } ? text : "";

    // Whether the lines of a text area's text are known, all of them.
    internal bool IsMeasured(LayoutBox area) =>
        _areaLines.TryGetValue(area, out FieldLines? lines) && lines.IsComplete && lines.IsOf(AreaText(area), area.Style);

    // Where the line that holds a place in a text area's text stands in what it scrolls over, the padding at either end with
    // the first and the last line.
    internal (float Top, float Bottom) LineAt(LayoutBox area, int place)
    {
        FieldLines lines = LinesOf(area, AreaText(area));
        int line = lines.LineOf(place);
        float top = area.Padding.Top + line * lines.LineHeight;
        return (line == 0 ? 0 : top, top + lines.LineHeight + (line == lines.Count - 1 ? area.Padding.Bottom : 0));
    }

    // What scrollWidth and scrollHeight read: a scroll container's scrollable area, any other box's content where it
    // passes its padding box, a text area's lines.
    internal (float Width, float Height) ScrollSizeOf(LayoutBox box)
    {
        if (box.Replaced == ReplacedKind.TextArea)
        {
            FieldLines lines = LinesOf(box, AreaText(box));
            float bottom = lines.Count * lines.LineHeight + box.Padding.Vertical;
            return (box.ClientWidth, ScrollableOverflow.Length(box.ClientHeight, bottom, box.Style.Lengths.DevicePixelRatio));
        }
        if (box.IsScrollContainer)
            return (box.ScrollWidth, box.ScrollHeight);
        if (!_scrollSizes.TryGetValue(box, out (float, float) size))
            _scrollSizes[box] = size = ScrollableOverflow.SizeOf(box);
        return size;
    }

    // The element's box, with its scroll offset, when it is a scroll container or a text area; null otherwise.
    internal LayoutBox? ScrollerOf(HtmlElement element) => _scrollers.GetValueOrDefault(element);

    // The number of distinct lines the element's own text nodes have fragments on; 0 without such text.
    internal int LineCount(HtmlElement element)
    {
        var tops = new HashSet<int>();
        var pending = new Stack<LayoutBox>(TopLayer);
        if (Root is not null)
            pending.Push(Root);
        while (pending.TryPop(out LayoutBox? box))
        {
            if (
                box is { Kind: BoxKind.Text, Node: { } text, Fragments: { } fragments }
                && ReferenceEquals(FlatTree.Parent(text), element)
                && !string.IsNullOrWhiteSpace(box.Text)
            )
                foreach (LayoutRect fragment in fragments)
                    if (fragment.Width > 0 && fragment.Height > 0)
                        tops.Add((int)Math.Round((box.Flow.IsVertical ? fragment.X + box.PaintX : fragment.Y + box.PaintY) * 4));
            foreach (LayoutBox child in box.Children)
                pending.Push(child);
        }
        return tops.Count;
    }

    /// <summary>
    /// Scrolls the page (element null or the root element), a scroll container or a text area to an offset, clamped to its
    /// scrollable area, as <c>scrollTo</c> does. False, with nothing changed, when the element is none of them.
    /// </summary>
    internal bool ScrollTo(HtmlElement? element, float x, float y)
    {
        if (!MoveTo(element, x, y))
            return false;
        // No box stands in a text area's text.
        if (element is null || ScrollerOf(element) is not { Replaced: ReplacedKind.TextArea })
            Collect();
        return true;
    }

    /// <summary>As <see cref="ScrollTo"/>, for one of several scrolls: <see cref="Moved"/> is called after the last.</summary>
    internal bool MoveTo(HtmlElement? element, float x, float y)
    {
        if (Root is null)
            return false;
        if (element is null || ReferenceEquals(element, Root.Element))
        {
            ScrollX = Clamp(x, ScrollLimit(ScrollWidth, ViewportWidth));
            ScrollY = Clamp(y, ScrollLimit(ScrollHeight, ViewportHeight));
        }
        else if (_scrollers.TryGetValue(element, out LayoutBox? box))
        {
            (float width, float height) = ScrollSizeOf(box);
            box.ScrollX = Clamp(x, ScrollLimit(width, box.ClientWidth));
            box.ScrollY = Clamp(y, ScrollLimit(height, box.ClientHeight));
        }
        else
            return false;
        return true;
    }

    /// <summary>Places the boxes by the offsets that <see cref="MoveTo"/> set.</summary>
    internal void Moved()
    {
        if (Root is not null)
            Collect();
    }

    // How far a view can be scrolled over an area: as in Chrome, what is between their lengths in whole device pixels.
    internal float ScrollLimit(float area, float view)
    {
        double ratio = Root!.Style.Lengths.DevicePixelRatio;
        return (float)(Math.Max(0, Whole(area * ratio) - Whole(view * ratio)) / ratio);
    }

    // As in Chrome, an offset is a whole number of device pixels: between two, boxes and text would round apart.
    private float Clamp(float value, float limit)
    {
        double ratio = Root!.Style.Lengths.DevicePixelRatio;
        return Math.Clamp((float)(Whole(value * ratio) / ratio), 0, limit);
    }

    private static double Whole(double pixels) => Math.Floor(pixels + 0.5);

    // Notes a box of an element as the walk meets it, with its rectangle where that is known by then.
    private void Meet(LayoutBox box, LayoutRect? rect, bool isPrincipal = true)
    {
        if (box.Element is not { } element)
            return;
        ref Place place = ref CollectionsMarshal.GetValueRefOrAddDefault(_places, element, out _);
        if (place.Walk != _walk)
        {
            place = new Place { Walk = _walk };
            _transformed?.Remove(element);
        }
        if (isPrincipal && box is { IsAnonymous: false, IsMarker: false })
            place.Principal ??= box;
        place.Rect = Join(place.Rect, rect);
        if (_transformed is not null && TransformOf(box) is { } style)
            _transformed[element] = style;
    }

    private Scrollport ViewportPort =>
        new(
            null,
            new LayoutRect(0, 0, ViewportWidth, ViewportHeight),
            new LayoutRect(-ScrollX, -ScrollY, ScrollWidth, ScrollHeight)
        );

    private bool _resetsScrolling;

    // A box that stands where it stood, with all that is in it as it was, is passed over.
    private bool _passesOver;

    // Whether what is in the box being walked stands relative to it wherever anything is scrolled to.
    private bool _isFixedIn;

    private void Collect()
    {
        _passesOver = _resetsScrolling && !_isRebound;
        _isRebound = false;
        if (!_passesOver)
        {
            _places.Clear();
            _shifts.Clear();
            _scrollers.Clear();
        }
        _walk++;
        Scrollport port = ViewportPort;
        LayoutBox root = Root!;
        LayoutRect initial = port.Area;
        Collect(root, 0, 0, ScrollX, ScrollY, initial, in port);
        foreach (LayoutBox box in TopLayer)
            CollectChild(box, 0, 0, 0, 0, initial, in port);
    }

    // The box at (originX + X - shiftX, originY + Y - shiftY): origin is where the coordinates of its X and Y start
    // with nothing scrolled, shift how far scrolling and sticky offsets have moved them; cb is its containing block's
    // content box (a sticky box's limit), port the scroll container it scrolls in.
    private void Collect(
        LayoutBox box,
        float originX,
        float originY,
        float shiftX,
        float shiftY,
        LayoutRect cb,
        in Scrollport port
    )
    {
        bool isFixedAround = _isFixedIn;
        if (!PaintAt(box, originX, originY, ref shiftX, ref shiftY, cb, in port, out LayoutRect rect))
            return;
        bool isSticky = box.Position == "sticky";
        isFixedAround &= !isSticky;
        if (box.Marker is { } marker)
            Collect(marker, originX + box.X, originY + box.Y, shiftX, shiftY, cb, in port);
        if (_resetsScrolling)
            (box.ScrollX, box.ScrollY) = (0, 0);
        if (box.Element is { } element && (box.IsScrollContainer || box.Replaced == ReplacedKind.TextArea))
            _scrollers[element] = box;
        // Scrolling the text of a text area walks no boxes.
        _isFixedIn &= (box.ScrollX, box.ScrollY) == (0, 0) && box.Replaced != ReplacedKind.TextArea;
        Scrollport inner = port;
        LayoutRect content = ChildLimit(box, rect, cb);
        if (box.IsScrollContainer)
            EnterScroller(box, rect, ref shiftX, ref shiftY, out inner, out content);
        KeepShift(box, shiftX, shiftY, in inner);
        float x = originX + box.X;
        float y = originY + box.Y;
        if (box.ChildrenInline)
            CollectInline(box.Children, x, y, shiftX, shiftY, content, in inner);
        else
            foreach (LayoutBox child in box.Children)
                CollectChild(child, x, y, shiftX, shiftY, content, in inner);
        box.IsPlaced = _isFixedIn && !isSticky;
        _isFixedIn &= isFixedAround;
    }

    // Collect's steps before the boxes in a box, out of its frame, which each level of a deep tree holds: first where the
    // box stands, false where it is passed over.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool PaintAt(
        LayoutBox box,
        float originX,
        float originY,
        ref float shiftX,
        ref float shiftY,
        LayoutRect cb,
        in Scrollport port,
        out LayoutRect rect
    )
    {
        rect = new LayoutRect(originX + box.X - shiftX, originY + box.Y - shiftY, box.Width, box.Height);
        if (_passesOver && box.IsPlaced && box.IsSettled && (box.PaintX, box.PaintY) == (rect.X, rect.Y))
            return false;
        _isFixedIn = true;
        if (box.Position == "sticky")
        {
            (box.StickyX, box.StickyY) = Sticky(box, rect, StickyMargin(box, cb), port.View, cb);
            rect = rect.Offset(box.StickyX, box.StickyY);
            shiftX -= box.StickyX;
            shiftY -= box.StickyY;
        }
        Meet(box, rect);
        (box.PaintX, box.PaintY) = (rect.X, rect.Y);
        foreach (LayoutRect part in box.AnnotationParts)
            Meet(box, part);
        if (box.Table is { } grid)
            foreach (TableColumnBox covered in grid.ColumnBoxes)
            {
                LayoutBox column = covered.Box;
                (column.PaintX, column.PaintY) = (rect.X + column.X, rect.Y + column.Y);
                Meet(column, new LayoutRect(column.PaintX, column.PaintY, column.Width, column.Height), isPrincipal: false);
            }
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void EnterScroller(
        LayoutBox box,
        LayoutRect rect,
        ref float shiftX,
        ref float shiftY,
        out Scrollport inner,
        out LayoutRect content
    )
    {
        shiftX += box.ScrollX;
        shiftY += box.ScrollY;
        float left = rect.X + box.Border.Left;
        float top = rect.Y + box.Border.Top;
        BoxEdges padding = box.Padding;
        inner = new Scrollport(
            box,
            new LayoutRect(left + padding.Left, top + padding.Top, box.ContentWidth, box.ContentHeight),
            new LayoutRect(
                left - box.ScrollX + padding.Left,
                top - box.ScrollY + padding.Top,
                Math.Max(0, box.ScrollWidth - padding.Horizontal),
                Math.Max(0, box.ScrollHeight - padding.Vertical)
            )
        );
        // A sticky child of the scroll container itself is held inside its whole scrollable area (Chrome).
        content = inner.Area;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void KeepShift(LayoutBox box, float shiftX, float shiftY, in Scrollport port)
    {
        if (Positioning.HoldsAbsolute(box))
            _shifts[box] = (shiftX, shiftY, port);
    }

    // The content box a box's sticky children are held in; a sticky cell is held inside its table's grid, which its
    // row and row group pass on. Out of Collect, whose frame each level of a deep tree holds.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static LayoutRect ChildLimit(LayoutBox box, LayoutRect rect, LayoutRect cb) =>
        box.Part switch
        {
            TablePart.Row or TablePart.RowGroup => cb,
            TablePart.Table => new(
                rect.X + box.ContentLeft,
                rect.Y + box.GridArea.Y + box.ContentTop,
                box.ContentWidth,
                Math.Max(0, box.GridArea.Height - box.Border.Vertical - box.Padding.Vertical)
            ),
            _ => new(rect.X + box.ContentLeft, rect.Y + box.ContentTop, box.ContentWidth, box.ContentHeight),
        };

    // An out-of-flow box moves with its containing block's content: a fixed box in the viewport with nothing.
    private void CollectChild(
        LayoutBox child,
        float originX,
        float originY,
        float shiftX,
        float shiftY,
        LayoutRect cb,
        in Scrollport port
    )
    {
        if (!child.IsOutOfFlow)
        {
            Collect(child, originX, originY, shiftX, shiftY, cb, in port);
            return;
        }
        if (child.ContainingBlock is { } block && _shifts.TryGetValue(block, out (float X, float Y, Scrollport Port) s))
            Collect(child, originX, originY, s.X, s.Y, cb, in s.Port);
        else if (child.Style.PositionScheme() == "fixed")
        {
            Scrollport viewport = ViewportPort;
            Collect(child, originX, originY, 0, 0, cb, in viewport);
        }
        else
        {
            Scrollport viewport = ViewportPort;
            Collect(child, originX, originY, ScrollX, ScrollY, cb, in viewport);
        }
    }

    // Inline-level boxes: fragments relative to the container's border box at (x - shiftX, y - shiftY).
    // Gives the rectangle around the inline boxes and texts among them, as an inline box around them without one of its own
    // takes it.
    private LayoutRect? CollectInline(
        List<LayoutBox> boxes,
        float x,
        float y,
        float shiftX,
        float shiftY,
        LayoutRect cb,
        in Scrollport port,
        bool isAsked = false
    )
    {
        LayoutRect? around = null;
        foreach (LayoutBox box in boxes)
        {
            switch (box.Kind)
            {
                case BoxKind.Inline:
                case BoxKind.LineBreak:
                    if (box.IsOutOfFlow)
                        goto default;
                    around = Join(around, InlineBox(box, x, y, shiftX, shiftY, cb, in port, isAsked));
                    break;
                case BoxKind.Text:
                    around = Join(around, TextBounds(box, x - shiftX, y - shiftY));
                    break;
                default:
                    CollectChild(box, x, y, shiftX, shiftY, cb, in port);
                    break;
            }
        }
        return around;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static LayoutRect? TextBounds(LayoutBox text, float x, float y)
    {
        (text.PaintX, text.PaintY) = (x, y);
        LayoutRect? around = null;
        foreach (LayoutRect fragment in text.Fragments ?? [])
            around = Join(around, fragment.Offset(x, y));
        return around;
    }

    private static LayoutRect? Join(LayoutRect? one, LayoutRect? other) =>
        one is not { } first ? other
        : other is not { } second ? one
        : first.UnionShown(second);

    private LayoutRect? InlineBox(
        LayoutBox box,
        float x,
        float y,
        float shiftX,
        float shiftY,
        LayoutRect cb,
        in Scrollport port,
        bool isAsked
    )
    {
        LayoutRect? own = PlaceInline(box, x, y, ref shiftX, ref shiftY, cb, in port);
        bool hasOwnBox = HasOwnBox(box);
        LayoutRect? inner = CollectInline(box.Children, x, y, shiftX, shiftY, cb, in port, isAsked: !hasOwnBox);
        return InlineBounds(box, own, inner, box.Flow.IsVertical ? cb.Height : cb.Width, hasOwnBox, isAsked);
    }

    // InlineBox's steps before and after the boxes in the box, out of its frame as Collect's are.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private LayoutRect? PlaceInline(
        LayoutBox box,
        float x,
        float y,
        ref float shiftX,
        ref float shiftY,
        LayoutRect cb,
        in Scrollport port
    )
    {
        LayoutRect? own = null;
        foreach (LayoutRect fragment in box.Fragments ?? [])
            own = Join(own, fragment);
        Meet(box, null);
        if (box.Position == "sticky" && own is { } whole)
        {
            _isFixedIn = false;
            (box.StickyX, box.StickyY) = Sticky(box, whole.Offset(x - shiftX, y - shiftY), default, port.View, cb);
            shiftX -= box.StickyX;
            shiftY -= box.StickyY;
        }
        (box.PaintX, box.PaintY) = (x - shiftX, y - shiftY);
        KeepShift(box, shiftX, shiftY, in port);
        return own?.Offset(x - shiftX, y - shiftY);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private LayoutRect? InlineBounds(LayoutBox box, LayoutRect? own, LayoutRect? inner, float line, bool hasOwnBox, bool isAsked)
    {
        if (own is not { } rect)
            return null;
        if (!hasOwnBox && !box.Children.Exists(child => child.Kind == BoxKind.Block && !child.IsOutOfFlow && !child.IsFloat))
            rect = inner is not { } shown || !box.IsWiderThanText ? inner ?? rect : Widened(shown, rect, box.Flow.IsVertical);
        if (box.Element is not null)
            Meet(box, rect);
        if (!hasOwnBox || !isAsked)
            return rect;
        // As in Chrome a box with margins counts with them, and then without its padding and borders above and below.
        ComputedStyle style = box.Style;
        bool isVertical = box.Flow.IsVertical;
        (int start, int end, int over, int under) = isVertical ? (0, 2, 1, 3) : (3, 1, 0, 2);
        (float before, float after) = (style.Margin(start, line) ?? 0, style.Margin(end, line) ?? 0);
        if (before == 0 && after == 0 && style.Margin(over, 1) is 0 or null && style.Margin(under, 1) is 0 or null)
            return rect;
        BoxEdges border = style.BorderWidths();
        BoxEdges padding = style.PaddingEdges(line);
        if (isVertical)
            return new LayoutRect(
                rect.X + border.Left + padding.Left,
                rect.Y - before,
                Math.Max(0, rect.Width - border.Horizontal - padding.Horizontal),
                Math.Max(0, rect.Height + before + after)
            );
        return new LayoutRect(
            rect.X - before,
            rect.Y + border.Top + padding.Top,
            Math.Max(0, rect.Width + before + after),
            Math.Max(0, rect.Height - border.Vertical - padding.Vertical)
        );
    }

    private static LayoutRect Widened(LayoutRect shown, LayoutRect own, bool isVertical)
    {
        LayoutRect whole = shown.Union(own);
        return isVertical ? shown with { Y = whole.Y, Height = whole.Height } : shown with { X = whole.X, Width = whole.Width };
    }

    // As in Chrome, an inline box that shows nothing of its own, and whose text is on the line of the boxes in it, is as high as
    // they are.
    private bool HasOwnBox(LayoutBox box)
    {
        ComputedStyle style = box.Style;
        return box.IsAnonymous
            || box.Children.Count == 0
            || box.Position is not ("static" or "")
            || style.BorderWidths() != default
            || style.PaddingEdges(1) != default
            || HasMargin(style)
            || !style.Color(PaintStyles.BackgroundColor).IsTransparent
            || style.Layers(PaintStyles.BackgroundImage).Any(image => image is not CssKeyword)
            || style.Get(PaintStyles.BoxShadow) is CssValueList
            || style.Keyword(PaintStyles.OutlineStyle) != "none"
            || style.OpacityOf() < 1
            || style.HasFilter()
            || style.HasMask()
            || style.HasClipPath()
            || style.BlendOf() != DisplayBlend.Normal
            || style.Keyword(PaintStyles.Isolation) == "isolate"
            || Containment.MayStack(style) && !Containment.MayTransform(style)
            || HoldsApart(box);
    }

    private static bool HasMargin(ComputedStyle style)
    {
        for (int side = 0; side < 4; side++)
            if (style.Margin(side, 1) != 0)
                return true;
        return false;
    }

    private bool HoldsApart(LayoutBox box)
    {
        foreach (LayoutBox child in box.Children)
            if (
                child.Kind == BoxKind.Atomic
                || child.Kind == BoxKind.Inline
                    && (!IsSetAlike(child.Style, box.Style) || child.Style.Keyword(BoxStyles.VerticalAlign) != "baseline")
            )
                return true;
        return false;
    }

    private bool IsSetAlike(ComputedStyle one, ComputedStyle other)
    {
        if (ReferenceEquals(one, other))
            return true;
        if (one.FontSize != other.FontSize || Context is not { } context)
            return false;
        (FontInfo first, FontInfo second) = (context.FontOf(one), context.FontOf(other));
        return first.Ascent == second.Ascent
            && first.Descent == second.Descent
            && first.Metrics.LineGap == second.Metrics.LineGap
            && first.LineHeight == second.LineHeight;
    }

    // What a margin takes of the container's width without being asked to holds a box in one from right to left back in no way.
    private static BoxEdges StickyMargin(LayoutBox box, LayoutRect cb) =>
        box.OuterFlow.IsVertical ? StickyMarginDown(box, cb.Height) : StickyMargin(box, cb.Width);

    // In vertical text it is the top and the bottom margin that fill a line.
    private static BoxEdges StickyMarginDown(LayoutBox box, float height) =>
        !box.IsAnonymous && box.Part is (TablePart.None or TablePart.Table)
            ? box.Margin with
            {
                Top = box.Style.Margin(0, height) ?? 0,
                Bottom = box.Style.Margin(2, height) ?? 0,
            }
            : box.Margin;

    private static BoxEdges StickyMargin(LayoutBox box, float width) =>
        box.OuterFlow.IsRightToLeft && !box.IsAnonymous && box.Part is (TablePart.None or TablePart.Table)
            ? box.Margin with
            {
                Left = box.Style.Margin(3, width) ?? 0,
                Right = box.Style.Margin(1, width) ?? 0,
            }
            : box.Margin;

    // A sticky box's offset (CSS Position 3 §3.4, in Chrome's order: right, left, bottom, top): each inset keeps the
    // border box inside the view rectangle, and the margin box stays inside its containing block's content box. In one whose
    // lines or blocks begin at the right the right inset comes after the left one, and has its way; so does the bottom one over
    // the top one where they begin at the bottom.
    private static (float Dx, float Dy) Sticky(LayoutBox stuck, LayoutRect box, BoxEdges margin, LayoutRect view, LayoutRect cb)
    {
        var limit = new LayoutRect(
            cb.X + margin.Left,
            cb.Y + margin.Top,
            cb.Width - margin.Horizontal,
            cb.Height - margin.Vertical
        );
        ComputedStyle style = stuck.Style;
        float dx = 0;
        float dy = 0;
        if (!stuck.OuterFlow.StartsAtRight)
            KeepRight(box);
        // Blocks beside each other are moved by both insets in turn.
        bool isVertical = stuck.OuterFlow.IsVertical;
        LayoutRect moved = isVertical ? box.Offset(dx, 0) : box;
        if (style.Inset(3, view.Width) is { } left)
            dx += Math.Min(Math.Max(0, view.X + left - moved.X), Math.Max(0, limit.Right - moved.Right));
        if (stuck.OuterFlow.StartsAtRight)
            KeepRight(box.Offset(dx, 0));
        if (!stuck.OuterFlow.StartsAtBottom)
            KeepBottom(box);
        moved = isVertical ? box.Offset(0, dy) : box;
        if (style.Inset(0, view.Height) is { } top)
            dy += Math.Min(Math.Max(0, view.Y + top - moved.Y), Math.Max(0, limit.Bottom - moved.Bottom));
        if (stuck.OuterFlow.StartsAtBottom)
            KeepBottom(box.Offset(0, dy));
        return (dx, dy);

        void KeepRight(LayoutRect at)
        {
            if (style.Inset(1, view.Width) is { } right)
                dx += Math.Max(Math.Min(0, view.Right - right - at.Right), Math.Min(0, limit.X - at.X));
        }

        void KeepBottom(LayoutRect at)
        {
            if (style.Inset(2, view.Height) is { } bottom)
                dy += Math.Max(Math.Min(0, view.Bottom - bottom - at.Bottom), Math.Min(0, limit.Y - at.Y));
        }
    }
}

/// <summary>
/// A scroll container as its scrolled boxes see it (null for the viewport): the rectangle sticky boxes stay inside (its
/// padding box less its padding) and its scrollable area less its padding, at its scroll offset, both from the
/// viewport's top left.
/// </summary>
internal readonly record struct Scrollport(LayoutBox? Box, LayoutRect View, LayoutRect Area);
