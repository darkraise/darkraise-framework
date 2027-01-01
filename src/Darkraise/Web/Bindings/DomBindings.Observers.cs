using System.Globalization;
using Darkraise.Css.Cascade;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// ResizeObserver and IntersectionObserver: after a frame's animation callbacks the page is laid out and what is observed is
// measured, sizes first. Nothing is measured again until a layout, a style or a scroll offset changed.
internal sealed partial class DomBindings
{
    private readonly List<DomResizeObserver> _resizing = [];
    private readonly List<DomSightObserver> _sighting = [];
    private JsObject _resizePrototype = null!;
    private JsObject _resizeEntryPrototype = null!;
    private JsObject _resizeSizePrototype = null!;
    private JsObject _sightPrototype = null!;
    private JsObject _sightEntryPrototype = null!;

    // Something is observed that was not measured yet, or sizes changed that nobody was told of.
    private bool _mustMeasure;
    private bool _hasScrolled;
    private long _resizeObservers;
    private (DocumentLayout? Layout, StyleVersions Styles) _measured;

    private bool IsObserving => _resizing.Count > 0 || _sighting.Count > 0;

    private void AddObservers()
    {
        AddResizeObserver();
        AddSightObserver();
        AddMutationObserver();
    }

    // The function an observer calls.
    private static JsFunction ObserverCallback(ReadOnlySpan<JsValue> arguments, string type) =>
        arguments.Length == 0
            ? throw JsException.Type($"Failed to construct '{type}': 1 argument required, but only 0 present.")
            : arguments[0].ObjectOrNull as JsFunction
                ?? throw JsException.Type($"Failed to construct '{type}': parameter 1 is not of type 'Function'.");

    // A dictionary of options; null for none given.
    private static JsObject? Options(JsValue given, string refusal) =>
        given.IsNullish ? null : given.ObjectOrNull ?? throw JsException.Type(refusal);

    private static HtmlElement Observed(ReadOnlySpan<JsValue> arguments, string method, string type)
    {
        RequireArguments(arguments, 1, method, type);
        return (arguments[0].ObjectOrNull as DomNode)?.Node as HtmlElement
            ?? throw JsException.Type($"Failed to execute '{method}' on '{type}': parameter 1 is not of type 'Element'.");
    }

