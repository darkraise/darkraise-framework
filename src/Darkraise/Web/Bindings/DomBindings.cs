using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Layout;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Fonts;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Bindings;

// The DOM a page's scripts see (D11): an interface object and a prototype for each kind of node, a wrapper made the
// first time a script reaches a node and kept on it (HtmlNode.RuntimeData), the window's members on the global object,
// and when the document's nodes, elements, names and classes last changed, against which the live collections rebuild.
// One per loaded document.
internal sealed partial class DomBindings
{
    // WebIDL: attributes are enumerable and configurable accessors, operations writable, enumerable and configurable.
    private const PropertyFlags Attribute = PropertyFlags.Enumerable | PropertyFlags.Configurable;
    private const PropertyFlags Operation = PropertyFlags.Default;

    // A node's estimated size, counted when a script makes one and when the live heap is measured; an element holds a
    // table of its attributes and its two names besides.
    private const int NodeBytes = 96;
    private const int ElementBytes = 128;

    // Native stack kept for the parsing or restyling a member may start. A layout asks for more itself.
    private const int StackReserve = 512 * 1024;

    private readonly Mutations _mutations;

    // Scripts put into the document by the call that runs, which run when it is done.
    private readonly List<HtmlElement> _inserted = [];

    // Around is that of the page that made this one, a blank frame, and whose scripts reach into it.
    public DomBindings(ScriptEngine engine, HtmlDocument document, IScriptPage page, DomBindings? around = null)
    {
        _windows = around?._windows ?? [];
        Kin = around?.Kin ?? [];
        // An observer that hears two documents tells their changes apart.
        _mutationCount = Kin is [var first, ..] ? (long)++first._made << 40 : 0;
        Kin.Add(this);
        Engine = engine;
        Realm = engine.Realm;
        Document = document;
        Page = page;
        _mutations = new Mutations(this, document.MutationObserver);
        document.MutationObserver = _mutations;
        Realm.Host = this;
        DomWindow? window = around?.WindowOf(page.Window).ObjectOrNull as DomWindow;
        if (window is not null)
            Realm.StandFor(window);
        Realm.TraceHost = Trace;
        Realm.Interpreter.StackReserve = StackReserve;

        JsObject objectPrototype = Realm.ObjectPrototype;
        EventTargetPrototype = new JsObject(objectPrototype);
        NodePrototype = new JsObject(EventTargetPrototype);
        CharacterDataPrototype = new JsObject(NodePrototype);
        TextPrototype = new JsObject(CharacterDataPrototype);
        CommentPrototype = new JsObject(CharacterDataPrototype);
        ElementPrototype = new JsObject(NodePrototype);
        HtmlElementPrototype = new JsObject(ElementPrototype);
        SvgElementPrototype = new JsObject(ElementPrototype);
        MathMlElementPrototype = new JsObject(ElementPrototype);
        DocumentPrototype = new JsObject(NodePrototype);
        HtmlDocumentPrototype = new JsObject(DocumentPrototype);
        FragmentPrototype = new JsObject(NodePrototype);
        _shadowRootPrototype = new JsObject(FragmentPrototype);
        DocumentTypePrototype = new JsObject(NodePrototype);
        NodeListPrototype = new JsObject(objectPrototype);
        CollectionPrototype = new JsObject(objectPrototype);

        NativeFunction eventTarget = Interface(
            "EventTarget",
            EventTargetPrototype,
            null,
            static (realm, _, newTarget) =>
                new ListenerTarget(Realm.PrototypeFor(newTarget, Of(realm).EventTargetPrototype)).AsValue()
        );
        NativeFunction node = Interface("Node", NodePrototype, eventTarget, null);
        NativeFunction characterData = Interface("CharacterData", CharacterDataPrototype, node, null);
        Interface(
            "Text",
            TextPrototype,
            characterData,
            static (realm, arguments, newTarget) => NewText(realm, arguments, newTarget)
        );
        Interface(
            "Comment",
            CommentPrototype,
            characterData,
            static (realm, arguments, newTarget) => NewComment(realm, arguments, newTarget)
        );
        NativeFunction element = Interface("Element", ElementPrototype, node, null);
        Interface(
            "HTMLElement",
            HtmlElementPrototype,
            element,
            static (realm, _, newTarget) => Of(realm).NewElement("HTMLElement", null, newTarget)
        );
        NativeFunction documentInterface = Interface("Document", DocumentPrototype, node, null);
        Interface("HTMLDocument", HtmlDocumentPrototype, documentInterface, null);
        Interface("DocumentFragment", FragmentPrototype, node, static (realm, _, newTarget) => NewFragment(realm, newTarget));
        Interface("DocumentType", DocumentTypePrototype, node, null);
        Interface("NodeList", NodeListPrototype, null, null);
        Interface("HTMLCollection", CollectionPrototype, null, null);
        AddNodeConstants(node);
        AddNodeConstants(NodePrototype);
        NativeFunction exception = Interface(
            "DOMException",
            Realm.DomExceptionPrototype,
            null,
            static (realm, arguments, newTarget) =>
            {
                string message = Argument(arguments, 0) is { IsUndefined: false } text ? Text(realm, text) : "";
                string name = Argument(arguments, 1) is { IsUndefined: false } given ? Text(realm, given) : "Error";
                return realm.NewDomException(Realm.PrototypeFor(newTarget, realm.DomExceptionPrototype), name, message);
            }
        );
        AddConstants(exception, Realm.DomExceptionCodes);
        AddConstants(Realm.DomExceptionPrototype, Realm.DomExceptionCodes);

        FollowQuirks();

        AddEventTarget();
        AddNode();
        AddCharacterData();
        AddElement();
        AddParentNode(ElementPrototype);
        AddParentNode(DocumentPrototype);
        AddParentNode(FragmentPrototype);
        AddChildNode(ElementPrototype);
        AddChildNode(CharacterDataPrototype);
        AddChildNode(DocumentTypePrototype);
        AddLists();
        AddElementMembers();
        AddElementTypes();
        AddPlainInterfaces();
        AddReflected();
        AddOldAttributes();
        AddShadowTrees();
        AddCustomElements();
        AddInternals();
        AddSheets();
        AddShapeInterfaces();
        AddAttributeNodes();
        AddDocument();
        AddDocumentType();
        DocumentValue = Wrap(document);
        AddWindow();
        AddServices();
        AddDialogs();
        AddSelection();
        AddHandlers();
        ShareElementMembers();
        AddEvents();
        AddOldEvents();
        AddTraversal();
        AddXPath();
        RememberNames(document);
        TakeTemplates(document);
        window?.Show(this);
    }

