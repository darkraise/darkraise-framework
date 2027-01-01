using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

/// <summary>
/// A NodeList or an HTMLCollection: its nodes as index properties, and a collection's by id and name too. A live one
/// collects them again when what it reads of the document changed since it last looked; a static one (querySelectorAll's)
/// keeps those it was made with.
/// </summary>
internal sealed class DomList : JsObject
{
    // An entry of the names' table and the place of the element it names, about.
    private const int NameBytes = 48;

    private readonly DomBindings _dom;
    private readonly HtmlNode? _root;
    private readonly Func<HtmlNode, List<HtmlNode>>? _collect;
    private readonly Func<long>? _versionOf;
    private List<HtmlNode> _items;
    private long _version = -1;
    private Dictionary<string, (HtmlNode First, bool Several)>? _names;
    private long _namesVersion = -1;
    private Dictionary<string, DomList>? _groups;

    private DomList(JsObject prototype, DomBindings dom, List<HtmlNode> items)
        : base(prototype)
    {
        _dom = dom;
        _items = items;
    }

    private DomList(
        JsObject prototype,
        DomBindings dom,
        HtmlNode root,
        Func<HtmlNode, List<HtmlNode>> collect,
        Func<long> versionOf
    )
        : this(prototype, dom, [])
    {
        _root = root;
        _collect = collect;
        _versionOf = versionOf;
    }

    public static DomList Static(JsObject prototype, DomBindings dom, List<HtmlNode> items)
    {
        Heap.Allocate((long)items.Count * IntPtr.Size);
        return new DomList(prototype, dom, items);
    }

    // The nodes collect finds under root, found again whenever version gives another number.
    public static DomList Live(
        JsObject prototype,
        DomBindings dom,
        HtmlNode root,
        Func<HtmlNode, List<HtmlNode>> collect,
        Func<long> version
    ) => new(prototype, dom, root, collect, version);

    // The same as a collection, whose nodes are its properties by their id and name.
    public static DomList Collection(
        JsObject prototype,
        DomBindings dom,
        HtmlNode root,
        Func<HtmlNode, List<HtmlNode>> collect,
        Func<long> version,
        Func<string, DomList>? group = null,
        Action<uint, JsValue>? put = null
    ) =>
        new(prototype, dom, root, collect, version)
        {
            IsNamed = true,
            Group = group,
            Put = put,
        };

    private bool IsNamed { get; init; }

    // Makes the list several controls of one name are found as; null when only the first of them is.
    private Func<string, DomList>? Group { get; init; }

    // What assigning to an index does; null when that is refused.
    private Action<uint, JsValue>? Put { get; init; }

    // What a live list collects under.
    public HtmlNode? Root => _root;

    public List<HtmlNode> Items
    {
        get
        {
            if (_versionOf is not null && _versionOf() is var version && version != _version)
            {
                List<HtmlNode> items = _collect!(_root!);
                Heap.Allocate((long)items.Count * IntPtr.Size);
                (_items, _version) = (items, version);
                _names = null;
            }
            return _items;
        }
    }

    public override bool MayHaveIndices => true;

    // The node an id or a name stands for, the first of several, or their list where the list makes one.
    public JsValue? Named(string name)
    {
        if (name.Length == 0)
            return null;
        if (!ReadNames().TryGetValue(name, out (HtmlNode First, bool Several) found))
            return null;
        if (Group is null || !found.Several)
            return _dom.Wrap(found.First);
        _groups ??= new Dictionary<string, DomList>(StringComparer.Ordinal);
        if (!_groups.TryGetValue(name, out DomList? group))
        {
            Heap.Allocate(NameBytes + Heap.StringBytes(name.Length));
            _groups[name] = group = Group(name);
        }
        return group.AsValue();
    }

