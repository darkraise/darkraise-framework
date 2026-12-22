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
/// The listeners added to an event target, its on&lt;event&gt; handlers among them, in the order added (dispatch reads
/// them).
/// </summary>
internal sealed class EventListeners
{
    public List<EventListener> Items { get; } = [];

    public EventListener? Handler(string type)
    {
        Heap.Step(Items.Count);
        return Items.Find(listener => listener.IsHandler && listener.Type == type);
    }

    // Sets a handler to a callback or to an attribute's text, in its place when the target has one; neither removes it.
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
        if (handler is null)
        {
            Heap.Allocate(EventListener.Bytes);
            Items.Add(handler = new EventListener(type, null, false, false, false) { IsHandler = true });
        }
        (handler.Callback, handler.Source, handler.Element) = (callback, source, element);
    }

    public EventListener AddFirst(string type, string source, HtmlElement element)
    {
        Heap.Allocate(EventListener.Bytes);
        var handler = new EventListener(type, null, false, false, false)
        {
            IsHandler = true,
            Source = source,
            Element = element,
        };
        Items.Insert(0, handler);
        return handler;
    }

    public void Trace(HeapTracer tracer)
    {
        tracer.Add((long)Items.Count * EventListener.Bytes);
        foreach (EventListener listener in Items)
            tracer.Visit(listener.Callback);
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

    // An on<event> handler, of which a target has one for each event.
    public bool IsHandler { get; init; }

    // A handler attribute's text until it is compiled, and its element.
    public string? Source { get; set; }

    public HtmlElement? Element { get; set; }
}