    private void FollowQuirks()
    {
        bool isQuirky = Document.IsQuirksMode;
        _classNames = isQuirky ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        _followedClasses = new(isQuirky ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    public ScriptEngine Engine { get; }

    public Realm Realm { get; }

    private readonly List<JsObject> _shared = [];

    public HtmlDocument Document { get; }

    public IScriptPage Page { get; }

    public JsValue DocumentValue { get; }

    public JsObject EventTargetPrototype { get; }

    public JsObject NodePrototype { get; }

    public JsObject CharacterDataPrototype { get; }

    public JsObject TextPrototype { get; }

    public JsObject CommentPrototype { get; }

    public JsObject ElementPrototype { get; }

    public JsObject HtmlElementPrototype { get; }

    public JsObject DocumentPrototype { get; }

    public JsObject HtmlDocumentPrototype { get; }

    public JsObject FragmentPrototype { get; }

    public JsObject DocumentTypePrototype { get; }

    public JsObject NodeListPrototype { get; }

    public JsObject CollectionPrototype { get; }

    public static DomBindings Of(Realm realm) => (DomBindings)realm.Host!;

    // The state of the select an element is or is in; null for any other element.
    private FormFieldState? SelectFieldOf(HtmlElement element) =>
        SelectOptions.SelectOf(element) is { } select ? Page.FieldOf(select) : null;

    // The state of the select that a child put into the parent, or taken out of it, is an option of or holds options for.
    private FormFieldState? SelectOfOptions(HtmlNode parent, HtmlNode child) =>
        parent is HtmlElement { LocalName: not "option" } list
        && child is HtmlElement added
        && added.LocalName is not ("select" or "datalist")
        && (added.LocalName == "option" || SelectOptions.Next(added, null) is not null)
            ? SelectFieldOf(list)
            : null;

    // The wrapper of a node, made the first time and kept on it.
    public JsValue Wrap(HtmlNode? node)
    {
        if (node is null)
            return JsValue.Null;
        if (node.RuntimeData is DomNode existing && (ReferenceEquals(existing.Dom, this) || IsKin(existing.Dom)))
            return existing.AsValue();
        if (HomeOf(node) is var home && !ReferenceEquals(home, this))
            return home.Wrap(node);
        DomNode wrapper = node is HtmlElement { LocalName: "form" or "select" }
            ? new DomControlList(PrototypeOf(node), node, this)
            : new DomNode(PrototypeOf(node), node, this);
        node.RuntimeData = wrapper;
        return wrapper.AsValue();
    }

    // A node's wrapper if it is this document's: another's scripts run on an engine whose task has not begun.
    private DomNode? WrapperOf(HtmlNode node) =>
        node.RuntimeData is DomNode wrapper && ReferenceEquals(wrapper.Dom, this) ? wrapper : null;

    private JsObject PrototypeOf(HtmlNode node) =>
        node switch
        {
            HtmlElement { Foreign: not null } => ElementPrototype,
            HtmlElement { IsSvg: true } shape => _shapePrototypes.GetValueOrDefault(shape.LocalName, SvgElementPrototype),
            HtmlElement { IsMathMl: true } => MathMlElementPrototype,
            HtmlElement element => _elementPrototypes.GetValueOrDefault(element.LocalName, HtmlElementPrototype),
            HtmlTextNode => TextPrototype,
            HtmlComment => CommentPrototype,
            HtmlDocument { Inert: { IsHtml: false } } => _xmlDocumentPrototype,
            HtmlDocument => HtmlDocumentPrototype,
            HtmlShadowRoot => _shadowRootPrototype,
            HtmlDocumentFragment => FragmentPrototype,
            HtmlDocumentType => DocumentTypePrototype,
            _ => NodePrototype,
        };

    // What the heap walk reaches besides the global object: the window's listeners and timers, the indexes kept of the
    // document, and what the style engine keeps of what scripts write. The document's nodes are reached through its
    // wrapper.
    private void Trace(HeapTracer tracer)
    {
        tracer.Visit(DocumentValue);
        TraceWindow(tracer);
        TraceLookups(tracer);
        TraceFiles(tracer);
        TraceCustomElements(tracer);
        TraceSheets(tracer);
        TraceAnimations(tracer);
        TraceDatabases(tracer);
        TraceTrusted(tracer);
        TraceFonts(tracer);
        foreach (HtmlElement slot in _changedSlots ?? [])
            TraceTree(tracer, slot);
        if (Page.Requests is { } requests)
        {
            tracer.Add(requests.HeldBytes);
            foreach (IScriptExchangeClient client in requests.Waiting)
                tracer.Visit(client as HeapItem);
        }
        tracer.Visit(_selectionObject);
        tracer.Visit(_localStorage);
        tracer.Visit(_sessionStorage);
        tracer.Add(Page.Styles.HeldBytes(Realm.Limits.MaxLiveBytes));
    }

    // A node's whole tree, each node once per walk: its size and its wrapper, whichever node a script holds.
    internal static void TraceTree(HeapTracer tracer, HtmlNode start)
    {
        if (!tracer.FirstVisit(start))
            return;
        var pending = new Stack<HtmlNode>();
        pending.Push(start);
        while (pending.TryPop(out HtmlNode? node))
        {
            tracer.Add(SizeOf(node));
            if (node.RuntimeData is DomNode wrapper)
                tracer.Visit(wrapper);
            if (node.ParentNode is { } parent && tracer.FirstVisit(parent))
                pending.Push(parent);
            // A node keeps the document it was made in, also once it was taken out.
            if (node.OwnerDocument is { Inert: not null } document && tracer.FirstVisit(document))
                pending.Push(document);
            for (HtmlNode? child = node.FirstChild; child is not null; child = child.NextSibling)
                if (tracer.FirstVisit(child))
                    pending.Push(child);
            if (node is HtmlElement { CreatedTemplateContent: { } content } && tracer.FirstVisit(content))
                pending.Push(content);
            if (node is HtmlElement { ShadowRoot: { } tree } && tracer.FirstVisit(tree))
                pending.Push(tree);
            if (node is HtmlShadowRoot shadow)
            {
                if (tracer.FirstVisit(shadow.Host))
                    pending.Push(shadow.Host);
                foreach (HtmlNode given in shadow.Given)
                    if (tracer.FirstVisit(given))
                        pending.Push(given);
            }
            if (node is HtmlDocument { ContentsDocument: { } contents } && tracer.FirstVisit(contents))
                pending.Push(contents);
        }
    }

    internal static long SizeOf(HtmlNode node)
    {
        long bytes = NodeBytes;
        switch (node)
        {
            case HtmlElement element:
                bytes += ElementBytes + 2 * Heap.StringBytes(element.TagName.Length);
                foreach (HtmlAttribute attribute in element.Attributes)
                    bytes +=
                        Heap.HeaderBytes + Heap.StringBytes(attribute.Name.Length) + Heap.StringBytes(attribute.Value.Length);
                break;
            case HtmlTextNode text:
                bytes += Heap.StringBytes(text.Text.Length);
                break;
            case HtmlComment comment:
                bytes += Heap.StringBytes(comment.Data.Length);
                break;
        }
        return bytes;
    }

    // Interface objects.

    private NativeFunction Interface(
        string name,
        JsObject prototype,
        JsObject? parent,
        NativeConstruct? construct,
        int length = 0
    )
    {
        var constructor = new NativeFunction(
            Realm,
            name,
            length,
            (_, _, _) =>
                throw JsException.Type(
                    $"Failed to construct '{name}': Please use the 'new' operator, this DOM object constructor cannot be called as a function."
                ),
            construct ?? ((_, _, _) => throw JsException.Type($"Failed to construct '{name}': Illegal constructor"))
        );
        constructor.Add("prototype", prototype.AsValue(), PropertyFlags.None);
        prototype.Add("constructor", constructor.AsValue(), PropertyFlags.Hidden);
        if (!prototype.TryGetOwnProperty(Realm.SymbolToStringTag, out _))
            prototype.Add(Realm.SymbolToStringTag, name, PropertyFlags.Configurable);
        if (parent is not null)
            constructor.SetPrototype(parent);
        Realm.GlobalObject.Add(name, constructor.AsValue(), PropertyFlags.Hidden);
        return constructor;
    }

    private static void AddNodeConstants(JsObject target) =>
        AddConstants(
            target,
            ("ELEMENT_NODE", 1),
            ("ATTRIBUTE_NODE", 2),
            ("TEXT_NODE", 3),
            ("CDATA_SECTION_NODE", 4),
            ("ENTITY_REFERENCE_NODE", 5),
            ("ENTITY_NODE", 6),
            ("PROCESSING_INSTRUCTION_NODE", 7),
            ("COMMENT_NODE", 8),
            ("DOCUMENT_NODE", 9),
            ("DOCUMENT_TYPE_NODE", 10),
            ("DOCUMENT_FRAGMENT_NODE", 11),
            ("NOTATION_NODE", 12),
            ("DOCUMENT_POSITION_DISCONNECTED", (int)TreePosition.Disconnected),
            ("DOCUMENT_POSITION_PRECEDING", (int)TreePosition.Preceding),
            ("DOCUMENT_POSITION_FOLLOWING", (int)TreePosition.Following),
            ("DOCUMENT_POSITION_CONTAINS", (int)TreePosition.Contains),
            ("DOCUMENT_POSITION_CONTAINED_BY", (int)TreePosition.ContainedBy),
            ("DOCUMENT_POSITION_IMPLEMENTATION_SPECIFIC", (int)TreePosition.ImplementationSpecific)
        );

    private static void AddConstants(JsObject target, params ReadOnlySpan<(string Name, int Value)> constants)
    {
        foreach ((string name, int value) in constants)
            target.Add(name, value, PropertyFlags.Enumerable);
    }

    private static JsValue NewText(Realm realm, ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        DomBindings dom = Of(realm);
        string data = arguments.Length > 0 && !arguments[0].IsUndefined ? Text(realm, arguments[0]) : "";
        HtmlTextNode text = dom.Document.CreateTextNode(data);
        Heap.Allocate(SizeOf(text));
        return dom.Construct(text, newTarget, dom.TextPrototype);
    }

    private static JsValue NewComment(Realm realm, ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        DomBindings dom = Of(realm);
        string data = arguments.Length > 0 && !arguments[0].IsUndefined ? Text(realm, arguments[0]) : "";
        HtmlComment comment = dom.Document.CreateComment(data);
        Heap.Allocate(SizeOf(comment));
        return dom.Construct(comment, newTarget, dom.CommentPrototype);
    }

    private static JsValue NewFragment(Realm realm, JsObject newTarget)
    {
        DomBindings dom = Of(realm);
        var fragment = new HtmlDocumentFragment(dom.Document);
        Heap.Allocate(SizeOf(fragment));
        return dom.Construct(fragment, newTarget, dom.FragmentPrototype);
    }

    // A node made by `new`, whose wrapper takes the prototype of new.target, so a class can extend it.
    private JsValue Construct(HtmlNode node, JsObject newTarget, JsObject fallback)
    {
        var wrapper = new DomNode(Realm.PrototypeFor(newTarget, fallback), node, this);
        node.RuntimeData = wrapper;
        return wrapper.AsValue();
    }

    // Members.

    // The getter of an object that is the same each time. The heap walk does not see what the code of a getter holds, nor then what
    // a script hangs on it.
    private NativeCall Always(JsObject item)
    {
        _shared.Add(item);
        JsValue value = item.AsValue();
        return (_, _, _) => value;
    }

    private void Getter(JsObject target, string name, NativeCall get, NativeCall? set = null) =>
        target.AddAccessor(
            name,
            new NativeFunction(Realm, $"get {name}", 0, AtHome(Branded(target, get))),
            set is null ? null : new NativeFunction(Realm, $"set {name}", 1, AtHome(Branded(target, ThenInserted(set)))),
            Attribute
        );

    private void Method(JsObject target, string name, int length, NativeCall call) =>
        target.Add(
            name,
            new NativeFunction(Realm, name, length, AtHome(Branded(target, ThenInserted(call)))).AsValue(),
            Operation
        );

    private static NativeCall ThenInserted(NativeCall call) =>
        (realm, self, arguments) =>
        {
            DomBindings dom = Of(realm);
            int due = dom._reacting.Count;
            JsValue result;
            try
            {
                result = call(realm, self, arguments);
            }
            catch (JsException) when (dom._reacting.Count > due)
            {
                dom.React(due);
                throw;
            }
            if (dom._reacting.Count > due)
                dom.React(due);
            if (dom._inserted.Count > 0)
                dom.RunInserted();
            return result;
        };

    private void RunInserted()
    {
        HtmlElement[] scripts = [.. _inserted];
        _inserted.Clear();
        foreach (HtmlElement script in scripts)
        {
            Heap.Step();
            if (WrapperOf(script) is not { IsUnstarted: true } wrapper || !IsInPage(script))
                continue;
            // A script without text, or of a type that is no script's, may still become one that runs.
            if (!script.HasAttribute("src") && TextOf(script).Length == 0)
                continue;
            if (!ReportClassification.ScriptTypes.Contains((script.GetAttributeValue("type") ?? "").Trim()))
                continue;
            string? code = CodeToRun(wrapper, script);
            if (code is null || !wrapper.IsUnstarted || !IsInPage(script))
                continue;
            wrapper.IsUnstarted = false;
            Page.RunInserted(script, code);
        }
    }

    private static string TextOf(HtmlElement script)
    {
        string text = script.InnerText;
        Heap.Allocate(Heap.StringBytes(text.Length));
        return text;
    }

    internal static JsValue Argument(ReadOnlySpan<JsValue> arguments, int index) =>
        index < arguments.Length ? arguments[index] : JsValue.Undefined;

    // A string a script passed, counted as the string it makes.
    internal static string Text(Realm realm, JsValue value)
    {
        string text = Operations.ToString(realm, value);
        Heap.Allocate(Heap.StringBytes(text.Length));
        return text;
    }

    internal static void RequireArguments(ReadOnlySpan<JsValue> arguments, int count, string method, string type)
    {
        if (arguments.Length < count)
            throw JsException.Type(
                $"Failed to execute '{method}' on '{type}': {count} argument{(count == 1 ? "" : "s")} required, but only {arguments.Length} present."
            );
    }

    internal static void RequireArguments(ReadOnlySpan<JsValue> arguments, int count, string type)
    {
        if (arguments.Length < count)
            throw JsException.Type(
                $"Failed to construct '{type}': {count} argument{(count == 1 ? "" : "s")} required, but only {arguments.Length} present."
            );
    }

    internal static DomNode This(JsValue self) => self.ObjectOrNull as DomNode ?? throw JsException.Type("Illegal invocation");

    internal static HtmlElement ElementThis(JsValue self) =>
        (self.ObjectOrNull as DomNode)?.Node as HtmlElement ?? throw JsException.Type("Illegal invocation");

    private static DomNode ElementWrapper(JsValue self) =>
        self.ObjectOrNull is DomNode { Node: HtmlElement } node ? node : throw JsException.Type("Illegal invocation");

    private static HtmlNode CharacterDataThis(JsValue self) =>
        (self.ObjectOrNull as DomNode)?.Node is { } node and (HtmlTextNode or HtmlComment)
            ? node
            : throw JsException.Type("Illegal invocation");

    private static DomNode ParentThis(JsValue self) =>
        self.ObjectOrNull is DomNode { Node: HtmlElement or HtmlDocument or HtmlDocumentFragment } node
            ? node
            : throw JsException.Type("Illegal invocation");

    private static DomNode ChildThis(JsValue self) =>
        self.ObjectOrNull is DomNode { Node: HtmlElement or HtmlTextNode or HtmlComment or HtmlDocumentType } node
            ? node
            : throw JsException.Type("Illegal invocation");

    internal static HtmlNode NodeArgument(ReadOnlySpan<JsValue> arguments, int index, string method, string type)
    {
        RequireArguments(arguments, index + 1, method, type);
        return (arguments[index].ObjectOrNull as DomNode)?.Node
            ?? throw JsException.Type($"Failed to execute '{method}' on '{type}': parameter {index + 1} is not of type 'Node'.");
    }

    internal static HtmlNode? NullableNodeArgument(ReadOnlySpan<JsValue> arguments, int index, string method, string type)
    {
        RequireArguments(arguments, index + 1, method, type);
        JsValue value = arguments[index];
        if (value.IsNull || value.IsUndefined)
            return null;
        return (value.ObjectOrNull as DomNode)?.Node
            ?? throw JsException.Type($"Failed to execute '{method}' on '{type}': parameter {index + 1} is not of type 'Node'.");
    }

    internal JsException Error(string name, string method, string type, string message) =>
        Realm.DomException(name, $"Failed to execute '{method}' on '{type}': {message}");

    // Notes when the document's mutations changed what the live collections hold, keeps the ids' index, and passes each
    // mutation on, then counts the steps of what the style engine did, by walking as it does: up to the root, and through
    // a child put in or taken out. The page learns which element's markup changed.
    private sealed class Mutations(DomBindings dom, IHtmlMutationObserver? next) : IHtmlMutationObserver, IDomObserver
    {
        public DomBindings Dom => dom;

        // What a select shows depends on the order its options come and go in, and a range's value on that of its bounds, so
        // their state is made before the first change.
        public void Changing(HtmlNode node)
        {
            if (node is HtmlElement { LocalName: not "input" } element)
                dom.SelectFieldOf(element);
            else if (node is HtmlElement { LocalName: "input" } input && InputType(input) == "range")
                dom.Page.FieldOf(input);
        }

        public void ShadowAttached(HtmlElement host) => next?.ShadowAttached(host);

        public void ChildInserted(HtmlNode parent, HtmlNode child)
        {
            Dictionary<string, IdEntry>? ids = dom.TakeIds();
            dom.TreeChanged(child);
            dom.TellInserted(parent, child);
            next?.ChildInserted(parent, child);
            dom.Page.NodeInserted();
            Changed(parent, null);
            if (dom.SelectOfOptions(parent, child) is { } field)
                OptionsChanged(field, field.OptionsCame((HtmlElement)child));
            bool connected = IsInPage(parent);
            bool hasShadowTrees = dom.Document.HasShadowTrees;
            bool inDocument = connected && (!hasShadowTrees || IsInDocument(parent));
            List<HtmlElement>? details = null;
            foreach (HtmlNode node in FlatTree.ComposedDescendants(child))
            {
                Heap.Step();
                if (node is not HtmlElement element)
                    continue;
                if (connected)
                {
                    dom.Connected(element);
                    dom.HideNonce(element);
                    dom.Page.Identity.Guard?.Look(element);
                }
                bool attached = inDocument && (!hasShadowTrees || ReferenceEquals(element, child) || IsInDocument(element));
                // Markup a script wrote brings images, which load from now on, and nodes it made bring scripts.
                if (element.LocalName is "img" or "input")
                {
                    dom.Page.Images.Ask(element, again: false);
                    dom.Page.RadioCame(element);
                }
                else if (element.LocalName == "details")
                    (details ??= []).Add(element);
                else
                    MayRun(element);
                if (attached && ids is not null)
                    AddId(ids, element, element.GetAttributeValue("id"));
                if (element.LocalName == "base")
                    dom.Page.Identity.BaseChanged();
                if (connected && element.LocalName == "iframe")
                    dom.Page.FrameCame(element);
                if (attached && element.LocalName == "meta")
                    dom.Page.MetaCame(element);
                if (connected && element.HasAttribute("autofocus"))
                    dom.Page.AutofocusCame(element);
                dom.RememberName(element);
                if (element.GetAttributeValue("style") is { } style)
                    ChargeStyle(style);
            }
            MayRun(parent);
            dom.SlotsMoved(parent, child);
            dom.GiveIds(ids);
            if (details is not null)
                dom.Page.DetailsCame(details);
        }

        private void OptionsChanged(FormFieldState field, bool changed)
        {
            if (changed)
                dom.Page.Styles.CheckedStateChanged(field.Element);
        }

        // The selected attribute came or went, which counts until a script or the user chose.
        private void OptionMarked(HtmlElement option, bool selected)
        {
            if (OptionState.IsDirty(option))
                return;
            if (dom.SelectFieldOf(option) is { } field)
            {
                field.SetSelected(option, selected);
                OptionsChanged(field, true);
            }
            else
                OptionState.Set(option, selected);
        }

        private void MayRun(HtmlNode node)
        {
            if (node is HtmlElement { LocalName: "script" } script && dom.WrapperOf(script) is { IsUnstarted: true })
            {
                Heap.Allocate(IntPtr.Size);
                dom._inserted.Add(script);
            }
        }

        public void ChildRemoved(HtmlNode parent, HtmlNode child, HtmlNode? previous)
        {
            Dictionary<string, IdEntry>? ids = dom.TakeIds();
            dom.TreeChanged(child);
            dom.TellRemoved(parent, child, previous);
            next?.ChildRemoved(parent, child, previous);
            dom.Page.NodeRemoved(parent, previous);
            dom.RangesLeave(parent, child, previous);
            dom.IteratorsLeave(parent, child, previous);
            Changed(parent, null);
            if (dom.SelectOfOptions(parent, child) is { } field)
                OptionsChanged(field, field.OptionsLeft((HtmlElement)child));
            bool connected = IsInPage(parent);
            bool hasShadowTrees = dom.Document.HasShadowTrees;
            if (!connected || hasShadowTrees && !IsInDocument(parent))
                ids = null;
            foreach (HtmlNode node in FlatTree.ComposedDescendants(child))
            {
                Heap.Step();
                if (node is not HtmlElement element)
                    continue;
                if (connected)
                    dom.Disconnected(element);
                if (element.LocalName == "base")
                    dom.Page.Identity.BaseChanged();
                if (ids is not null && (!hasShadowTrees || ReferenceEquals(RootOf(element), child)))
                    RemoveId(ids, element.GetAttributeValue("id"));
            }
            dom.SlotsMoved(parent, child);
            dom.GiveIds(ids);
        }

        public void AttributeChanged(HtmlElement element, string name, string? oldValue)
        {
            Dictionary<string, IdEntry>? ids = dom.TakeIds();
            string? value = element.GetAttributeValue(name);
            dom.AttributeChanged(element, name, oldValue, value);
            dom.TellAttribute(element, name, oldValue);
            dom.SlotNameChanged(element, name, oldValue);
            dom.CustomAttributeChanged(element, name, oldValue, value);
            next?.AttributeChanged(element, name, oldValue);
            Changed(element, name);
            dom.TargetAttributeChanged(element, name);
            if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                dom.HandlerAttributeChanged(element, name);
            if (element.LocalName == "details" && name.Equals("open", StringComparison.OrdinalIgnoreCase))
            {
                dom.DetailsChanged(element, oldValue is not null);
                if (oldValue is null && element.HasAttribute("open"))
                    dom.Page.DetailsOpened(element);
            }
            if (name.Equals("nonce", StringComparison.OrdinalIgnoreCase))
            {
                dom.Page.Identity.Guard?.ForgetNonce(element);
                if (dom.WrapperOf(element) is { } wrapper)
                    wrapper.Nonce = null;
            }
            if (name.Equals("src", StringComparison.OrdinalIgnoreCase))
                MayRun(element);
            if (element.LocalName == "base" && name.Equals("href", StringComparison.OrdinalIgnoreCase))
                dom.Page.Identity.BaseChanged();
            if (
                element.LocalName == "option"
                && oldValue is null != value is null
                && name.Equals("selected", StringComparison.OrdinalIgnoreCase)
            )
                OptionMarked(element, value is not null);
            if (ids is not null && name.Equals("id", StringComparison.OrdinalIgnoreCase) && IsInDocument(element))
            {
                RemoveId(ids, oldValue);
                AddId(ids, element, value);
            }
            dom.GiveIds(ids);
            if (element.LocalName == "details" && name.Equals("name", StringComparison.OrdinalIgnoreCase))
                dom.Page.DetailsCame([element]);
        }

        public void CharacterDataChanged(HtmlNode node, string? oldValue)
        {
            dom.TellCharacters(node, oldValue);
            next?.CharacterDataChanged(node, oldValue);
            if (node is HtmlTextNode text && !ReferenceEquals(text, dom._joined))
            {
                dom.Page.TextChanged(text, dom._edit);
                dom.MoveRanges(end => TextSelection.AfterChange(end, text, dom._edit));
            }
            Changed(node.ParentNode, null);
            RootOf(node);
        }

        private void Changed(HtmlNode? node, string? attribute)
        {
            if (node is HtmlElement element)
                dom.Page.MarkupChanged(element, attribute);
        }
    }
}

/// <summary>How a script leaves the page.</summary>
internal enum NavigationMode
{
    /// <summary>To an address after this one in the history.</summary>
    Push,

    /// <summary>To an address in place of this one.</summary>
    Replace,

    /// <summary>To the page itself again.</summary>
    Reload,
}

/// <summary>A node as a script sees it: its own properties on top of its interface's prototype.</summary>
internal class DomNode(JsObject prototype, HtmlNode node, DomBindings dom) : JsObject(prototype)
{
    public HtmlNode Node { get; } = node;

    public DomBindings Dom { get; private set; } = dom;

    // It goes to a document of another realm, and what was made of it here stays here.
    public void MoveTo(DomBindings other)
    {
        Dom = other;
        (ChildNodes, Children, Lists) = (null, null, null);
        (Dataset, AttributeMap, Validity, Style) = (null, null, null, null);
        (Sheets, AdoptedSheets, Field, Toggle) = (null, null, null, null);
    }

    // The live lists a script asked for, the same object each time.
    public DomList? ChildNodes { get; set; }

    public DomList? Children { get; set; }

    // The other live lists of the element, by the name of the member that gives them.
    public Dictionary<string, DomList>? Lists { get; private set; }

    public EventListeners? Listeners { get; set; }

    public DomTokens? ClassList { get; set; }

    // A document's implementation.
    public DomImplementation? Implementation { get; set; }

    // An output's for attribute.
    public DomTokens? HtmlFor { get; set; }

    public DomTokens? RelList { get; set; }

    // What a script set of a video or an audio.
    public Dictionary<string, double>? Settings { get; set; }

    // What a script set as the nonce, and what the attribute was then.
    public (string Value, string? Beside)? Nonce { get; set; }

    // The promises of an image's decode() that wait, each with the source it was asked for.
    public List<(string? Source, JsPromise Promise)>? Decoding { get; set; }

    // The files of a field that asks for some.
    public JsObject? Files { get; set; }
    public DomTokens? Part { get; set; }

    // The sheets of a shadow tree.
    public DomSheetList? Sheets { get; set; }

    // The array of adopted sheets that scripts were given of a document or a shadow tree.
    public JsArray? AdoptedSheets { get; set; }

    // What a custom element was made to be, and the class that made or took it over.
    public string? Is { get; set; }

    public CustomElementDefinition? Definition { get; set; }

    public DomInternals? Internals { get; set; }

    // The form its class was last told of, what it adds to that form's entries, and what it says is wrong with it.
    public HtmlElement? ToldForm { get; set; }

    public bool ToldDisabled { get; set; }

    public DomFormData? FormValue { get; set; }

    public FieldFaults OwnFaults { get; set; }

    public DomTokens? Sandbox { get; set; }

    // The controls and images a form was asked for by name, which it keeps under that name once they have another (HTML
    // §4.10.3, the past names map).
    public Dictionary<string, HtmlElement>? PastNames { get; set; }

    public DomDataset? Dataset { get; set; }

    public DomAttributeMap? AttributeMap { get; set; }

    // A control's ValidityState, once a script asked for it, and what one said is wrong with the control.
    public DomValidity? Validity { get; set; }

    public string? CustomError { get; set; }

    public DomStyle? Style { get; set; }

    // The state of the form field this element is, once a script asked for it.
    public FormFieldState? Field { get; set; }

    // An output's default value once its value was set apart from it.
    public string? DefaultValue { get; set; }

    // What a dialog was closed with.
    public string ReturnValue { get; set; } = "";

    // Its click() is running (HTML's click in progress flag).
    public bool IsClicking { get; set; }

    // A script element that a script made and that has not run (HTML's already started flag, the other way round), and
    // whether its async property is still the one it was made with.
    public bool IsUnstarted { get; set; }

    public bool ForcesAsync { get; set; }

    // The code such a script was given as a whole: another text it has come from a place that no policy checks.
    public string? GivenCode { get; set; }

    // A details element's toggle event while it waits.
    public DomEvent? Toggle { get; set; }

    // The elements a script gave a button for its popover and its command, which no id names.
    public HtmlElement? PopoverTarget { get; set; }

    public HtmlElement? CommandTarget { get; set; }

    public DomList List(string name, Func<DomNode, DomList> make)
    {
        if (Lists?.TryGetValue(name, out DomList? known) == true)
            return known;
        Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(name.Length));
        return (Lists ??= new Dictionary<string, DomList>(StringComparer.Ordinal))[name] = make(this);
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Dom.Realm.Root);
        tracer.Visit(Files);
        tracer.Add((Settings?.Count ?? 0) * (long)Heap.ValueBytes * 2);
        if (Nonce is { } nonce)
        {
            tracer.Add(Heap.ObjectBytes);
            tracer.VisitReference(nonce.Value);
        }
        foreach ((_, JsPromise promise) in Decoding ?? [])
        {
            tracer.Add(Heap.ObjectBytes);
            tracer.Visit(promise);
        }
        tracer.Visit(ChildNodes);
        tracer.Visit(Implementation);
        tracer.Visit(Children);
        if (Lists is not null)
            foreach ((string name, DomList list) in Lists)
            {
                tracer.Add(Heap.ObjectBytes);
                tracer.VisitReference(name);
                tracer.Visit(list);
            }
        tracer.Visit(ClassList);
        tracer.Visit(HtmlFor);
        tracer.Visit(RelList);
        tracer.Visit(Part);
        tracer.Visit(Sheets);
        tracer.Visit(AdoptedSheets);
        if (Node is HtmlShadowRoot { Adopted: IReadOnlyList<ScriptedSheet> adopted })
            Dom.TraceWrappers(tracer, adopted);
        tracer.VisitReference(Is);
        tracer.VisitReference(GivenCode);
        tracer.Visit(Internals);
        tracer.Visit(FormValue);
        if (ToldForm is not null)
            DomBindings.TraceTree(tracer, ToldForm);
        if (PastNames is not null)
            foreach ((string name, HtmlElement element) in PastNames)
            {
                tracer.Add(Heap.ObjectBytes);
                tracer.VisitReference(name);
                DomBindings.TraceTree(tracer, element);
            }
        tracer.Visit(Dataset);
        tracer.Visit(AttributeMap);
        tracer.Visit(Validity);
        tracer.VisitReference(CustomError);
        tracer.Visit(Style);
        if (Field is { IsStale: false } field)
            tracer.VisitReference(field.Value);
        tracer.VisitReference(ReturnValue);
        tracer.VisitReference(DefaultValue);
        Listeners?.Trace(tracer);
        if (PopoverTarget is not null)
            DomBindings.TraceTree(tracer, PopoverTarget);
        if (CommandTarget is not null)
            DomBindings.TraceTree(tracer, CommandTarget);
        if (Node is HtmlElement { LocalName: "img" or "input" } image && Dom.Page.Images.ObjectOf(image) is { } shown)
            DomBindings.TraceBytes(tracer, shown.Content);
        DomBindings.TraceTree(tracer, Node);
    }
}

