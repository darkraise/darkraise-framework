using Darkraise.Css.Selectors;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Custom elements (HTML §4.13): the registry, elements a class of the page makes or takes over, and their callbacks. A change
// leaves the callbacks it owes in a queue, which runs when the call of the script that made it ends (§4.13.6), or, for a
// change of the page itself, as the next microtask.
internal sealed partial class DomBindings
{
    private const int ReactionBytes = 64;

    private readonly Dictionary<string, CustomElementDefinition> _definitions = new(StringComparer.Ordinal);
    private readonly Dictionary<JsObject, CustomElementDefinition> _definitionsByClass = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, JsPromise> _awaitedNames = new(StringComparer.Ordinal);

    // The names that elements without a definition had when they came into the page: defining another one looks for none.
    private readonly HashSet<string> _undefinedNames = new(StringComparer.Ordinal);

    // The elements that callbacks are due for, each once for every one, and what is due for each of them.
    private readonly List<HtmlElement> _reacting = [];
    private readonly Dictionary<HtmlElement, Queue<Reaction>> _reactions = new(ReferenceEqualityComparer.Instance);
    private bool _isReactionAsked;

    // Whether some class asks to be told of that.
    private bool _tellsDisabled;

    // One thing due for an element: a callback with its arguments, or, with none, its upgrade.
    private readonly record struct Reaction(JsFunction? Callback, JsValue[] Arguments);