    // The names it answers for, in document order, with the first element of each.
    public Dictionary<string, (HtmlNode First, bool Several)> ReadNames()
    {
        List<HtmlNode> items = Items;
        if (_names is { } known && _namesVersion == _dom.NameVersion)
            return known;
        var names = new Dictionary<string, (HtmlNode First, bool Several)>(StringComparer.Ordinal);
        foreach (HtmlNode node in items)
        {
            Heap.Step();
            var element = (HtmlElement)node;
            Add(element.GetAttributeValue("id"), element);
            Add(element.GetAttributeValue("name"), element);
        }
        void Add(string? name, HtmlElement element)
        {
            if (name is not { Length: > 0 })
                return;
            if (names.TryAdd(name, (element, false)))
                Heap.Allocate(NameBytes);
            else if (!ReferenceEquals(names[name].First, element))
                names[name] = (names[name].First, true);
        }
        _namesVersion = _dom.NameVersion;
        return _names = names;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add((long)_items.Count * IntPtr.Size + (long)(_names?.Count ?? 0) * NameBytes);
        if (_groups is not null)
            foreach ((string name, DomList group) in _groups)
            {
                tracer.Add(NameBytes);
                tracer.VisitReference(name);
                tracer.Visit(group);
            }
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
                    Put is null ? PropertyFlags.Enumerable | PropertyFlags.Configurable : PropertyFlags.Default
                );
                return true;
            }
        }
        if (base.TryGetOwnProperty(key, out descriptor))
            return true;
        if (VisibleName(key) is not { } named)
            return false;
        descriptor = PropertyDescriptor.Data(
            named,
            // Chrome lists the names of a form's controls among its keys, and no other collection's.
            Group is null
                ? PropertyFlags.Configurable
                : PropertyFlags.Enumerable | PropertyFlags.Configurable
        );
        return true;
    }

    // The list's own members come before the names of its nodes.
    private JsValue? VisibleName(in PropertyKey key) =>
        !IsNamed || key.IsSymbol || Prototype?.HasProperty(key) == true ? null : Named(key.Name);

    // Index properties belong to the list: a script cannot define or delete one, but may assign to a select's options.
    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor)
    {
        if (!key.TryGetIndex(out uint index))
            return base.DefineOwnProperty(key, descriptor);
        if (Put is null || (descriptor.Fields & DescriptorFields.Value) == 0)
            return false;
        Put(index, descriptor.Value);
        return true;
    }

    public override bool Delete(in PropertyKey key) =>
        key.TryGetIndex(out uint index) ? index >= Items.Count
        : base.TryGetOwnProperty(key, out _) ? base.Delete(key)
        : VisibleName(key) is null;

    public override void CollectOwnKeys(List<PropertyKey> keys) =>
        OrderKeys(
            keys,
            Enumerable.Range(0, Items.Count).Select(i => (uint)i),
            IsNamed
                ?
                [
                    .. ReadNames()
                        .Keys.Where(name => !base.TryGetOwnProperty(name, out _) && Prototype?.HasProperty(name) != true),
                ]
                : null
        );
}

/// <summary>
/// A form or a select as a script sees it: its controls or options as index properties, and a form's controls and images
/// by id and name, which come before the form's own members (HTML §4.10.3).
/// </summary>
internal sealed class DomControlList(JsObject prototype, HtmlNode node, DomBindings dom) : DomNode(prototype, node, dom)
{
    private bool IsForm => ((HtmlElement)Node).LocalName == "form";

    private DomList Controls => IsForm ? DomBindings.ControlsOf(this) : DomBindings.OptionsOf(this);

    public override bool MayHaveIndices => true;

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (key.TryGetIndex(out _))
            return Controls.TryGetOwnProperty(key, out descriptor);
        if (IsForm && !key.IsSymbol && Dom.NamedIn(this, key) is { } named)
        {
            descriptor = PropertyDescriptor.Data(named, PropertyFlags.Configurable);
            return true;
        }
        return base.TryGetOwnProperty(key, out descriptor);
    }

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor) =>
        key.TryGetIndex(out _)
            ? Controls.DefineOwnProperty(key, descriptor)
            : (!IsForm || key.IsSymbol || Dom.NamedIn(this, key) is null) && base.DefineOwnProperty(key, descriptor);

    public override bool Delete(in PropertyKey key) =>
        key.TryGetIndex(out _)
            ? Controls.Delete(key)
            : (!IsForm || key.IsSymbol || Dom.NamedIn(this, key) is null) && base.Delete(key);

    public override void CollectOwnKeys(List<PropertyKey> keys) =>
        OrderKeys(
            keys,
            Enumerable.Range(0, Controls.Items.Count).Select(i => (uint)i),
            IsForm ? [.. Controls.ReadNames().Keys.Where(name => !base.TryGetOwnProperty(name, out _))] : null
        );
}

/// <summary>
/// The listeners added to an event target, its on&lt;event&gt; handlers among them, by event type and in the order added.
/// </summary>
internal sealed class EventListeners
{
    private readonly Dictionary<string, List<EventListener>> _byType = new(StringComparer.Ordinal);

    // Whether one was added, and is there yet.
    public bool HasAny => _byType.Values.Any(static listeners => listeners.Count > 0);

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

    // Reached from what they listen to and from the signals that end them.
    public void Trace(HeapTracer tracer)
    {
        if (!tracer.FirstVisit(this))
            return;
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

    /// <summary>Gets what an event goes on to from here.</summary>
    public virtual ListenerTarget? EventParent => null;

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