/// <summary>How a scroll gets to its end (CSSOM View): as the box's <c>scroll-behavior</c> says, at once or smoothly.</summary>
internal enum ScrollBehavior
{
    Auto,
    Instant,
    Smooth,
}

/// <summary>
/// What a page gives its scripts: its clock, viewport, styles and layout, scrolling, focus and fields, its address and
/// storage, what the host does for it, and its report.
/// </summary>
internal interface IScriptPage
{
    TimeSpan Now { get; }

    CssMedia Media { get; }

    double DevicePixelRatio { get; }

    // False once the page shows another document or none, as after a host took it away while a script asked to leave it.
    bool IsShown { get; }

    StyleEngine Styles { get; }

    PageFonts Fonts { get; }

    // An element's computed style, or that of one of its pseudo-elements; null when the page shows another document or
    // stopped before it styled the element.
    ComputedStyle? StyleOf(HtmlElement element, string? pseudo);

    // The registered highlights or their ranges are others: the next frame shows them.
    void HighlightsChanged();

    // The document's layout, made first when the document changed; null when the page shows another document.
    DocumentLayout? Layout();

    (float X, float Y) Scroll { get; }

    // Scrolls the page (null) or a scroll container, clamped; smoothly where asked and the user does not mind motion.
    void ScrollTo(HtmlElement? element, float x, float y, ScrollBehavior behavior);