    private void AddCustomElements()
    {
        var p = new JsObject(Realm.ObjectPrototype);
        Interface("CustomElementRegistry", p, null, null);
        var registry = new JsObject(p);
        Realm.GlobalObject.Add("customElements", registry.AsValue(), PropertyFlags.Enumerable | PropertyFlags.Configurable);
        Method(
            p,
            "define",
            2,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 2, "define", Registry);
                Of(realm).Define(Text(realm, arguments[0]), arguments[1], Argument(arguments, 2));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "get",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "get", Registry);
                return Of(realm)._definitions.TryGetValue(Text(realm, arguments[0]), out CustomElementDefinition? known)
                    ? known.Class.AsValue()
                    : JsValue.Undefined;
            }
        );
        Method(
            p,
            "getName",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "getName", Registry);
                return arguments[0].ObjectOrNull is not JsFunction function
                        ? throw JsException.Type(
                            $"Failed to execute 'getName' on '{Registry}': parameter 1 is not of type 'Function'."
                        )
                    : Of(realm)._definitionsByClass.TryGetValue(function, out CustomElementDefinition? known) ? known.Name
                    : JsValue.Null;
            }
        );
        Method(p, "whenDefined", 1, static (realm, _, arguments) => Of(realm).WhenDefined(arguments));
        Method(
            p,
            "upgrade",
            1,
            static (realm, _, arguments) =>
            {
                HtmlNode root = NodeArgument(arguments, 0, "upgrade", Registry);
                Of(realm).UpgradeIn(root);
                return JsValue.Undefined;
            }
        );
    }

    private const string Registry = "CustomElementRegistry";

    private JsValue WhenDefined(ReadOnlySpan<JsValue> arguments)
    {
        RequireArguments(arguments, 1, "whenDefined", Registry);
        string name = Text(Realm, arguments[0]);
        if (_awaitedNames.TryGetValue(name, out JsPromise? awaited))
            return awaited.AsValue();
        var promise = new JsPromise(Realm.PromisePrototype);
        if (!HtmlShadowRoot.IsCustomName(name))
            Realm.RejectPromise(
                promise,
                Realm.Materialize(Error("SyntaxError", "whenDefined", Registry, $"\"{name}\" is not a valid custom element name"))
            );
        else if (_definitions.TryGetValue(name, out CustomElementDefinition? known))
            Realm.ResolvePromise(promise, known.Class.AsValue());
        else
            _awaitedNames.Add(name, promise);
        return promise.AsValue();
    }

    private void Define(string name, JsValue given, JsValue options)
    {
        const string Failed = $"Failed to execute 'define' on '{Registry}': ";
        if (given.ObjectOrNull is not JsFunction { IsConstructor: true } made)
            throw JsException.Type(Failed + "constructor argument is not a constructor");
        if (!HtmlShadowRoot.IsCustomName(name))
            throw Error("SyntaxError", "define", Registry, $"\"{name}\" is not a valid custom element name");
        if (_definitions.ContainsKey(name))
            throw Error("NotSupportedError", "define", Registry, $"the name \"{name}\" has already been used with this registry");
        if (_definitionsByClass.ContainsKey(made))
            throw Error("NotSupportedError", "define", Registry, "this constructor has already been used with this registry");
        string localName = name;
        if (options.ObjectOrNull?.Get("extends") is { IsUndefined: false } extended)
        {
            localName = Text(Realm, extended);
            if (HtmlShadowRoot.IsCustomName(localName))
                throw Error("NotSupportedError", "define", Registry, $"\"{localName}\" is a valid custom element name");
            if (!_elementPrototypes.ContainsKey(localName) && !PlainElements.Contains(localName))
                throw Error("NotSupportedError", "define", Registry, $"\"{localName}\" is an HTMLUnknownElement");
        }
        if (made.Get("prototype").ObjectOrNull is not { } prototype)
            throw JsException.Type(Failed + "constructor prototype is not an object");
        JsFunction? connected = Callback("connectedCallback");
        JsFunction? disconnected = Callback("disconnectedCallback");
        JsFunction? adopted = Callback("adoptedCallback");
        JsFunction? attributeChanged = Callback("attributeChangedCallback");
        HashSet<string> observed = attributeChanged is null ? [] : Names("observedAttributes");
        HashSet<string> disabled = Names("disabledFeatures");
        bool isFormAssociated = Operations.ToBoolean(made.Get("formAssociated"));
        var definition = new CustomElementDefinition(name, localName, made)
        {
            Connected = connected,
            Disconnected = disconnected,
            Adopted = adopted,
            AttributeChanged = attributeChanged,
            Observed = observed,
            DisablesInternals = disabled.Contains("internals"),
            DisablesShadow = disabled.Contains("shadow"),
            IsFormAssociated = isFormAssociated,
            FormAssociated = isFormAssociated ? Callback("formAssociatedCallback") : null,
            FormDisabled = isFormAssociated ? Callback("formDisabledCallback") : null,
            FormReset = isFormAssociated ? Callback("formResetCallback") : null,
        };
        // A getter of the class may have defined the name meanwhile.
        if (!_definitions.TryAdd(name, definition))
            throw Error("NotSupportedError", "define", Registry, $"the name \"{name}\" has already been used with this registry");
        _definitionsByClass[made] = definition;
        _tellsDisabled |= definition.FormDisabled is not null;
        Heap.Allocate(Heap.ObjectBytes * 3 + Heap.StringBytes(name.Length));
        if (_undefinedNames.Remove(name))
            UpgradeIn(Document, definition);
        if (_awaitedNames.Remove(name, out JsPromise? promise))
            Realm.ResolvePromise(promise, made.AsValue());

        JsFunction? Callback(string member)
        {
            JsValue value = prototype.Get(member);
            return value.IsUndefined
                ? null
                : value.ObjectOrNull as JsFunction ?? throw JsException.Type($"{Failed}\"{member}\" is not a function");
        }

        HashSet<string> Names(string member)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            JsValue value = made.Get(member);
            if (value.IsUndefined)
                return names;
            if (value.ObjectOrNull?.Get(Realm.SymbolIterator).ObjectOrNull is not JsFunction iterate)
                throw JsException.Type(Failed + "The provided value cannot be converted to a sequence.");
            IteratorRecord
                .From(Realm, value, iterate)
                .ForEach(item =>
                {
                    Heap.Allocate(Heap.HeaderBytes);
                    names.Add(Text(Realm, item));
                });
            return names;
        }
    }

    // Elements of HTML that have no interface of their own.
    private static readonly HashSet<string> PlainElements = new(StringComparer.Ordinal)
    {
        "abbr",
        "address",
        "article",
        "aside",
        "b",
        "bdi",
        "bdo",
        "cite",
        "code",
        "dd",
        "dfn",
        "dt",
        "em",
        "figcaption",
        "figure",
        "footer",
        "header",
        "hgroup",
        "i",
        "kbd",
        "main",
        "mark",
        "nav",
        "noscript",
        "rp",
        "rt",
        "ruby",
        "s",
        "samp",
        "search",
        "section",
        "small",
        "strong",
        "sub",
        "summary",
        "sup",
        "u",
        "var",
        "wbr",
    };

    // The definition that an element's name, or for one of HTML's own its `is`, stands for.
    private CustomElementDefinition? DefinitionFor(HtmlElement element)
    {
        if (_definitions.Count == 0 || element.IsSvg || element.IsMathMl || element.Foreign is not null)
            return null;
        if (_definitions.TryGetValue(element.LocalName, out CustomElementDefinition? known) && known.IsAutonomous)
            return known;
        return
            IsValueOf(element) is { } name
            && _definitions.TryGetValue(name, out CustomElementDefinition? extended)
            && !extended.IsAutonomous
            && extended.LocalName == element.LocalName
            ? extended
            : null;
    }

    // What an element was made to be: createElement's option, which no attribute shows, or its attribute.
    private static string? IsValueOf(HtmlElement element) =>
        (element.RuntimeData as DomNode)?.Is ?? (element.AttributeCount > 0 ? element.GetAttributeValue("is") : null);

    private static CustomElementDefinition? DefinitionOf(HtmlElement element) =>
        element.CustomState == CustomElementState.Custom ? (element.RuntimeData as DomNode)?.Definition : null;

    // `new` of a class that extends one of HTML's element interfaces (HTML §3.2.3): a new element of the name it is defined
    // for, or the one it takes over. The interface is that of the tags, or HTMLElement itself.
    private JsValue NewElement(string type, string[]? tags, JsObject newTarget)
    {
        if (
            !_definitionsByClass.TryGetValue(newTarget, out CustomElementDefinition? definition)
            || (
                definition.IsAutonomous ? tags is not null
                : tags is null ? _elementPrototypes.ContainsKey(definition.LocalName)
                : !tags.Contains(definition.LocalName)
            )
        )
            throw JsException.Type($"Failed to construct '{type}': Illegal constructor");
        JsObject prototype = Realm.PrototypeFor(
            newTarget,
            _elementPrototypes.GetValueOrDefault(definition.LocalName, HtmlElementPrototype)
        );
        DomNode wrapper;
        if (definition.Upgrading.Count > 0)
        {
            if (definition.Upgrading[^1] is not { } waiting)
                throw JsException.Type($"Failed to construct '{type}': This instance is already constructed");
            definition.Upgrading[^1] = null;
            wrapper = (DomNode)Wrap(waiting).AsObject;
        }
        else
        {
            HtmlElement element = Document.CreateElement(definition.LocalName);
            Heap.Allocate(SizeOf(element));
            wrapper = (DomNode)Wrap(element).AsObject;
            wrapper.Definition = definition;
            element.IsFormAssociated = definition.IsFormAssociated;
            if (!definition.IsAutonomous)
                wrapper.Is = definition.Name;
            element.CustomState = CustomElementState.Custom;
        }
        wrapper.SetPrototype(prototype);
        return wrapper.AsValue();
    }

    // createElement for an element of HTML in the page's document: one that is defined is made by its class.
    private JsValue NewElement(HtmlDocument document, string name, JsValue options)
    {
        string? extended =
            options.IsString ? Text(Realm, options)
            : options.ObjectOrNull?.Get("is") is { IsUndefined: false } given ? Text(Realm, given)
            : null;
        bool isOurs = ReferenceEquals(document, Document);
        if (
            !isOurs
            || !_definitions.TryGetValue(extended ?? name, out CustomElementDefinition? definition)
            || definition.LocalName != name
        )
        {
            JsValue made = Made(document.CreateElement(name));
            if (extended is not null)
                This(made).Is = extended;
            return made;
        }
        if (!definition.IsAutonomous)
        {
            JsValue made = Made(document.CreateElement(name));
            This(made).Is = extended;
            Upgrade((HtmlElement)This(made).Node, definition);
            return made;
        }
        try
        {
            JsValue made = definition.Class.Construct([], definition.Class);
            HtmlElement element =
                (made.ObjectOrNull as DomNode)?.Node as HtmlElement
                ?? throw JsException.Type("The result must implement HTMLElement interface");
            string? wrong =
                element.AttributeCount > 0 ? "The result must not have attributes"
                : element.FirstChild is not null ? "The result must not have children"
                : element.ParentNode is not null ? "The result must not have a parent"
                : !ReferenceEquals(element.OwnerDocument, document) ? "The result must be in the same document"
                : element.LocalName != name ? "The result must have the same localName"
                : null;
            if (wrong is not null)
                throw Realm.DomException("NotSupportedError", $"Failed to construct 'CustomElement': {wrong}");
            return made;
        }
        catch (JsException e)
        {
            Failed(Engine.ErrorOf(e));
            HtmlElement element = document.CreateElement(name);
            element.CustomState = CustomElementState.Failed;
            return Made(element);
        }
    }

    // Reactions.

    private void Enqueue(HtmlElement element, JsFunction? callback, params JsValue[] arguments)
    {
        Heap.Allocate(ReactionBytes + (long)arguments.Length * Heap.ValueBytes);
        if (!_reactions.TryGetValue(element, out Queue<Reaction>? due))
            _reactions.Add(element, due = new Queue<Reaction>());
        due.Enqueue(new Reaction(callback, arguments));
        _reacting.Add(element);
        if (_isReactionAsked)
            return;
        _isReactionAsked = true;
        Realm.Enqueue(new ReactionJob(this));
    }

    // Runs what became due since a script's call began.
    private void React(int from)
    {
        for (int i = from; i < _reacting.Count; i++)
        {
            Heap.Step();
            HtmlElement element = _reacting[i];
            while (_reactions.TryGetValue(element, out Queue<Reaction>? due))
            {
                Reaction next = due.Dequeue();
                if (due.Count == 0)
                    _reactions.Remove(element);
                if (next.Callback is null)
                {
                    if (DefinitionFor(element) is { } definition)
                        Upgrade(element, definition);
                    continue;
                }
                try
                {
                    next.Callback.Call(Wrap(element), next.Arguments);
                }
                catch (JsException e)
                {
                    Failed(Engine.ErrorOf(e));
                }
            }
        }
        _reacting.RemoveRange(from, _reacting.Count - from);
    }

    private void MayUpgrade(HtmlElement element)
    {
        if (
            _definitions.Count > 0
            && element.CustomState == CustomElementState.Undefined
            && (element.MayBeCustom || (element.RuntimeData as DomNode)?.Is is not null)
            && element.OwnerDocument is { Inert: null }
            && DefinitionFor(element) is not null
        )
            Enqueue(element, null);
    }

    // The elements in a tree, shadow trees included, that a class is defined for and has not taken over: any class, or one that
    // was just defined, for the others may wait for their turn in a queue around this.
    private void UpgradeIn(HtmlNode root, CustomElementDefinition? defined = null)
    {
        if (_definitions.Count == 0)
            return;
        foreach (HtmlNode node in FlatTree.ComposedDescendants(root))
        {
            Heap.Step();
            if (node is HtmlElement element && (defined is null || ReferenceEquals(DefinitionFor(element), defined)))
                MayUpgrade(element);
        }
    }

    // HTML §4.13.5: the element becomes one of the class, which is told of its attributes and that it is in the page.
    private void Upgrade(HtmlElement element, CustomElementDefinition definition)
    {
        if (element.CustomState != CustomElementState.Undefined)
            return;
        var wrapper = (DomNode)Wrap(element).AsObject;
        wrapper.Definition = definition;
        element.CustomState = CustomElementState.Upgrading;
        if (definition.AttributeChanged is { } changed && definition.Observed.Count > 0)
            foreach (HtmlAttribute attribute in element.Attributes.ToArray())
                if (definition.Observed.Contains(attribute.Name))
                    Enqueue(element, changed, attribute.Name, JsValue.Null, attribute.Value, JsValue.Null);
        if (definition.Connected is { } connected && ComposedRootOf(element) is HtmlDocument)
            Enqueue(element, connected);
        definition.Upgrading.Add(element);
        try
        {
            if (definition.DisablesShadow && element.ShadowRoot is not null)
                throw Realm.DomException("NotSupportedError", "The element already has a shadow root");
            JsValue made = definition.Class.Construct([], definition.Class);
            if (!ReferenceEquals(made.ObjectOrNull, wrapper))
                throw JsException.Type("The custom element constructor did not produce the element being upgraded.");
        }
        catch (JsException e)
        {
            wrapper.Definition = null;
            _reactions.Remove(element);
            element.CustomState = CustomElementState.Failed;
            Failed(Engine.ErrorOf(e));
            return;
        }
        finally
        {
            definition.Upgrading.RemoveAt(definition.Upgrading.Count - 1);
        }
        element.CustomState = CustomElementState.Custom;
        Page.Styles.DefinedChanged(element);
        if (definition.IsFormAssociated)
        {
            element.IsFormAssociated = true;
            NameVersion = ++_changes;
            FormOwnerChanged(element);
            DisabledChanged(element);
        }
    }

    // A form-associated element is told when it, or a fieldset around it, is disabled or no longer is.
    private void DisabledChanged(HtmlElement element)
    {
        if (DefinitionOf(element) is not { FormDisabled: { } told })
            return;
        DomNode wrapper = This(Wrap(element));
        bool isDisabled = FormStates.IsDisabled(element);
        if (wrapper.ToldDisabled == isDisabled)
            return;
        wrapper.ToldDisabled = isDisabled;
        Enqueue(element, told, isDisabled);
    }

    // A form-associated element is told when it gets another form.
    private void FormOwnerChanged(HtmlElement element)
    {
        if (DefinitionOf(element) is not { IsFormAssociated: true, FormAssociated: { } associated })
            return;
        DomNode wrapper = This(Wrap(element));
        HtmlElement? form = FormOf(element);
        if (ReferenceEquals(form, wrapper.ToldForm))
            return;
        wrapper.ToldForm = form;
        Enqueue(element, associated, Wrap(form));
    }

    private void Connected(HtmlElement element)
    {
        if (DefinitionOf(element) is { } definition)
        {
            if (definition.Connected is { } connected)
                Enqueue(element, connected);
            FormOwnerChanged(element);
            DisabledChanged(element);
        }
        else if (element.CustomState == CustomElementState.Undefined && element.MayBeCustom)
        {
            if (DefinitionFor(element) is not null)
                Enqueue(element, null);
            else
                RememberUndefined(element);
        }
    }

    private void RememberUndefined(HtmlElement element)
    {
        if (_undefinedNames.Add(element.LocalName.Contains('-') ? element.LocalName : IsValueOf(element) ?? ""))
            Heap.Allocate(Heap.ObjectBytes);
    }

    private void Disconnected(HtmlElement element)
    {
        if (DefinitionOf(element) is not { } definition)
            return;
        if (definition.Disconnected is { } disconnected)
            Enqueue(element, disconnected);
        FormOwnerChanged(element);
        DisabledChanged(element);
    }

    private void CustomAttributeChanged(HtmlElement element, string name, string? oldValue, string? value)
    {
        if (oldValue is null != value is null && name.Equals("disabled", StringComparison.OrdinalIgnoreCase))
        {
            DisabledChanged(element);
            if (_tellsDisabled && element.LocalName == "fieldset")
                foreach (HtmlElement inside in Elements(element))
                {
                    Heap.Step();
                    DisabledChanged(inside);
                }
        }
        if (
            DefinitionOf(element) is { AttributeChanged: { } changed } definition
            && definition.Observed.Contains(name.ToLowerInvariant())
        )
            Enqueue(
                element,
                changed,
                name.ToLowerInvariant(),
                oldValue is null ? JsValue.Null : oldValue,
                value is null ? JsValue.Null : value,
                JsValue.Null
            );
    }

    private void TraceCustomElements(HeapTracer tracer)
    {
        foreach ((string name, CustomElementDefinition definition) in _definitions)
        {
            tracer.Add(Heap.ObjectBytes * 3 + Heap.StringBytes(name.Length));
            tracer.Visit(definition.Class);
            foreach (JsFunction? callback in definition.Callbacks)
                tracer.Visit(callback);
        }
        foreach ((string name, JsPromise promise) in _awaitedNames)
        {
            tracer.Add(Heap.ObjectBytes + Heap.StringBytes(name.Length));
            tracer.Visit(promise);
        }
        tracer.Add((long)_undefinedNames.Count * Heap.ObjectBytes + (long)_reacting.Count * IntPtr.Size);
        foreach ((HtmlElement element, Queue<Reaction> due) in _reactions)
        {
            TraceTree(tracer, element);
            foreach (Reaction reaction in due)
            {
                tracer.Add(ReactionBytes);
                foreach (JsValue value in reaction.Arguments)
                    tracer.Visit(value);
            }
        }
    }

    private sealed class ReactionJob(DomBindings dom) : Microtask(Heap.ObjectBytes)
    {
        public override void Run(Realm realm)
        {
            dom._isReactionAsked = false;
            dom.React(0);
        }

        internal override void Trace(HeapTracer tracer) => tracer.Add(Heap.ObjectBytes);
    }
}