    // observe, unobserve and disconnect; `observed` holds the observers that have targets.
    private void ObserverMethods<T>(JsObject p, string type, List<T> observed, Action<T, HtmlElement, JsValue> observe)
        where T : DomObserver
    {
        Method(
            p,
            "observe",
            1,
            (realm, self, arguments) =>
            {
                T observer = ObserverThis<T>(self);
                HtmlElement target = Observed(arguments, "observe", type);
                bool isNew = !observer.HasTargets;
                observe(observer, target, Argument(arguments, 1));
                if (isNew)
                {
                    Heap.Allocate(IntPtr.Size);
                    Heap.Step(1 + observed.Count / 16);
                    int at = observed.Count;
                    while (at > 0 && observed[at - 1].Order > observer.Order)
                        at--;
                    observed.Insert(at, observer);
                }
                _mustMeasure = true;
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "unobserve",
            1,
            (realm, self, arguments) =>
            {
                T observer = ObserverThis<T>(self);
                observer.Unobserve(Observed(arguments, "unobserve", type));
                if (!observer.HasTargets)
                    Forget(observer);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "disconnect",
            0,
            (realm, self, _) =>
            {
                T observer = ObserverThis<T>(self);
                observer.Disconnect();
                Forget(observer);
                return JsValue.Undefined;
            }
        );

        void Forget(T observer)
        {
            Heap.Step(observed.Count);
            observed.Remove(observer);
        }
    }

    private static T ObserverThis<T>(JsValue self)
        where T : JsObject => self.ObjectOrNull as T ?? throw JsException.Type("Illegal invocation");

    private JsObject EntryInterface(string name, params ReadOnlySpan<string> members)
    {
        var p = new JsObject(Realm.ObjectPrototype);
        Interface(name, p, null, null);
        for (int i = 0; i < members.Length; i++)
        {
            int at = i;
            Getter(p, members[i], (_, self, _) => EntryThis(self, p).Values[at]);
        }
        return p;
    }

    private static DomEntry EntryThis(JsValue self, JsObject prototype) =>
        self.ObjectOrNull is DomEntry entry && ReferenceEquals(entry.Kind, prototype)
            ? entry
            : throw JsException.Type("Illegal invocation");

    // The step of a frame that measures (HTML §8.1.7.3).
    private void MeasureObserved(TimeSpan now)
    {
        if (!IsObserving || !IsRunnable)
        {
            _mustMeasure = _hasScrolled = false;
            return;
        }
        bool wasScrolled = _hasScrolled;
        _hasScrolled = false;
        bool isDue = _mustMeasure;
        _mustMeasure = false;
        DocumentLayout? layout = null;
        MeasureTask(() => layout = Page.Layout());
        if (layout is null || !IsRunnable)
            return;
        var state = (layout, Page.Styles.Versions);
        if (!isDue && !wasScrolled && state == _measured)
            return;
        // What the callbacks change is measured with the next frame, so this is kept before they run.
        _measured = state;
        if (_resizing.Count > 0)
            TellSizes(now);
        if (_sighting.Count > 0 && IsRunnable)
            TellSights(now);
    }

    // Measuring counts as the scripts' own time.
    private void MeasureTask(Action measure)
    {
        ScriptResult result = Engine.RunTask(() =>
        {
            measure();
            return JsValue.Undefined;
        });
        if (result.Error is { } error)
            Failed(error);
    }

    private void Tell(DomObserver observer, JsArray entries)
    {
        ScriptResult result = Engine.RunTask(() =>
            observer.Callback.Call(observer.AsValue(), [entries.AsValue(), observer.AsValue()])
        );
        if (result.Error is { } error)
            Failed(error);
        Checkpoint();
    }

    private void TraceObservers(HeapTracer tracer)
    {
        foreach (DomObserver observer in _resizing)
            tracer.Visit(observer);
        foreach (DomObserver observer in _sighting)
            tracer.Visit(observer);
        TraceMutations(tracer);
    }

    // ResizeObserver.

    private void AddResizeObserver()
    {
        JsObject p = _resizePrototype = new JsObject(Realm.ObjectPrototype);
        Interface(
            "ResizeObserver",
            p,
            null,
            static (realm, arguments, newTarget) =>
                new DomResizeObserver(
                    Realm.PrototypeFor(newTarget, Of(realm)._resizePrototype),
                    ObserverCallback(arguments, "ResizeObserver")
                )
                {
                    Order = ++Of(realm)._resizeObservers,
                }.AsValue(),
            length: 1
        );
        _resizeEntryPrototype = EntryInterface(
            "ResizeObserverEntry",
            "target",
            "contentRect",
            "contentBoxSize",
            "borderBoxSize",
            "devicePixelContentBoxSize"
        );
        _resizeSizePrototype = EntryInterface("ResizeObserverSize", "inlineSize", "blockSize");
        ObserverMethods(
            p,
            "ResizeObserver",
            _resizing,
            (observer, target, options) =>
            {
                string box = "content-box";
                if (
                    Options(
                        options,
                        "Failed to execute 'observe' on 'ResizeObserver': The provided value is not of type 'ResizeObserverOptions'."
                    )
                        ?.Get("box") is
                    { IsUndefined: false } given
                )
                    box = Text(Realm, given);
                if (box is not ("content-box" or "border-box" or "device-pixel-content-box"))
                    throw JsException.Type(
                        $"Failed to execute 'observe' on 'ResizeObserver': Failed to read the 'box' property from 'ResizeObserverOptions': The provided value '{RuntimeIssues.Cut(box)}' is not a valid enum value of type ResizeObserverBoxOptions."
                    );
                observer.Observe(target, box);
            }
        );
    }

    // Whether an element is in what a closed details element or content-visibility hides, which is laid out: nothing is told of its size, and it
    // is not in view.
    private static bool IsHidden(DocumentLayout layout, HtmlElement element)
    {
        for (HtmlElement? inner = element; inner is not null && FlatTree.Parent(inner) is { } outer; inner = outer)
        {
            Heap.Step();
            if (
                outer.LocalName == "details" && !outer.HasAttribute("open") && !IsFirstSummary(inner)
                || layout.HidesContentOf(outer)
            )
                return true;
        }
        return false;
    }

    private readonly record struct ElementSizes(LayoutRect Content, (float Width, float Height) Border);

    private static ElementSizes SizesOf(DocumentLayout layout, HtmlElement element)
    {
        if (layout.BoxOf(element) is not { } box)
            return layout.ShapeBox(element) is { } shape
                ? new ElementSizes(new LayoutRect(0, 0, shape.Width, shape.Height), (shape.Width, shape.Height))
                : default;
        return box.Kind is BoxKind.Inline or BoxKind.Text
            ? default
            : new ElementSizes(
                new LayoutRect(box.Padding.Left, box.Padding.Top, box.ContentWidth, box.ContentHeight),
                (box.Width, box.Height)
            );
    }

    private (double Width, double Height) DevicePixels(LayoutRect content)
    {
        double ratio = Page.DevicePixelRatio;
        return (Math.Round(content.Width * ratio), Math.Round(content.Height * ratio));
    }

    private static int DepthOf(HtmlElement element)
    {
        int depth = 0;
        for (HtmlElement? around = FlatTree.Parent(element); around is not null; around = FlatTree.Parent(around))
            depth++;
        Heap.Step(depth);
        return depth;
    }

    // Each round tells of sizes deeper in the document than the round before, so a callback that keeps resizing what it
    // observes cannot hold the frame; what is left waits for the next one.
    private void TellSizes(TimeSpan now)
    {
        TimeSpan until = now + Realm.Limits.TaskTimeout;
        int reached = -1;
        bool isLeft = false;
        while (IsRunnable)
        {
            isLeft = false;
            int shallowest = int.MaxValue;
            var due = new List<(DomResizeObserver Observer, JsArray Entries)>();
            bool isLate = Page.Now >= until;
            MeasureTask(() =>
            {
                if (Page.Layout() is not { } layout)
                    return;
                foreach (DomResizeObserver observer in _resizing)
                {
                    JsArray? entries = null;
                    foreach ((HtmlElement target, DomResizeObserver.Watch watch) in observer.Targets)
                    {
                        Heap.Step();
                        ElementSizes sizes = SizesOf(layout, target);
                        (double, double) size = watch.Box switch
                        {
                            "border-box" => sizes.Border,
                            "device-pixel-content-box" => DevicePixels(sizes.Content),
                            _ => (sizes.Content.Width, sizes.Content.Height),
                        };
                        if (size == watch.Size || IsHidden(layout, target))
                            continue;
                        int depth = DepthOf(target);
                        if (depth <= reached || isLate)
                        {
                            isLeft = true;
                            continue;
                        }
                        shallowest = Math.Min(shallowest, depth);
                        watch.Size = size;
                        entries ??= new JsArray(Realm.ArrayPrototype);
                        entries.Append(ResizeEntry(target, sizes));
                    }
                    if (entries is not null)
                        due.Add((observer, entries));
                }
            });
            if (due.Count == 0)
                break;
            reached = shallowest;
            foreach ((DomResizeObserver observer, JsArray entries) in due)
            {
                if (!IsRunnable)
                    return;
                Tell(observer, entries);
            }
        }
        if (!isLeft || !IsRunnable)
            return;
        _mustMeasure = true;
        // Not an error of a script: only the window hears it.
        Fire(
            null,
            EventInterface.Error,
            "error",
            bubbles: false,
            cancelable: true,
            ("message", "ResizeObserver loop completed with undelivered notifications."),
            ("filename", Page.Identity.Address),
            ("error", JsValue.Null)
        );
    }

    private JsValue ResizeEntry(HtmlElement target, ElementSizes sizes)
    {
        (double, double) device = DevicePixels(sizes.Content);
        return new DomEntry(
            _resizeEntryPrototype,
            [
                Wrap(target),
                Rect(sizes.Content),
                Sizes((sizes.Content.Width, sizes.Content.Height)),
                Sizes(sizes.Border),
                Sizes(device),
            ]
        ).AsValue();

        JsValue Sizes((double Width, double Height) size)
        {
            var list = new JsArray(
                Realm.ArrayPrototype,
                [new DomEntry(_resizeSizePrototype, [size.Width, size.Height]).AsValue()]
            );
            list.Restrict(freeze: true);
            return list.AsValue();
        }
    }

    // IntersectionObserver.

    private const string SightType = "IntersectionObserver";

    private void AddSightObserver()
    {
        JsObject p = _sightPrototype = new JsObject(Realm.ObjectPrototype);
        Interface(
            SightType,
            p,
            null,
            static (realm, arguments, newTarget) => Of(realm).NewSightObserver(arguments, newTarget),
            length: 1
        );
        _sightEntryPrototype = EntryInterface(
            "IntersectionObserverEntry",
            "time",
            "rootBounds",
            "boundingClientRect",
            "intersectionRect",
            "isIntersecting",
            "isVisible",
            "intersectionRatio",
            "target"
        );
        Getter(p, "root", static (realm, self, _) => Of(realm).Wrap(ObserverThis<DomSightObserver>(self).Root));
        Getter(p, "rootMargin", static (_, self, _) => MarginText(ObserverThis<DomSightObserver>(self).Margin));
        Getter(p, "scrollMargin", static (_, self, _) => MarginText(ObserverThis<DomSightObserver>(self).ScrollMargin));
        Getter(p, "thresholds", static (_, self, _) => ObserverThis<DomSightObserver>(self).Thresholds.AsValue());
        Getter(p, "delay", static (_, _, _) => 0);
        Getter(p, "trackVisibility", static (_, _, _) => false);
        ObserverMethods(p, SightType, _sighting, static (observer, target, _) => observer.Observe(target));
        Method(
            p,
            "takeRecords",
            0,
            static (realm, self, _) =>
                (ObserverThis<DomSightObserver>(self).Take() ?? new JsArray(realm.ArrayPrototype)).AsValue()
        );
    }

    private JsValue NewSightObserver(ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        const string Failed = $"Failed to construct '{SightType}': ";
        JsFunction callback = ObserverCallback(arguments, SightType);
        HtmlNode? root = null;
        SightMargin[] margin = new SightMargin[4];
        SightMargin[] scrollMargin = new SightMargin[4];
        double[] thresholds = [0];
        if (
            Options(Argument(arguments, 1), $"{Failed}The provided value is not of type 'IntersectionObserverInit'.") is
            { } options
        )
        {
            JsValue given = options.Get("root");
            if (!given.IsNullish)
                root = (given.ObjectOrNull as DomNode)?.Node is { } node and (HtmlElement or HtmlDocument)
                    ? node
                    : throw JsException.Type(
                        $"{Failed}Failed to read the 'root' property from 'IntersectionObserverInit': The provided value is not of type '(Document or Element)'."
                    );
            margin = Margin("rootMargin");
            scrollMargin = Margin("scrollMargin");
            if (options.Get("threshold") is { IsUndefined: false } list)
                thresholds = ReadThresholds(list);

            SightMargin[] Margin(string name) =>
                options.Get(name) is { IsUndefined: false } text ? ReadMargin(Text(Realm, text), name) : new SightMargin[4];
        }
        var frozen = new JsArray(Realm.ArrayPrototype, [.. thresholds.Select(threshold => (JsValue)threshold)]);
        frozen.Restrict(freeze: true);
        return new DomSightObserver(Realm.PrototypeFor(newTarget, _sightPrototype), callback)
        {
            Root = root,
            Margin = margin,
            ScrollMargin = scrollMargin,
            Levels = thresholds,
            Thresholds = frozen,
        }.AsValue();
    }

    private double[] ReadThresholds(JsValue given)
    {
        var levels = new List<double>();
        if (given.ObjectOrNull is { } list && list.Get(Realm.SymbolIterator).ObjectOrNull is JsFunction iterate)
            IteratorRecord.From(Realm, given, iterate).ForEach(Add);
        else
            Add(given);
        levels.Sort();
        return levels.Count == 0 ? [0] : [.. levels];

        void Add(JsValue value)
        {
            // Kept as a float, which scripts see.
            double level = (float)Operations.ToNumber(Realm, value);
            if (!double.IsFinite(level))
                throw JsException.Type(
                    $"Failed to construct '{SightType}': Failed to read the 'threshold' property from 'IntersectionObserverInit': The provided double value is non-finite."
                );
            if (level is < 0 or > 1)
                throw JsException.Range($"Failed to construct '{SightType}': Threshold values must be numbers between 0 and 1");
            Heap.Allocate(sizeof(double));
            levels.Add(level);
        }
    }

    // One to four lengths in whole pixels or percentages, as margin has them: top, right, bottom and left.
    private SightMargin[] ReadMargin(string text, string name)
    {
        const string Blanks = " \t\n\f\r";
        Heap.StepText(text.Length);
        var read = new List<SightMargin>(4);
        ReadOnlySpan<char> rest = text.AsSpan().Trim(Blanks);
        while (!rest.IsEmpty)
        {
            if (read.Count == 4)
                throw Refused($"Extra text found at the end of {name}.");
            int end = rest.IndexOfAny(Blanks);
            ReadOnlySpan<char> part = end < 0 ? rest : rest[..end];
            rest = rest[part.Length..].TrimStart(Blanks);
            bool isPercent = part.EndsWith("%");
            if (!isPercent && !part.EndsWith("px", StringComparison.OrdinalIgnoreCase))
                throw Refused($"{name} must be specified in pixels or percent.");
            part = part[..^(isPercent ? 1 : 2)];
            if (
                part.EndsWith(".")
                || !double.TryParse(
                    part,
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                    CultureInfo.InvariantCulture,
                    out double value
                )
                || !double.IsFinite(value)
            )
                throw Refused($"{name} must be specified in pixels or percent.");
            read.Add(new SightMargin(isPercent ? value : Math.Floor(value), isPercent));
        }
        return read.Count switch
        {
            0 => new SightMargin[4],
            1 => [read[0], read[0], read[0], read[0]],
            2 => [read[0], read[1], read[0], read[1]],
            3 => [read[0], read[1], read[2], read[1]],
            _ => [.. read],
        };

        JsException Refused(string message) => Realm.DomException("SyntaxError", $"Failed to construct '{SightType}': {message}");
    }

    private static string MarginText(SightMargin[] margin) =>
        string.Join(' ', margin.Select(side => NumberFormatter.ToString(side.Value) + (side.IsPercent ? "%" : "px")));

    private void TellSights(TimeSpan now)
    {
        var due = new List<DomSightObserver>();
        MeasureTask(() =>
        {
            if (Page.Layout() is not { } layout)
                return;
            foreach (DomSightObserver observer in _sighting)
            {
                bool isTold = false;
                foreach (HtmlElement target in observer.Targets.Keys.ToArray())
                {
                    Heap.Step();
                    Sight sight = SightOf(layout, target, observer);
                    int level = sight.IsSeen ? observer.LevelOf(sight.Ratio) : 0;
                    if (level == observer.Targets[target])
                        continue;
                    observer.Targets[target] = level;
                    observer.Add(
                        Realm,
                        new DomEntry(
                            _sightEntryPrototype,
                            [
                                Milliseconds(now),
                                Rect(sight.Root),
                                Rect(sight.Target),
                                Rect(sight.Seen),
                                level > 0,
                                false,
                                (double)sight.Ratio,
                                Wrap(target),
                            ]
                        )
                    );
                    isTold = true;
                }
                if (isTold)
                    due.Add(observer);
            }
        });
        foreach (DomSightObserver observer in due)
        {
            if (!IsRunnable)
                return;
            if (observer.Take() is { } entries)
                Tell(observer, entries);
        }
    }

    // What an observer is told of a target: the boxes from the viewport's top left, and whether they meet, if at an edge alone.
    private readonly record struct Sight(LayoutRect Root, LayoutRect Target, LayoutRect Seen, bool IsSeen)
    {
        public float Ratio =>
            !IsSeen ? 0
            : Target.Width * Target.Height is > 0 and var area ? Math.Min(1, Seen.Width * Seen.Height / area)
            : 1;
    }

    // The part of a target that the clips between it and the root leave. Boxes are compared upright, as they bound what a
    // rotation makes of them.
    private static Sight SightOf(DocumentLayout layout, HtmlElement target, DomSightObserver observer)
    {
        if (layout.BorderBox(target) is not { } box || IsHidden(layout, target))
            return default;
        var root = observer.Root as HtmlElement;
        LayoutRect? seen = box;
        bool isBelow = root is null;
        LayoutBox? own = layout.BoxOf(target);
        // The chain of containing blocks: what is between an out-of-flow box and its own clips nothing of it.
        bool isEscaped = own is { IsOutOfFlow: true, ContainingBlock: null };
        LayoutBox? until = own?.IsOutOfFlow == true ? own.ContainingBlock : null;
        if (own is not null)
            seen = Meet(seen, PathClip(layout, target, own));
        for (HtmlElement? around = FlatTree.Parent(target); around is not null && !isEscaped; around = FlatTree.Parent(around))
        {
            Heap.Step();
            if (layout.BoxOf(around) is not { } outer)
                continue;
            if (until is not null && !ReferenceEquals(outer, until))
                continue;
            until = null;
            if (ReferenceEquals(around, root))
            {
                isBelow = true;
                break;
            }
            LayoutRect? clip = OverflowClip(layout, around, outer);
            if (clip is { } scrolled && outer.IsScrollContainer)
                clip = Widened(scrolled, observer.ScrollMargin);
            seen = Meet(Meet(seen, clip), PathClip(layout, around, outer));
            if (outer.IsOutOfFlow)
                (until, isEscaped) = (outer.ContainingBlock, outer.ContainingBlock is null);
        }
        if (!isBelow)
            return default;
        LayoutRect bounds;
        bool isScrolled = root is null;
        if (root is null)
            bounds = new LayoutRect(0, 0, layout.ViewportWidth, layout.ViewportHeight);
        else if (layout.BoxOf(root) is { } rootBox)
        {
            isScrolled = rootBox.IsScrollContainer;
            bounds = OverflowClip(layout, root, rootBox) is not null
                ? layout.Placed(root, PaddingBox(rootBox))
                : layout.BorderBox(root) ?? default;
        }
        else
            return default;
        bounds = Widened(bounds, observer.Margin);
        LayoutRect reach = isScrolled ? Widened(bounds, observer.ScrollMargin) : bounds;
        return Meet(seen, reach) is { } met ? new Sight(bounds, box, met, IsSeen: true) : new Sight(bounds, box, default, false);
    }

    private static LayoutRect Widened(LayoutRect box, SightMargin[] margin)
    {
        float left = margin[3].Of(box.Width);
        float top = margin[0].Of(box.Height);
        return new LayoutRect(
            box.X - left,
            box.Y - top,
            Math.Max(0, box.Width + left + margin[1].Of(box.Width)),
            Math.Max(0, box.Height + top + margin[2].Of(box.Height))
        );
    }

    // Two boxes' common part, which has no area where they only touch; null where they do not.
    private static LayoutRect? Meet(LayoutRect? one, LayoutRect? other)
    {
        if (one is not { } a || other is not { } b)
            return other is null ? one : null;
        float left = Math.Max(a.X, b.X);
        float top = Math.Max(a.Y, b.Y);
        float width = Math.Min(a.Right, b.Right) - left;
        float height = Math.Min(a.Bottom, b.Bottom) - top;
        return width < 0 || height < 0 ? null : new LayoutRect(left, top, width, height);
    }

    private static LayoutRect PaddingBox(LayoutBox box) =>
        new(
            box.PaintX + box.Border.Left,
            box.PaintY + box.Border.Top,
            Math.Max(0, box.Width - box.Border.Horizontal),
            Math.Max(0, box.Height - box.Border.Vertical)
        );

    private static LayoutRect? OverflowClip(DocumentLayout layout, HtmlElement element, LayoutBox box)
    {
        const float Far = 1 << 24;
        if (box.Kind == BoxKind.Inline)
            return null;
        bool clipsX = box.IsScrollContainer || box.Style.Keyword(BoxStyles.OverflowX) == "clip";
        bool clipsY = box.IsScrollContainer || box.Style.Keyword(BoxStyles.OverflowY) == "clip";
        if (!clipsX && !clipsY)
            return null;
        LayoutRect padding = PaddingBox(box);
        return layout.Placed(
            element,
            new LayoutRect(
                clipsX ? padding.X : -Far,
                clipsY ? padding.Y : -Far,
                clipsX ? padding.Width : 2 * Far,
                clipsY ? padding.Height : 2 * Far
            )
        );
    }

    private static LayoutRect? PathClip(DocumentLayout layout, HtmlElement element, LayoutBox box) =>
        box.ClipPathOf(element, new DisplayRect(box.PaintX, box.PaintY, box.Width, box.Height)) is not { Bounds: var bounds }
            ? null
        // An empty path shows nothing, not even an edge.
        : bounds.Width <= 0 || bounds.Height <= 0 ? new LayoutRect(float.MaxValue, float.MaxValue, 0, 0)
        : layout.Placed(element, new LayoutRect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
}

/// <summary>An entry of an observer, or a size in it: the values of its interface's members in order.</summary>
internal sealed class DomEntry : JsObject
{
    public DomEntry(JsObject prototype, JsValue[] values)
        : base(prototype)
    {
        Heap.Allocate((long)values.Length * Heap.ValueBytes);
        Kind = prototype;
        Values = values;
    }

    public JsObject Kind { get; }

    public JsValue[] Values { get; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add((long)Values.Length * Heap.ValueBytes);
        foreach (ref readonly JsValue value in Values.AsSpan())
            tracer.Visit(value);
    }
}

/// <summary>An observer of elements: its callback, and its targets in the order they were given.</summary>
internal abstract class DomObserver(JsObject prototype, JsFunction callback) : JsObject(prototype)
{
    protected const int TargetBytes = Heap.ObjectBytes;

    public JsFunction Callback { get; } = callback;

    // Observers of sizes are told in the order they were made, the others, all 0, in the order they began to observe.
    public long Order { get; init; }

    public abstract bool HasTargets { get; }

    public abstract void Unobserve(HtmlElement target);

    public abstract void Disconnect();

    protected void Trace(HeapTracer tracer, IEnumerable<HtmlElement> targets)
    {
        base.Trace(tracer);
        tracer.Visit(Callback);
        foreach (HtmlElement target in targets)
        {
            tracer.Add(TargetBytes);
            DomBindings.TraceTree(tracer, target);
        }
    }
}

internal sealed class DomResizeObserver(JsObject prototype, JsFunction callback) : DomObserver(prototype, callback)
{
    // The box that is watched, and the size last told of; none before the first time.
    public sealed class Watch(string box)
    {
        public string Box { get; } = box;

        public (double Width, double Height) Size { get; set; } = (-1, -1);
    }

    public OrderedDictionary<HtmlElement, Watch> Targets { get; } = new(ReferenceEqualityComparer.Instance);

    public override bool HasTargets => Targets.Count > 0;

    public void Observe(HtmlElement target, string box)
    {
        if (Targets.TryGetValue(target, out Watch? known) && known.Box == box)
            return;
        Unobserve(target);
        Heap.Allocate(TargetBytes);
        Targets.Add(target, new Watch(box));
    }

    public override void Unobserve(HtmlElement target)
    {
        Heap.Step(1 + Targets.Count / 16);
        Targets.Remove(target);
    }

    public override void Disconnect() => Targets.Clear();

    internal override void Trace(HeapTracer tracer) => Trace(tracer, Targets.Keys);
}

/// <summary>A side of the margin around an observer's root.</summary>
internal readonly record struct SightMargin(double Value, bool IsPercent)
{
    // In whole pixels, as Chrome has it.
    public float Of(float length) => (float)(IsPercent ? Math.Truncate(Value * length / 100) : Value);
}

internal sealed class DomSightObserver(JsObject prototype, JsFunction callback) : DomObserver(prototype, callback)
{
    private JsArray? _records;

    // An element or the document; null for the viewport too.
    public HtmlNode? Root { get; init; }

    public required SightMargin[] Margin { get; init; }

    public required SightMargin[] ScrollMargin { get; init; }

    public required double[] Levels { get; init; }

    public required JsArray Thresholds { get; init; }

    // How many thresholds each target was at last; -1 before the first time.
    public OrderedDictionary<HtmlElement, int> Targets { get; } = new(ReferenceEqualityComparer.Instance);

    public override bool HasTargets => Targets.Count > 0;

    public void Observe(HtmlElement target)
    {
        if (Targets.TryAdd(target, -1))
            Heap.Allocate(TargetBytes);
    }

    public override void Unobserve(HtmlElement target)
    {
        Heap.Step(1 + Targets.Count / 16);
        Targets.Remove(target);
    }

    public override void Disconnect()
    {
        Targets.Clear();
        _records = null;
    }

    // A target below its first threshold does not intersect for the observer, as in Chrome.
    public int LevelOf(float ratio)
    {
        int level = 0;
        while (level < Levels.Length && (float)Levels[level] <= ratio)
            level++;
        return level;
    }

    public void Add(Realm realm, DomEntry entry) => (_records ??= new JsArray(realm.ArrayPrototype)).Append(entry.AsValue());

    // The entries nobody took yet; null for none.
    public JsArray? Take()
    {
        JsArray? taken = _records;
        _records = null;
        return taken;
    }

    internal override void Trace(HeapTracer tracer)
    {
        Trace(tracer, Targets.Keys);
        tracer.Visit(_records);
        tracer.Visit(Thresholds);
        if (Root is not null)
            DomBindings.TraceTree(tracer, Root);
    }
}