    // Block and inline: start, center, end or nearest.
    void ScrollIntoView(HtmlElement element, string block, string inline, ScrollBehavior behavior);

    HtmlElement? FocusedElement { get; }

    void Focus(HtmlElement? element, bool scroll);

    // The selected text of the focused field, else of the page: what a script may read of it has no text of shadow trees.
    string SelectedText(bool forScript = false);

    // A script's click at an element: dispatch fires the event, and what the element activates follows unless that gave
    // false. Gives what dispatch gave.
    bool Click(HtmlElement element, Func<bool> dispatch);

    // The element that takes the pointer's events while a button is down, whatever is under it.
    HtmlElement? PointerCapture { get; }

    // False when no button is down.
    bool CapturePointer(HtmlElement? element);

    // Checks a form's controls and fires submit at it, before it is sent.
    void Submit(HtmlElement form, HtmlElement? submitter);

    // Sends a form without asking its controls or the page's scripts.
    void SubmitAtOnce(HtmlElement form);

    // Constraint validation of a control, and of the controls of a form or fieldset.

    bool WillValidate(HtmlElement element);

    FieldFaults FaultsOf(HtmlElement element);

    string ValidationMessage(HtmlElement element);

    void CustomErrorChanged(HtmlElement element);

    // Fires invalid at each control that is not valid; with report, gives the first the focus.
    bool CheckValidity(HtmlElement element, bool report);