/// <summary>What a script defined for a custom element's name (HTML §4.13.3).</summary>
internal sealed class CustomElementDefinition(string name, string localName, JsFunction made)
{
    public string Name { get; } = name;

    /// <summary>The name of its elements: an own one, or that of the element of HTML it extends.</summary>
    public string LocalName { get; } = localName;

    public JsFunction Class { get; } = made;

    public bool IsAutonomous => Name == LocalName;

    public JsFunction? Connected { get; init; }

    public JsFunction? Disconnected { get; init; }

    public JsFunction? Adopted { get; init; }

    public JsFunction? AttributeChanged { get; init; }

    public JsFunction? FormAssociated { get; init; }

    public JsFunction? FormDisabled { get; init; }

    public JsFunction? FormReset { get; init; }

    public IEnumerable<JsFunction?> Callbacks =>
        [Connected, Disconnected, Adopted, AttributeChanged, FormAssociated, FormDisabled, FormReset];

    public required HashSet<string> Observed { get; init; }

    public bool DisablesInternals { get; init; }

    public bool DisablesShadow { get; init; }

    public bool IsFormAssociated { get; init; }

    /// <summary>The elements its class is taking over, the innermost last: null once its constructor reached HTMLElement's.</summary>
    public List<HtmlElement?> Upgrading { get; } = [];
}
