using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Shadow trees (DOM §4.8, HTML §4.12.4): attachShadow and the root it gives, slots with what they show, and the parts of an
// element. A closed root is given to the script that made it alone: no member leads to it.
internal sealed partial class DomBindings
{
    private readonly JsObject _shadowRootPrototype;

    // The slots whose nodes changed since the observers were last told, in the order they did.
    private List<HtmlElement>? _changedSlots;

    /// <summary>Whether a node is in the document the page shows, in one of its shadow trees or outside them.</summary>
    internal static bool IsInPage(HtmlNode node) => ComposedRootOf(node) is HtmlDocument { Inert: null };

    // Whether it is in the document itself, where ids and names count for the document.
    private static bool IsInDocument(HtmlNode node) => RootOf(node) is HtmlDocument { Inert: null };

    internal static HtmlNode ComposedRootOf(HtmlNode node)
    {
        HtmlNode root = RootOf(node);
        while (root is HtmlShadowRoot shadow)
            root = RootOf(shadow.Host);
        return root;
    }

    private void AddShadowTrees()
    {
        JsObject p = ElementPrototype;
        Method(p, "attachShadow", 1, static (realm, self, arguments) => Of(realm).AttachShadow(ElementThis(self), arguments));
        Getter(
            p,
            "shadowRoot",
            static (realm, self, _) => ElementThis(self).ShadowRoot is { IsOpen: true } root ? Of(realm).Wrap(root) : JsValue.Null
        );
        Reflect(p, "slot");
        foreach (JsObject shown in new[] { ElementPrototype, TextPrototype })
            Getter(
                shown,
                "assignedSlot",
                static (realm, self, _) =>
                    This(self).Node is { ParentNode: HtmlElement { ShadowRoot: { IsOpen: true } root } } node
                        ? Of(realm).Wrap(root.SlotOf(node))
                        : JsValue.Null
            );
        Getter(
            p,
            "part",
            static (realm, self, _) =>
                (ElementWrapper(self).Part ??= new DomTokens(Of(realm)._tokenListPrototype, ElementThis(self), "part")).AsValue(),
            static (realm, self, arguments) =>
            {
                SetAttribute(ElementThis(self), "part", Text(realm, Argument(arguments, 0)));
                return JsValue.Undefined;
            }
        );
        foreach (JsObject owner in new[] { ElementPrototype, _shadowRootPrototype })
        {
            string type = ReferenceEquals(owner, ElementPrototype) ? "Element" : "ShadowRoot";
            Method(
                owner,
                "setHTMLUnsafe",
                1,
                (realm, self, arguments) =>
                {
                    HtmlNode node = ParentThis(self).Node;
                    RequireArguments(arguments, 1, "setHTMLUnsafe", type);
                    HtmlNode target = (node as HtmlElement)?.TemplateContent ?? node;
                    HtmlElement context = (node as HtmlShadowRoot)?.Host ?? (HtmlElement)node;
                    DomBindings dom = Of(realm);
                    HtmlDocumentFragment parsed = dom.Parse(
                        Checked(realm, arguments[0], TrustedKind.Html, type, "setHTMLUnsafe", isMethod: true),
                        context,
                        RunsScriptsIn(target),
                        allowsShadowTrees: true
                    );
                    dom.ReplaceAll(target, parsed.FirstChild is null ? null : parsed);
                    return JsValue.Undefined;
                }
            );
            Method(owner, "getHTML", 0, static (realm, self, arguments) => MarkupWithShadowTrees(realm, self, arguments));
        }
        AddShadowRoot();
        AddSlot(ElementType("HTMLSlotElement", "slot"));
    }