    // Fires reset at a form, and puts its fields back.
    void Reset(HtmlElement form);

    void ShowDialog(HtmlElement dialog, bool modal);

    // Closes an open dialog, with a return value unless null.
    void CloseDialog(HtmlElement dialog, string? returnValue);

    bool IsModal(HtmlElement dialog);

    bool IsPopoverOpen(HtmlElement element);

    // Opens a popover for the element that asks for it, if any, unless one of its events keeps it closed.
    void ShowPopover(HtmlElement element, HtmlElement? source);

    void HidePopover(HtmlElement element);

    // Whether the scripts take more than their share of the time, so that their timers run one task a second.
    bool AreTimersHeld { get; }

    // The containers scrolled since they were last taken, null for the page.
    IReadOnlyList<HtmlElement?> TakeScrolled();

    bool HasScrolled { get; }

    // A form field's state, or null for any other element.
    FormFieldState? FieldOf(HtmlElement element);

    // A script changed a field's state.
    void FieldSet(FormFieldState field);

    void SetChecked(FormFieldState field, bool value);

    void SetIndeterminate(FormFieldState field, bool value);

    // An element that may be a radio button came to where a script put it: a checked one unchecks its group.
    void RadioCame(HtmlElement element);

    // A details element opened, which closes the others of its name.
    void DetailsOpened(HtmlElement details);

