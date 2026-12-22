using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

/// <summary>
/// A NodeList or an HTMLCollection: its nodes as index properties. A live one rebuilds them when the document changed
/// since it last looked; a static one (querySelectorAll's) keeps those it was made with.
/// </summary>
internal sealed class DomList : JsObject
{
    private readonly DomBindings _dom;
    private readonly HtmlNode? _root;
    private readonly Func<HtmlNode, List<HtmlNode>>? _collect;
    private List<HtmlNode> _items;
    private long _version = -1;

    private DomList(
        JsObject prototype,
        DomBindings dom,
        HtmlNode? root,
        Func<HtmlNode, List<HtmlNode>>? collect,
        List<HtmlNode> items
    )
        : base(prototype)
    {
        _dom = dom;
        _root = root;
        _collect = collect;
        _items = items;
    }

    public static DomList Static(JsObject prototype, DomBindings dom, List<HtmlNode> items)
    {
        Heap.Allocate((long)items.Count * IntPtr.Size);
        return new DomList(prototype, dom, null, null, items);
    }

    // The nodes collect finds under root, found again whenever the document changed.
    public static DomList Live(JsObject prototype, DomBindings dom, HtmlNode root, Func<HtmlNode, List<HtmlNode>> collect) =>
        new(prototype, dom, root, collect, []);

    public List<HtmlNode> Items
    {
        get
        {
            if (_collect is not null && _version != _dom.Version)
            {
                List<HtmlNode> items = _collect(_root!);
                Heap.Allocate((long)items.Count * IntPtr.Size);
                _items = items;
                _version = _dom.Version;
            }
            return _items;
        }
    }

    public override bool MayHaveIndices => true;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add((long)_items.Count * IntPtr.Size);
        if (_root is not null)
            DomBindings.TraceTree(tracer, _root);
        foreach (HtmlNode node in _items)
            DomBindings.TraceTree(tracer, node);
    }

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (key.TryGetIndex(out uint index))
        {
            List<HtmlNode> items = Items;
            if (index < items.Count)
            {
                descriptor = PropertyDescriptor.Data(
                    _dom.Wrap(items[(int)index]),
                    PropertyFlags.Enumerable | PropertyFlags.Configurable
                );
                return true;
            }
        }
        return base.TryGetOwnProperty(key, out descriptor);
    }

    // Index properties belong to the list: a script cannot define or delete one.
    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor) =>
        !key.TryGetIndex(out _) && base.DefineOwnProperty(key, descriptor);

    public override bool Delete(in PropertyKey key) => key.TryGetIndex(out uint index) ? index >= Items.Count : base.Delete(key);

    public override void CollectOwnKeys(List<PropertyKey> keys) =>
        OrderKeys(keys, Enumerable.Range(0, Items.Count).Select(i => (uint)i), null);
}

/// <summary>
/// The listeners added to an event target, its on&lt;event&gt; handlers among them, by event type and in the order added.
/// </summary>
internal sealed class EventListeners
{
    private readonly Dictionary<string, List<EventListener>> _byType = new(StringComparer.Ordinal);

    // The listeners of a type, or null for none.
    public List<EventListener>? Of(string type) => _byType.GetValueOrDefault(type);

    public EventListener? Find(string type, JsObject callback, bool capture) =>
        Search(
            type,
            listener => !listener.IsHandler && listener.Capture == capture && ReferenceEquals(listener.Callback, callback)
        );

    public EventListener? Handler(string type) => Search(type, static listener => listener.IsHandler);

    private EventListener? Search(string type, Predicate<EventListener> match)
    {
        if (Of(type) is not { } listeners)
            return null;
        Heap.Step(listeners.Count);
        return listeners.Find(match);
    }

    public void Add(EventListener listener, bool first = false)
    {
        Heap.Allocate(EventListener.Bytes);
        if (!_byType.TryGetValue(listener.Type, out List<EventListener>? listeners))
        {
            Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(listener.Type.Length));
            _byType[listener.Type] = listeners = [];
        }
        if (first)
            listeners.Insert(0, listener);
        else
            listeners.Add(listener);
    }

    // A dispatch that already listed the listener skips it.
    public void Remove(EventListener listener)
    {
        listener.IsRemoved = true;
        if (Of(listener.Type) is not { } listeners)
            return;
        Heap.Step(listeners.Count);
        listeners.Remove(listener);
        if (listeners.Count == 0)
            _byType.Remove(listener.Type);
    }

    // Sets a handler to a callback or to an attribute's text, in its place when the target has one; neither empties it.
    public void SetHandler(string type, JsObject? callback, string? source, HtmlElement? element)
    {
        EventListener? handler = Handler(type);
        if (callback is null && source is null && element is null)
        {
            // A handler set to null stays, empty, so that the attribute it had does not come back.
            if (handler is not null)
                (handler.Callback, handler.Source) = (null, null);
            return;
        }
        if (handler is { Callback: null, Source: null })
        {
            // An empty one hears nothing: set again, it is the newest listener.
            Remove(handler);
            handler = null;
        }
        if (handler is null)
            Add(handler = new EventListener(type, null, false, false, false) { IsHandler = true });
        (handler.Callback, handler.Source, handler.Element) = (callback, source, element);
    }

    public EventListener AddFirst(string type, string source, HtmlElement element)
    {
        var handler = new EventListener(type, null, false, false, false)
        {
            IsHandler = true,
            Source = source,
            Element = element,
        };
        Add(handler, first: true);
        return handler;
    }

    public void Trace(HeapTracer tracer)
    {
        foreach ((string type, List<EventListener> listeners) in _byType)
        {
            tracer.Add(Heap.ObjectBytes + (long)listeners.Count * EventListener.Bytes);
            tracer.VisitReference(type);
            foreach (EventListener listener in listeners)
                tracer.Visit(listener.Callback);
        }
    }
}

/// <summary>
/// An event target that is neither a node nor the window: a media query list, or what <c>new EventTarget()</c> makes.
/// </summary>
internal class ListenerTarget : JsObject
{
    public ListenerTarget(JsObject prototype)
        : base(prototype) => Heap.Allocate(EventListener.Bytes);

    public EventListeners Listeners { get; } = new();

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(EventListener.Bytes);
        Listeners.Trace(tracer);
    }
}

/// <summary>One listener: its event type, callback and options.</summary>
internal sealed class EventListener(string type, JsObject? callback, bool capture, bool once, bool passive)
{
    public const int Bytes = Heap.ObjectBytes + 24;

    public string Type { get; } = type;

    // Null for a handler that was set to null or whose text did not compile.
    public JsObject? Callback { get; set; } = callback;

    public bool Capture { get; } = capture;

    public bool Once { get; } = once;

    public bool Passive { get; } = passive;

    public bool IsRemoved { get; set; }

    // An on<event> handler, of which a target has one for each event.
    public bool IsHandler { get; init; }

    // A handler attribute's text until it is compiled, and its element.
    public string? Source { get; set; }

    public HtmlElement? Element { get; set; }
}