    private static JsValue MarkupWithShadowTrees(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        HtmlNode node = ParentThis(self).Node;
        bool isSerializable = false;
        var roots = new HashSet<HtmlShadowRoot>(ReferenceEqualityComparer.Instance);
        if (Argument(arguments, 0).ObjectOrNull is { } options)
        {
            isSerializable = Operations.ToBoolean(options.Get("serializableShadowRoots"));
            if (
                options.Get("shadowRoots") is { IsUndefined: false } given
                && given.ObjectOrNull?.Get(realm.SymbolIterator).ObjectOrNull is JsFunction iterate
            )
                IteratorRecord
                    .From(realm, given, iterate)
                    .ForEach(value =>
                    {
                        Heap.Allocate(Heap.HeaderBytes);
                        if ((value.ObjectOrNull as DomNode)?.Node is HtmlShadowRoot root)
                            roots.Add(root);
                    });
        }
        return DomMarkup.Inner(node, root => isSerializable && root.IsSerializable || roots.Contains(root));
    }

    private JsValue AttachShadow(HtmlElement host, ReadOnlySpan<JsValue> arguments)
    {
        const string Failed = "Failed to execute 'attachShadow' on 'Element': ";
        RequireArguments(arguments, 1, "attachShadow", "Element");
        if (arguments[0].ObjectOrNull is not { } init)
            throw JsException.Type(Failed + "The provided value is not of type 'ShadowRootInit'.");
        bool isClonable = Operations.ToBoolean(init.Get("clonable"));
        bool delegatesFocus = Operations.ToBoolean(init.Get("delegatesFocus"));
        string mode = Choice("mode", null, "ShadowRootMode", "open", "closed");
        bool isSerializable = Operations.ToBoolean(init.Get("serializable"));
        string assignment = Choice("slotAssignment", "named", "SlotAssignmentMode", "named", "manual");
        if (!HtmlShadowRoot.CanHost(host))
            throw Error("NotSupportedError", "attachShadow", "Element", "This element does not support attachShadow");
        if (DefinitionFor(host) is { DisablesShadow: true })
            throw Error(
                "NotSupportedError",
                "attachShadow",
                "Element",
                "attachShadow() is disabled by disabledFeatures static field."
            );
        bool isOpen = mode == "open";
        if (host.ShadowRoot is { } known)
        {
            if (!known.IsDeclarative || known.IsOpen != isOpen)
                throw Error(
                    "NotSupportedError",
                    "attachShadow",
                    "Element",
                    "Shadow root cannot be created on a host which already hosts a shadow tree."
                );
            RemoveAll(known);
            known.IsDeclarative = false;
            return Wrap(known);
        }
        var root = new HtmlShadowRoot(host, isOpen)
        {
            DelegatesFocus = delegatesFocus,
            IsClonable = isClonable,
            IsSerializable = isSerializable,
            IsManual = assignment == "manual",
        };
        Heap.Allocate(SizeOf(root));
        host.AttachShadow(root);
        return Wrap(root);

        string Choice(string name, string? initial, string type, string first, string second)
        {
            JsValue given = init.Get(name);
            if (given.IsUndefined)
                return initial
                    ?? throw JsException.Type(
                        $"{Failed}Failed to read the '{name}' property from 'ShadowRootInit': Required member is undefined."
                    );
            string value = Text(Realm, given);
            return value == first || value == second
                ? value
                : throw JsException.Type(
                    $"{Failed}Failed to read the '{name}' property from 'ShadowRootInit': The provided value '{RuntimeIssues.Cut(value)}' is not a valid enum value of type {type}."
                );
        }
    }

    private static HtmlShadowRoot ShadowThis(JsValue self) =>
        (self.ObjectOrNull as DomNode)?.Node as HtmlShadowRoot ?? throw JsException.Type("Illegal invocation");