    // Details elements came to a tree, or one of them has another name: an open one closes when its name has one open.
    void DetailsCame(IReadOnlyList<HtmlElement> details);

    // A script changed an element's attribute or, with none named, its content.
    void MarkupChanged(HtmlElement element, string? attribute);

    void NodeInserted();

    // A text has other characters.
    void TextChanged(HtmlTextNode text, TextEdit? edit);

    // A text takes the characters of the one after it, which then leaves, behind a length of others.
    void TextJoined(HtmlTextNode text, int length, HtmlTextNode next);

    // A node left a parent, where it stood after a sibling, or first: what the user was doing with it ends.
    void NodeRemoved(HtmlNode parent, HtmlNode? previous);

    // A meta element came into the document, which may ask for another page or say what others are told of this one.
    void MetaCame(HtmlElement element);

    // An element that asks for the focus came into the document.
    void AutofocusCame(HtmlElement element);

    WebImageStore Images { get; }

    /// <summary>A promise was rejected with this and nobody took it.</summary>
    void Rejected(ScriptError error);

    /// <summary>Whether the page came as nobody on the way could change it, with each page around it (Secure Contexts §3.1).</summary>
    bool IsSecure { get; }

    /// <summary>The items of the page's origin; null for one that has none.</summary>
    StorageArea? StorageOf(bool isSession);

    /// <summary>Whether it is a page of the web that is of no origin: it has no cookies and keeps nothing.</summary>
    bool HasOpaqueOrigin { get; }

    // Runs a script element that a script made and put into the document, or has its file read for a later turn.
    void RunInserted(HtmlElement script, string? code = null);

    // Runs a script of markup that was written into a document opened for it, after those before it.
    void RunWritten(HtmlElement script);

    // The document is the empty one of a frame that the page around it made, which a script may write anew.
    bool IsBlankDocument { get; }

    // That document is complete again.
    void Reopened();

    // Those of them whose files are not run yet; whether the first one's is read, and its turn.
    IEnumerable<HtmlElement> InsertedScripts { get; }

    // The texts it keeps of those, as they were when they were inserted.
    IEnumerable<string> InsertedTexts { get; }

    // The bytes of the code that was read ahead of the scripts' turns.
    long CodeAhead { get; }

    // Runs the code of a javascript: link's address.
    void RunLink(string address, HtmlElement? link);

    // When the script arrived that would run next, among what NextArrival numbers; null without one.
    long? ReadScriptArrival { get; }

    long NextArrival();

    void RunReadScript();

    // Whether a script of the document that appeared early may run now, or the document is done with them; and what does as
    // much of that as there is time for until then. False when it did nothing.
    bool HasDocumentTask { get; }