    private void AddShadowRoot()
    {
        JsObject p = _shadowRootPrototype;
        Interface("ShadowRoot", p, (JsObject)FragmentPrototype.Get("constructor").ObjectOrNull!, null);
        AddElementsAt(p);
        AddElementsAt(DocumentPrototype);
        Getter(p, "mode", static (_, self, _) => ShadowThis(self).IsOpen ? "open" : "closed");
        Getter(p, "host", static (realm, self, _) => Of(realm).Wrap(ShadowThis(self).Host));
        Getter(p, "delegatesFocus", static (_, self, _) => ShadowThis(self).DelegatesFocus);
        Getter(p, "slotAssignment", static (_, self, _) => ShadowThis(self).IsManual ? "manual" : "named");
        Getter(p, "clonable", static (_, self, _) => ShadowThis(self).IsClonable);
        Getter(p, "serializable", static (_, self, _) => ShadowThis(self).IsSerializable);
        Getter(
            p,
            "activeElement",
            static (realm, self, _) =>
            {
                HtmlShadowRoot root = ShadowThis(self);
                return
                    Of(realm).Page.FocusedElement is { } focused
                    && Retarget(focused, root) is HtmlElement shown
                    && ReferenceEquals(RootOf(shown), root)
                    ? Of(realm).Wrap(shown)
                    : JsValue.Null;
            }
        );
        Getter(
            p,
            "innerHTML",
            static (_, self, _) => DomMarkup.Inner(ShadowThis(self)),
            static (realm, self, arguments) =>
            {
                HtmlShadowRoot root = ShadowThis(self);
                DomBindings dom = Of(realm);
                JsValue value = Argument(arguments, 0);
                HtmlDocumentFragment parsed = dom.Parse(
                    Checked(realm, value.IsNull ? "" : value, TrustedKind.Html, "ShadowRoot", "innerHTML"),
                    root.Host,
                    RunsScriptsIn(root)
                );
                dom.ReplaceAll(root, parsed.FirstChild is null ? null : parsed);
                return JsValue.Undefined;
            }
        );
    }

    private void AddSlot(JsObject p)
    {
        Reflect(p, "name");
        Method(
            p,
            "assignedNodes",
            0,
            static (realm, self, arguments) => Of(realm).Shown(ElementThis(self), arguments, static _ => true)
        );
        Method(
            p,
            "assignedElements",
            0,
            static (realm, self, arguments) => Of(realm).Shown(ElementThis(self), arguments, static node => node is HtmlElement)
        );
        Method(
            p,
            "assign",
            0,
            static (realm, self, arguments) =>
            {
                HtmlElement slot = ElementThis(self);
                var nodes = new HtmlNode[arguments.Length];
                Heap.Allocate((long)nodes.Length * IntPtr.Size);
                for (int i = 0; i < nodes.Length; i++)
                    nodes[i] = (arguments[i].ObjectOrNull as DomNode)?.Node is { } node and (HtmlElement or HtmlTextNode)
                        ? node
                        : throw JsException.Type(
                            "Failed to execute 'assign' on 'HTMLSlotElement': The provided value is not of type '(Element or Text)'."
                        );
                if (RootOf(slot) is not HtmlShadowRoot { IsManual: true } root)
                    return JsValue.Undefined;
                List<HtmlElement> changed = root.AssignTo(slot, nodes, out int steps);
                Heap.Step(nodes.Length + steps);
                foreach (HtmlElement other in changed)
                    Of(realm).SlotChanged(other);
                if (changed.Count > 0)
                    Of(realm).Page.Styles.SlotsAssigned(root.Host);
                return JsValue.Undefined;
            }
        );
    }

    // What a slot shows: the host's nodes assigned to it or, with flatten, what these slots show in their turn, and its own
    // content where there is none.
    private JsValue Shown(HtmlElement slot, ReadOnlySpan<JsValue> arguments, Func<HtmlNode, bool> belongs)
    {
        bool flatten = Argument(arguments, 0).ObjectOrNull is { } options && Operations.ToBoolean(options.Get("flatten"));
        var shown = new JsArray(Realm.ArrayPrototype);
        var pending = new Stack<HtmlNode>();
        Open(slot);
        while (pending.TryPop(out HtmlNode? node))
        {
            Heap.Step();
            if (flatten && node is HtmlElement inner && HtmlShadowRoot.IsSlot(inner) && RootOf(inner) is HtmlShadowRoot)
                Open(inner);
            else if (belongs(node))
                shown.Append(Wrap(node));
        }
        return shown.AsValue();

        void Open(HtmlElement opened)
        {
            if (RootOf(opened) is not HtmlShadowRoot root)
                return;
            IReadOnlyList<HtmlNode> nodes = root.AssignedTo(opened);
            Heap.Step(nodes.Count);
            for (int i = nodes.Count - 1; i >= 0; i--)
                pending.Push(nodes[i]);
            if (nodes.Count > 0 || !flatten)
                return;
            for (HtmlNode? child = opened.LastChild; child is not null; child = child.PreviousSibling)
            {
                Heap.Step();
                if (child is HtmlElement or HtmlTextNode)
                    pending.Push(child);
            }
        }
    }