    bool RunDocument(TimeSpan until);

    // Whether something the window's load event waits for is still being read.
    bool IsReading { get; }

    // The user clicked or pressed a key in the last seconds.
    bool HasActivation { get; }

    // Whether the user ever clicked or pressed a key here.
    bool HasBeenActive { get; }

    // The entry of the history that the document shows, and all of its own.
    HistoryEntry Entry { get; }

    IEnumerable<HistoryEntry> Entries { get; }

    // How many entries a script sees.
    int HistoryLength { get; }

    // The entry some steps away that a script may go to, or null.
    HistoryEntry? EntryAt(int by);

    // Whether an entry is a place in this document.
    bool IsOwn(HistoryEntry entry);

    // Adds an entry like the one shown after it, which is then the one shown; false when that one is to stay.
    bool PushEntry();

    // A script gave the entry shown another address or state.
    void EntryChanged();

    // Shows another entry of the document, without scrolling, and then scrolls to where it was.
    void ShowEntry(HistoryEntry entry);

    void RestoreScroll(HistoryEntry entry);

    // Asks for the page of an entry of another document.
    void Go(HistoryEntry entry);

    // The page itself, as a window that other pages know.
    WebPage Window { get; }

    // The name of a frame's window; "" for the page of the window itself.
    string WindowName { get; set; }

    IReadOnlyList<WebPage> Frames { get; }

    WebPage? FrameOf(HtmlElement element);

    WebPage? FrameNamed(string name);

    // The page of this window that a target names; null when it is another window's name.
    WebPage? WindowFor(string target);

    bool IsOfOrigin(WebPage window);

    // The pages of this window and its frames that are of the page's origin, itself among them.
    IReadOnlyList<DomBindings> PagesOfOrigin { get; }

    // Gives a message to another page, or this one, when that is of the origin.
    void Post(WebPage window, PortMessage message, WebOrigin? required);

    // The page did not do something for a script since it was too much.
    void TellLimit(string message);

    // Leads another page of the window to an address, where the page may.
    void Lead(WebPage window, string href);

    void FocusWindow(WebPage window);

    // An iframe came into the document.
    void FrameCame(HtmlElement element);

    // Refused, and reported, when it leaves the page without activation and the page has no network.
    void Navigate(string href, NavigationMode mode = NavigationMode.Push);

    bool CopyText(string text);

    void FillRandom(Span<byte> bytes);

    // Whether the page has another layout than this one, or the same one with other styles, which may have moved its boxes.
    bool IsLaidOutSince(DocumentLayout layout, StyleVersions styles);

    void Alert(string message);

    bool Confirm(string message);

    string? Prompt(string message, string defaultText);

    // Asks the host for another window with an address; refused, and reported, without activation, which it uses up.
    void Open(string href, bool hidesReferrer);

    // Ends what is on its way to the page.
    void StopLoading();

    // Asks the host to print the page.
    void Print();

    // The elements at a point of the viewport, the topmost first and the root last; none outside it.
    IReadOnlyList<HtmlElement> ElementsAt(float x, float y);

    // Where the selection of the page's text began and where it ends, or null for none.
    (TextAnchor Anchor, TextAnchor Focus)? Selection { get; set; }

    // Where the page is from, and what its addresses start from.
    PageIdentity Identity { get; }

    // What the page's requests and its scripts are told the browser is.
    string UserAgent { get; }

    // The requests of its scripts; null for a page without a network.
    ScriptRequests? Requests { get; }

    string ContentType { get; }

    // The page's encoding, by its name in the Encoding standard.
    string Charset { get; }

    // The cookies a script may read, and what an assignment to them does.
    string Cookies { get; }

    void SetCookie(string cookie);

    // Where errors of the element's handler attributes stand.
    object OriginOf(HtmlElement element);

    // The file and the place in it where an error stands.
    (string File, int Line, int Column) PlaceOf(ScriptError error);

    // Why no text of a script becomes code, which the report then tells once; null when it may.
    string? CodeRefusal(string text, string sink, bool isTrusted);

    // Whether a policy lets no plain text become markup, code or a script's address.
    bool WatchesTrustedTypes { get; }

    /// <summary>A text that the page did not check goes to a place that wants it: tells of that, and whether it is refused.</summary>
    bool RefusesText(string sink, string text);

    // Why the page may make no Trusted Types policy of a name.
    PolicyNameRefusal PolicyNameRefusal(string name, bool isTaken);

    // Whether an error is of a script of another origin, whose words the page's scripts are not told.
    bool IsMuted(object? origin);

    void Report(PageIssueKind kind, string message);

    // A script, timer, frame or job ended with an error.
    void Failed(ScriptError error);
}