    // Signals of a slot (DOM §4.2.2.5): the slots are told together, after the observers.
    private void SlotChanged(HtmlElement? slot)
    {
        if (slot is null)
            return;
        Heap.Step(1 + (_changedSlots?.Count ?? 0) / 16);
        if (_changedSlots?.Contains(slot) == true)
            return;
        Heap.Allocate(IntPtr.Size);
        (_changedSlots ??= []).Add(slot);
        AskTelling();
    }

    private void TellSlots()
    {
        if (_changedSlots is not { } slots)
            return;
        _changedSlots = null;
        foreach (HtmlElement slot in slots)
        {
            Heap.Step();
            if (Hears(slot, "slotchange"))
                Dispatch(Make(EventInterface.Event, "slotchange", bubbles: true, cancelable: false), slot);
        }
    }

    // A child came to or left a parent: the slots whose nodes that changes.
    private void SlotsMoved(HtmlNode parent, HtmlNode child)
    {
        if (parent.OwnerDocument is not { HasShadowTrees: true })
            return;
        if (parent is HtmlElement { ShadowRoot: { } shown } && child is HtmlElement or HtmlTextNode)
            SlotChanged(shown.SlotFor(child));
        if (RootOf(parent) is not HtmlShadowRoot root)
            return;
        if (parent is HtmlElement holder && HtmlShadowRoot.IsSlot(holder) && root.AssignedTo(holder).Count == 0)
            SlotChanged(holder);
        if (child is not HtmlElement added)
            return;
        // The slot of a name is its first: one that comes or goes changes what another shows.
        HashSet<string>? names = null;
        foreach (HtmlElement slot in Elements(added).Prepend(added).Where(HtmlShadowRoot.IsSlot))
            if (root.IsManual)
            {
                if (root.IsGivenShown(slot))
                    SlotChanged(slot);
            }
            else if ((names ??= new(StringComparer.Ordinal)).Add(HtmlShadowRoot.NameOf(slot)))
                SlotOfNameChanged(root, HtmlShadowRoot.NameOf(slot));
    }

    // Another slot may be the one of a name now, which is told where the host has nodes for it.
    private void SlotOfNameChanged(HtmlShadowRoot root, string name)
    {
        for (HtmlNode? node = root.Host.FirstChild; node is not null; node = node.NextSibling)
        {
            Heap.Step();
            if (!HtmlShadowRoot.AsksFor(name, node))
                continue;
            (HtmlElement? before, HtmlElement? now) = root.SlotsBeforeAndNow(name, out int steps);
            Heap.Step(1 + steps / 8);
            if (ReferenceEquals(before, now))
                return;
            // They are told in the order of the tree.
            if (before is not null && now is not null && PositionOf(before, now).HasFlag(TreePosition.Preceding))
                (before, now) = (now, before);
            SlotChanged(now);
            SlotChanged(before);
            return;
        }
    }

    private void SlotNameChanged(HtmlElement element, string name, string? oldValue)
    {
        if (element.OwnerDocument is not { HasShadowTrees: true })
            return;
        if (
            name.Equals("slot", StringComparison.OrdinalIgnoreCase)
            && element.ParentNode is HtmlElement { ShadowRoot: { IsManual: false } root }
        )
        {
            SlotChanged(root.SlotNamed(oldValue ?? ""));
            SlotChanged(root.SlotOf(element));
        }
        else if (
            name.Equals("name", StringComparison.OrdinalIgnoreCase)
            && HtmlShadowRoot.IsSlot(element)
            && RootOf(element) is HtmlShadowRoot { IsManual: false } tree
        )
        {
            SlotOfNameChanged(tree, oldValue ?? "");
            SlotOfNameChanged(tree, HtmlShadowRoot.NameOf(element));
        }
    }
}
