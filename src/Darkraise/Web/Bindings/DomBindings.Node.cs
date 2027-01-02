using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// EventTarget's registration, Node, CharacterData, the ParentNode and ChildNode mixins, the tree members of Element,
// and the NodeList and HTMLCollection prototypes.
internal sealed partial class DomBindings
{
    // EventTarget: DomBindings.Events.cs dispatches to its listeners.

    private void AddEventTarget()
    {
        Method(
            EventTargetPrototype,
            "addEventListener",
            2,
            static (realm, self, arguments) => Listen(realm, self, arguments, true)
        );
        Method(
            EventTargetPrototype,
            "removeEventListener",
            2,
            static (realm, self, arguments) => Listen(realm, self, arguments, false)
        );
    }

    private static JsValue Listen(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments, bool add)
    {
        string method = add ? "addEventListener" : "removeEventListener";
        RequireArguments(arguments, 2, method, "EventTarget");
        if (arguments[1] is { ObjectOrNull: null, IsUndefined: false, IsNull: false })
            throw JsException.Type($"Failed to execute '{method}' on 'EventTarget': parameter 2 is not of type 'Object'.");
        EventListeners? listeners = Of(realm).ListenersOf(self, add);
        if (listeners is null || arguments[1].ObjectOrNull is not { } callback)
            return JsValue.Undefined;
        string type = Text(realm, arguments[0]);
        DomBindings dom = Of(realm);
        // The wheel scrolls without waiting for the root targets' listeners, unless they ask for it (as Chrome has it).
        var node = (self.ObjectOrNull as DomNode)?.Node;
        bool passive = type == "wheel" && node is null or HtmlDocument or HtmlElement { LocalName: "html" or "body" };
        bool capture;
        bool once = false;
        DomAbortSignal? signal = null;
        JsValue options = Argument(arguments, 2);
        if (options.ObjectOrNull is { } bag)
        {
            capture = Operations.ToBoolean(bag.Get("capture"));
            once = Operations.ToBoolean(bag.Get("once"));
            JsValue given = bag.Get("passive");
            if (!given.IsUndefined)
                passive = Operations.ToBoolean(given);
            if (add && bag.Get("signal") is { IsUndefined: false } ends)
                signal =
                    ends.ObjectOrNull as DomAbortSignal
                    ?? throw JsException.Type(
                        "Failed to execute 'addEventListener' on 'EventTarget': Failed to read the 'signal' property from 'AddEventListenerOptions': Failed to convert value to 'AbortSignal'."
                    );
        }
        else
            capture = Operations.ToBoolean(options);
        EventListener? known = listeners.Find(type, callback, capture);
        if (add && known is null && signal is not { IsAborted: true })
        {
            var listener = new EventListener(type, callback, capture, once, passive);
            listeners.Add(listener);
            signal?.Removes(listeners, listener);
            if (self.ObjectOrNull is MediaList list)
                dom.Watch(list);
        }
        else if (!add && known is not null)
            listeners.Remove(known);
        return JsValue.Undefined;
    }

    // Node.

    private void AddNode()
    {
        JsObject p = NodePrototype;
        Getter(p, "nodeType", static (_, self, _) => NodeType(This(self).Node));
        Getter(p, "nodeName", static (_, self, _) => NodeName(This(self).Node));
        Getter(
            p,
            "nodeValue",
            static (_, self, _) => This(self).Node is HtmlTextNode or HtmlComment ? This(self).Node.NodeValue! : JsValue.Null,
            static (realm, self, arguments) =>
            {
                HtmlNode node = This(self).Node;
                if (node is HtmlTextNode or HtmlComment)
                    node.NodeValue = NullableText(realm, Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        Getter(p, "textContent", static (realm, self, _) => TextContent(This(self).Node), SetTextContent);
        Getter(p, "parentNode", static (realm, self, _) => Of(realm).Wrap(This(self).Node.ParentNode));
        Getter(p, "parentElement", static (realm, self, _) => Of(realm).Wrap(This(self).Node.ParentNode as HtmlElement));
        Getter(p, "childNodes", static (realm, self, _) => Of(realm).ChildNodesOf(This(self)));
        Getter(p, "firstChild", static (realm, self, _) => Of(realm).Wrap(This(self).Node.FirstChild));
        Getter(p, "lastChild", static (realm, self, _) => Of(realm).Wrap(This(self).Node.LastChild));
        Getter(p, "previousSibling", static (realm, self, _) => Of(realm).Wrap(This(self).Node.PreviousSibling));
        Getter(p, "nextSibling", static (realm, self, _) => Of(realm).Wrap(This(self).Node.NextSibling));
        Getter(
            p,
            "ownerDocument",
            static (realm, self, _) =>
                This(self).Node is HtmlDocument ? JsValue.Null : Of(realm).Wrap(This(self).Node.OwnerDocument)
        );
        Getter(p, "isConnected", static (_, self, _) => ComposedRootOf(This(self).Node) is HtmlDocument);
        Method(p, "hasChildNodes", 0, static (_, self, _) => This(self).Node.FirstChild is not null);
        Method(
            p,
            "getRootNode",
            0,
            static (realm, self, arguments) =>
                Argument(arguments, 0).ObjectOrNull is { } options && Operations.ToBoolean(options.Get("composed"))
                    ? Of(realm).Wrap(ComposedRootOf(This(self).Node))
                    : Of(realm).Wrap(RootOf(This(self).Node))
        );
        Method(
            p,
            "contains",
            1,
            static (_, self, arguments) =>
            {
                HtmlNode node = This(self).Node;
                if ((Argument(arguments, 0).ObjectOrNull as DomNode)?.Node is not { } other)
                    return false;
                for (HtmlNode? n = other; n is not null; n = n.ParentNode)
                {
                    Heap.Step();
                    if (ReferenceEquals(n, node))
                        return true;
                }
                return false;
            }
        );
        Method(
            p,
            "isSameNode",
            1,
            static (_, self, arguments) => ReferenceEquals(Argument(arguments, 0).ObjectOrNull, self.ObjectOrNull)
        );
        Method(
            p,
            "appendChild",
            1,
            static (realm, self, arguments) =>
            {
                HtmlNode parent = This(self).Node;
                HtmlNode node = NodeArgument(arguments, 0, "appendChild", "Node");
                Of(realm).Insert(parent, node, null, "appendChild");
                return arguments[0];
            }
        );
        Method(
            p,
            "insertBefore",
            2,
            static (realm, self, arguments) =>
            {
                HtmlNode parent = This(self).Node;
                HtmlNode node = NodeArgument(arguments, 0, "insertBefore", "Node");
                HtmlNode? child = NullableNodeArgument(arguments, 1, "insertBefore", "Node");
                Of(realm).Insert(parent, node, child, "insertBefore");
                return arguments[0];
            }
        );
        Method(
            p,
            "removeChild",
            1,
            static (realm, self, arguments) =>
            {
                HtmlNode parent = This(self).Node;
                HtmlNode child = NodeArgument(arguments, 0, "removeChild", "Node");
                if (!ReferenceEquals(child.ParentNode, parent))
                    throw Of(realm)
                        .Error("NotFoundError", "removeChild", "Node", "The node to be removed is not a child of this node.");
                parent.RemoveChild(child);
                return arguments[0];
            }
        );
        Method(
            p,
            "replaceChild",
            2,
            static (realm, self, arguments) =>
            {
                HtmlNode parent = This(self).Node;
                HtmlNode node = NodeArgument(arguments, 0, "replaceChild", "Node");
                HtmlNode child = NodeArgument(arguments, 1, "replaceChild", "Node");
                Of(realm).Replace(parent, child, node, "replaceChild");
                return arguments[1];
            }
        );
        Method(
            p,
            "cloneNode",
            0,
            static (realm, self, arguments) =>
            {
                HtmlNode node = This(self).Node;
                if (node is HtmlDocument)
                    throw Of(realm).Error("NotSupportedError", "cloneNode", "Node", "Documents cannot be cloned.");
                if (node is HtmlShadowRoot)
                    throw Of(realm).Error("NotSupportedError", "cloneNode", "Node", "ShadowRoot nodes are not clonable.");
                return Of(realm)
                    .Copy(node, Operations.ToBoolean(Argument(arguments, 0)), node.OwnerDocument ?? Of(realm).Document);
            }
        );
        Method(
            p,
            "normalize",
            0,
            static (_, self, _) =>
            {
                This(self).Dom.Normalize(This(self).Node);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "isEqualNode",
            1,
            static (_, self, arguments) =>
            {
                HtmlNode node = This(self).Node;
                return NullableNodeArgument(arguments, 0, "isEqualNode", "Node") is { } other && AreEqual(node, other);
            }
        );
        Method(
            p,
            "compareDocumentPosition",
            1,
            static (_, self, arguments) =>
                (int)PositionOf(NodeArgument(arguments, 0, "compareDocumentPosition", "Node"), This(self).Node)
        );
        Getter(p, "baseURI", static (_, self, _) => This(self).Dom.BaseUri());
    }

    private JsValue Copy(HtmlNode node, bool deep, HtmlDocument owner) => Wrap(CopyNode(node, deep, owner));

    private HtmlNode CopyNode(HtmlNode node, bool deep, HtmlDocument owner)
    {
        Heap.Allocate(deep ? SubtreeSize(node) : SizeOf(node));
        HtmlNode clone = node.Clone(deep);
        clone.SetOwnerDocument(owner);
        Page.Identity.Guard?.CopyStyles(node, clone);
        CopyNonces(node, clone);
        CopyFields(node, clone);
        CopyUnstarted(node, clone);
        if (owner.Inert is null)
            UpgradeIn(clone);
        DetailsMade(clone);
        if (clone is HtmlElement { LocalName: "details" } details)
            DetailsChanged(details, wasOpen: false);
        return clone;
    }

    // The text that is given the characters of those after it, and keeps its own.
    private HtmlTextNode? _joined;

    // Each run of adjacent texts becomes its first one, and empty texts go.
    private void Normalize(HtmlNode root)
    {
        List<HtmlTextNode> texts = [.. Walk(root).OfType<HtmlTextNode>()];
        Heap.Allocate((long)texts.Count * IntPtr.Size);
        foreach (HtmlTextNode text in texts)
        {
            // It went with the one before it.
            if (text.ParentNode is not { } parent)
                continue;
            if (text.Text.Length == 0)
            {
                parent.RemoveChild(text);
                continue;
            }
            if (text.NextSibling is not HtmlTextNode)
                continue;
            int length = text.Text.Length;
            var whole = new System.Text.StringBuilder(text.Text);
            for (HtmlNode? next = text.NextSibling; next is HtmlTextNode joined; next = next.NextSibling)
            {
                Heap.Step();
                Heap.Allocate(2L * joined.Text.Length);
                whole.Append(joined.Text);
            }
            Heap.Allocate(Heap.StringBytes(whole.Length));
            _joined = text;
            try
            {
                text.Text = whole.ToString();
            }
            finally
            {
                _joined = null;
            }
            while (text.NextSibling is HtmlTextNode next)
            {
                Heap.Step();
                Page.TextJoined(text, length, next);
                int before = length;
                MoveRanges(end => TextSelection.AfterJoin(end, text, before, next));
                length += next.Text.Length;
                parent.RemoveChild(next);
            }
        }
    }

    // The standard's equality of two trees, walked side by side since scripts nest them to any depth. What templates hold
    // does not count.
    private static bool AreEqual(HtmlNode first, HtmlNode second)
    {
        var pending = new Stack<(HtmlNode First, HtmlNode Second)>();
        pending.Push((first, second));
        while (pending.TryPop(out (HtmlNode First, HtmlNode Second) pair))
        {
            Heap.Step();
            if (ReferenceEquals(pair.First, pair.Second))
                continue;
            if (!AreAlike(pair.First, pair.Second) || pair.First.ChildCount != pair.Second.ChildCount)
                return false;
            for (
                (HtmlNode? a, HtmlNode? b) = (pair.First.FirstChild, pair.Second.FirstChild);
                a is not null && b is not null;
                (a, b) = (a.NextSibling, b.NextSibling)
            )
            {
                Heap.Step();
                pending.Push((a, b));
            }
        }
        return true;
    }

    private static bool AreAlike(HtmlNode first, HtmlNode second)
    {
        switch (first, second)
        {
            case (HtmlElement a, HtmlElement b):
                if (
                    LocalNameOf(a) != LocalNameOf(b)
                    || PrefixOf(a) != PrefixOf(b)
                    || NamespaceOf(a) != NamespaceOf(b)
                    || a.AttributeCount != b.AttributeCount
                )
                    return false;
                foreach (HtmlAttribute attribute in a.Attributes)
                {
                    Heap.StepText(attribute.Value.Length);
                    if (b.GetAttributeValue(attribute.Name) != attribute.Value)
                        return false;
                }
                return true;
            case (HtmlTextNode, HtmlTextNode) or (HtmlComment, HtmlComment):
                Heap.StepText(first.NodeValue!.Length);
                return first.NodeValue == second.NodeValue;
            case (HtmlDocumentType a, HtmlDocumentType b):
                return a.Name == b.Name && a.PublicId == b.PublicId && a.SystemId == b.SystemId;
            default:
                return first is HtmlDocument && second is HtmlDocument
                    || first is HtmlDocumentFragment && second is HtmlDocumentFragment;
        }
    }

    // Node's DOCUMENT_POSITION constants.
    [Flags]
    private enum TreePosition
    {
        Same = 0,
        Disconnected = 1,
        Preceding = 2,
        Following = 4,
        Contains = 8,
        ContainedBy = 16,
        ImplementationSpecific = 32,
    }

    // Where a node stands seen from another.
    private static TreePosition PositionOf(HtmlNode node, HtmlNode from)
    {
        if (ReferenceEquals(node, from))
            return TreePosition.Same;
        (HtmlNode a, HtmlNode b) = (node, from);
        int levels = Depth(node) - Depth(from);
        for (; levels > 0; levels--)
            a = a.ParentNode!;
        for (; levels < 0; levels++)
            b = b.ParentNode!;
        if (ReferenceEquals(a, b))
            return ReferenceEquals(a, node)
                ? TreePosition.Contains | TreePosition.Preceding
                : TreePosition.ContainedBy | TreePosition.Following;
        while (!ReferenceEquals(a.ParentNode, b.ParentNode))
        {
            Heap.Step();
            (a, b) = (a.ParentNode!, b.ParentNode!);
        }
        // Two trees come in any order that stays the same.
        if (a.ParentNode is null)
            return TreePosition.Disconnected
                | TreePosition.ImplementationSpecific
                | (
                    RuntimeHelpers.GetHashCode(a) < RuntimeHelpers.GetHashCode(b)
                        ? TreePosition.Preceding
                        : TreePosition.Following
                );
        for ((HtmlNode? x, HtmlNode? y) = (a, b); ; (x, y) = (x.NextSibling, y.NextSibling))
        {
            Heap.Step();
            if (x is null || ReferenceEquals(y, a))
                return TreePosition.Following;
            if (y is null || ReferenceEquals(x, b))
                return TreePosition.Preceding;
        }
    }

    private static int Depth(HtmlNode node)
    {
        int depth = 0;
        for (HtmlNode? parent = node.ParentNode; parent is not null; parent = parent.ParentNode)
        {
            Heap.Step();
            depth++;
        }
        return depth;
    }

    // The clone of a script that has not run can run.
    private void CopyUnstarted(HtmlNode node, HtmlNode clone)
    {
        IEnumerable<HtmlNode> copies = clone.FirstChild is null ? [clone] : Walk(clone).Prepend(clone);
        foreach ((HtmlNode from, HtmlNode to) in Walk(node).Prepend(node).Zip(copies))
            if (from is HtmlElement { LocalName: "script" } && WrapperOf(from) is { IsUnstarted: true } script)
            {
                DomNode copy = This(Wrap(to));
                (copy.IsUnstarted, copy.ForcesAsync) = (true, script.ForcesAsync);
            }
    }

    // The DOM's numbers, which HtmlNodeType's are not.
    internal static int NodeType(HtmlNode node) =>
        node switch
        {
            HtmlElement => 1,
            HtmlTextNode => 3,
            HtmlComment => 8,
            HtmlDocument => 9,
            HtmlDocumentType => 10,
            HtmlDocumentFragment => 11,
            _ => 2,
        };

    private static string NodeName(HtmlNode node) =>
        node switch
        {
            HtmlDocumentType doctype => doctype.Name,
            HtmlElement element when IsXml(element) => DomMarkup.NameOf(element),
            HtmlElement { IsSvg: true } or HtmlElement { IsMathMl: true } or HtmlElement { Foreign: not null } =>
                DomMarkup.NameOf((HtmlElement)node),
            _ => node.NodeName,
        };

    internal static HtmlNode RootOf(HtmlNode node)
    {
        HtmlNode root = node;
        while (root.ParentNode is { } parent)
        {
            Heap.Step();
            root = parent;
        }
        return root;
    }

    // The nodes under one, in document order, each a step of the task.
    private static IEnumerable<HtmlNode> Walk(HtmlNode root)
    {
        foreach (HtmlNode node in root.Descendants())
        {
            Heap.Step();
            yield return node;
        }
    }

    // The same with what the templates among them hold, the root's own included, whatever their order.
    private static IEnumerable<HtmlNode> WalkContents(HtmlNode root)
    {
        var pending = new Stack<HtmlNode>();
        pending.Push(root);
        if (root is HtmlElement { CreatedTemplateContent: { } own })
            pending.Push(own);
        while (pending.TryPop(out HtmlNode? top))
            foreach (HtmlNode node in Walk(top))
            {
                yield return node;
                if (node is HtmlElement { CreatedTemplateContent: { } content })
                    pending.Push(content);
            }
    }

    internal static IEnumerable<HtmlElement> Elements(HtmlNode root) => Walk(root).OfType<HtmlElement>();

    // The elements a name stands for on the window.
    internal List<HtmlNode> Named(string name) =>
        Collect(Document, e => e.GetAttributeValue("id") == name || IsNamedOnWindow(e) && e.GetAttributeValue("name") == name);

    internal JsValue NamedCollection(string name) => Collection(Document, _ => Named(name), () => NameVersion).AsValue();

    // A string or null, as nodeValue and textContent take it: undefined is null.
    private static string NullableText(Realm realm, JsValue value) => value.IsNull || value.IsUndefined ? "" : Text(realm, value);

    // A string for which null alone is the empty one.
    private static string TextOrEmpty(Realm realm, JsValue value) => value.IsNull ? "" : Text(realm, value);

    private static JsValue TextContent(HtmlNode node)
    {
        switch (node)
        {
            case HtmlDocument or HtmlDocumentType:
                return JsValue.Null;
            default:
                return ContentText(node);
        }
    }

    // The texts in a node, joined; those of a text or a comment are its own.
    internal static string ContentText(HtmlNode node)
    {
        if (node is HtmlTextNode or HtmlComment)
            return node.NodeValue!;
        if (node.FirstChild is HtmlTextNode { NextSibling: null } only)
            return only.Text;
        var text = new System.Text.StringBuilder();
        foreach (HtmlNode descendant in Walk(node))
        {
            if (descendant is HtmlTextNode part)
            {
                Heap.Allocate(2L * part.Text.Length);
                text.Append(part.Text);
            }
        }
        Heap.Allocate(Heap.StringBytes(text.Length));
        return text.ToString();
    }

    private static JsValue SetTextContent(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        HtmlNode node = This(self).Node;
        JsValue given = Argument(arguments, 0);
        string text = CheckedCode(realm, node, given.IsNullish ? "" : given, "textContent");
        switch (node)
        {
            case HtmlDocument or HtmlDocumentType:
                return JsValue.Undefined;
            case HtmlTextNode or HtmlComment:
                node.NodeValue = text;
                return JsValue.Undefined;
        }
        Of(realm).SetContent(node, text);
        Of(realm).GaveCode(node, text);
        return JsValue.Undefined;
    }

    private static JsValue SetInnerText(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        HtmlElement element = ElementThis(self);
        JsValue given = Argument(arguments, 0);
        string text = CheckedCode(realm, element, given.IsNull ? "" : given, "innerText");
        DomBindings dom = Of(realm);
        dom.ReplaceAll(element, text.Length == 0 ? null : dom.LinesOrText(text));
        dom.GaveCode(element, text);
        return JsValue.Undefined;
    }

    private static JsValue SetOuterText(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        HtmlElement element = ElementThis(self);
        string text = TextOrEmpty(realm, Argument(arguments, 0));
        if (element.ParentNode is not { } parent)
            throw realm.DomException(
                "NoModificationAllowedError",
                "Failed to set the 'outerText' property on 'HTMLElement': The element has no parent."
            );
        DomBindings dom = Of(realm);
        HtmlNode? previous = element.PreviousSibling;
        HtmlNode? next = element.NextSibling;
        dom.Replace(parent, element, dom.LinesOrText(text), "replaceChild");
        if (next?.PreviousSibling is HtmlTextNode last)
            JoinNext(last);
        if (previous is HtmlTextNode first)
            JoinNext(first);
        return JsValue.Undefined;
    }

    // A text takes the characters of the one right behind it.
    private static void JoinNext(HtmlTextNode text)
    {
        if (text.NextSibling is not HtmlTextNode next)
            return;
        Heap.Allocate(Heap.StringBytes(text.Text.Length + next.Text.Length));
        text.Text += next.Text;
        next.ParentNode?.RemoveChild(next);
    }

    private HtmlNode LinesOrText(string text) => text.AsSpan().IndexOfAny('\r', '\n') < 0 ? NewText(text) : Lines(text);

    // HTML's rendered text fragment (§3.2.7): each line break is a br.
    private HtmlDocumentFragment Lines(string text)
    {
        var lines = new HtmlDocumentFragment(Document);
        Heap.Allocate(SizeOf(lines));
        int start = 0;
        for (int at = 0; at <= text.Length; at++)
        {
            bool isBreak = at < text.Length && text[at] is '\r' or '\n';
            if (at < text.Length && !isBreak)
                continue;
            if (at > start)
                lines.AppendChild(NewText(text[start..at]));
            if (isBreak)
            {
                HtmlElement br = Document.CreateElement("br");
                Heap.Allocate(SizeOf(br));
                lines.AppendChild(br);
                if (text[at] == '\r' && at + 1 < text.Length && text[at + 1] == '\n')
                    at++;
            }
            start = at + 1;
        }
        return lines;
    }

    // The text members of single elements take any value as a string, null among them.
    private static JsValue SetText(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        Of(realm).SetContent(ElementThis(self), Text(realm, Argument(arguments, 0)));
        return JsValue.Undefined;
    }

    private void SetContent(HtmlNode node, string text) => ReplaceAll(node, text.Length == 0 ? null : NewText(text));

    private HtmlTextNode NewText(string text)
    {
        HtmlTextNode node = Document.CreateTextNode(text);
        Heap.Allocate(SizeOf(node));
        return node;
    }

    // Replaces a node's children with one node, or none.
    private void ReplaceAll(HtmlNode parent, HtmlNode? node)
    {
        using ChangeScope change = BeginChange(parent, node, null, null);
        if (parent is HtmlElement list && SelectFieldOf(list) is { } field)
            field.Empty(() => RemoveAll(parent));
        else
            RemoveAll(parent);
        change.EndRemoval();
        if (node is not null)
            parent.AppendChild(node);
    }

    private static void RemoveAll(HtmlNode parent)
    {
        while (parent.LastChild is { } child)
        {
            Heap.Step();
            parent.RemoveChild(child);
        }
    }

    private static long SubtreeSize(HtmlNode node)
    {
        long bytes = SizeOf(node);
        foreach (HtmlNode descendant in WalkContents(node))
            bytes += SizeOf(descendant);
        return bytes;
    }

    // The standard's pre-insertion validity, then the insertion, with Chrome's messages.
    private void Insert(HtmlNode parent, HtmlNode node, HtmlNode? child, string method, string type = "Node")
    {
        CheckInsertion(parent, node, child, method, type);
        if (ReferenceEquals(child, node))
            child = node.NextSibling;
        AdoptInto(parent, node);
        using ChangeScope change =
            node is HtmlDocumentFragment
                ? BeginChange(parent, node, child is null ? parent.LastChild : child.PreviousSibling, child)
                : default;
        if (child is null)
            parent.AppendChild(node);
        else
            parent.InsertBefore(node, child);
    }

    private void CheckInsertion(
        HtmlNode parent,
        HtmlNode node,
        HtmlNode? child,
        string method,
        string type,
        HtmlNode? replaced = null
    )
    {
        if (parent is not (HtmlDocument or HtmlDocumentFragment or HtmlElement))
            throw Error("HierarchyRequestError", method, type, "This node type does not support this method.");
        for (HtmlNode? n = parent; n is not null; n = FlatTree.ComposedParent(n))
        {
            Heap.Step();
            if (ReferenceEquals(n, node))
                throw Error("HierarchyRequestError", method, type, "The new child element contains the parent.");
        }
        if (child is not null && !ReferenceEquals(child.ParentNode, parent))
            throw Error(
                "NotFoundError",
                method,
                type,
                replaced is not null
                    ? "The node to be replaced is not a child of this node."
                    : "The node before which the new node is to be inserted is not a child of this node."
            );
        bool text = node is HtmlTextNode;
        if (
            node is not (HtmlDocumentFragment or HtmlDocumentType or HtmlElement or HtmlTextNode or HtmlComment)
            || text && parent is HtmlDocument
            || node is HtmlDocumentType && parent is not HtmlDocument
        )
            throw Error(
                "HierarchyRequestError",
                method,
                type,
                $"Nodes of type '{NodeName(node)}' may not be inserted inside nodes of type '{NodeName(parent)}'."
            );
        if (node is HtmlDocumentFragment)
            Heap.Step(node.ChildCount);
        if (parent is not HtmlDocument document)
            return;
        Heap.Step(document.ChildCount);
        int elements = node switch
        {
            HtmlElement => 1,
            HtmlDocumentFragment fragment => fragment.ChildNodes.Count(c => c is HtmlElement),
            _ => 0,
        };
        if (node is HtmlDocumentFragment frame && frame.ChildNodes.Any(c => c is HtmlTextNode))
            throw Error(
                "HierarchyRequestError",
                method,
                type,
                "Nodes of type '#text' may not be inserted inside nodes of type '#document'."
            );
        if (
            elements > 1
            || elements == 1
                && document.ChildNodes.Any(c => c is HtmlElement && !ReferenceEquals(c, replaced) && !ReferenceEquals(c, node))
        )
            throw Error("HierarchyRequestError", method, type, "Only one element on document allowed.");
        if (node is HtmlDocumentType && document.ChildNodes.Any(c => c is HtmlDocumentType && !ReferenceEquals(c, replaced)))
            throw Error("HierarchyRequestError", method, type, "Only one doctype on document allowed.");
    }

    private void Replace(HtmlNode parent, HtmlNode child, HtmlNode node, string method, string type = "Node")
    {
        CheckInsertion(parent, node, child, method, type, replaced: child);
        if (ReferenceEquals(child, node))
            return;
        AdoptInto(parent, node);
        Detach(node);
        HtmlNode? reference = child.NextSibling;
        using ChangeScope change = BeginChange(parent, node, child.PreviousSibling, reference);
        parent.RemoveChild(child);
        change.EndRemoval();
        if (reference is null)
            parent.AppendChild(node);
        else
            parent.InsertBefore(node, reference);
    }

    // CharacterData.

    private void AddCharacterData()
    {
        JsObject p = CharacterDataPrototype;
        Getter(
            p,
            "data",
            static (_, self, _) => CharacterDataThis(self).NodeValue!,
            static (realm, self, arguments) =>
            {
                CharacterDataThis(self).NodeValue = TextOrEmpty(realm, Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        Getter(p, "length", static (_, self, _) => CharacterDataThis(self).NodeValue!.Length);
        Getter(p, "previousElementSibling", static (realm, self, _) => Of(realm).Wrap(PreviousElement(CharacterDataThis(self))));
        Getter(p, "nextElementSibling", static (realm, self, _) => Of(realm).Wrap(NextElement(CharacterDataThis(self))));
        AddTextMethods();
    }

    private static HtmlElement? PreviousElement(HtmlNode node)
    {
        for (HtmlNode? n = node.PreviousSibling; n is not null; n = n.PreviousSibling)
        {
            Heap.Step();
            if (n is HtmlElement element)
                return element;
        }
        return null;
    }

    private static HtmlElement? NextElement(HtmlNode node)
    {
        for (HtmlNode? n = node.NextSibling; n is not null; n = n.NextSibling)
        {
            Heap.Step();
            if (n is HtmlElement element)
                return element;
        }
        return null;
    }

    // ParentNode: Document, DocumentFragment and Element.

    private void AddParentNode(JsObject p)
    {
        string type =
            ReferenceEquals(p, DocumentPrototype) ? "Document"
            : ReferenceEquals(p, FragmentPrototype) ? "DocumentFragment"
            : "Element";
        Getter(p, "children", static (realm, self, _) => Of(realm).ChildrenOf(ParentThis(self)));
        Getter(p, "firstElementChild", static (realm, self, _) => Of(realm).Wrap(FirstElement(ParentThis(self).Node)));
        Getter(p, "lastElementChild", static (realm, self, _) => Of(realm).Wrap(LastElement(ParentThis(self).Node)));
        Getter(
            p,
            "childElementCount",
            static (_, self, _) =>
            {
                HtmlNode node = ParentThis(self).Node;
                Heap.Step(node.ChildCount);
                return node.ChildNodes.Count(c => c is HtmlElement);
            }
        );
        Method(
            p,
            "append",
            0,
            (realm, self, arguments) =>
            {
                HtmlNode parent = ParentThis(self).Node;
                DomBindings dom = Of(realm);
                dom.Insert(parent, dom.NodeOf(arguments), null, "append", type);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "prepend",
            0,
            (realm, self, arguments) =>
            {
                HtmlNode parent = ParentThis(self).Node;
                DomBindings dom = Of(realm);
                dom.Insert(parent, dom.NodeOf(arguments), parent.FirstChild, "prepend", type);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "replaceChildren",
            0,
            (realm, self, arguments) =>
            {
                HtmlNode parent = ParentThis(self).Node;
                DomBindings dom = Of(realm);
                HtmlNode node = dom.NodeOf(arguments);
                dom.CheckInsertion(parent, node, null, "replaceChildren", type);
                dom.ReplaceAll(parent, node);
                return JsValue.Undefined;
            }
        );
        Method(p, "querySelector", 1, (realm, self, arguments) => Of(realm).QueryOne(ParentThis(self).Node, arguments, type));
        Method(p, "querySelectorAll", 1, (realm, self, arguments) => Of(realm).QueryAll(ParentThis(self).Node, arguments, type));
    }

    private static HtmlElement? FirstElement(HtmlNode node)
    {
        for (HtmlNode? n = node.FirstChild; n is not null; n = n.NextSibling)
        {
            Heap.Step();
            if (n is HtmlElement element)
                return element;
        }
        return null;
    }

    private static HtmlElement? LastElement(HtmlNode node)
    {
        for (HtmlNode? n = node.LastChild; n is not null; n = n.PreviousSibling)
        {
            Heap.Step();
            if (n is HtmlElement element)
                return element;
        }
        return null;
    }

    // The nodes or strings a ParentNode or ChildNode method was given, as one node: a fragment when more than one.
    private HtmlNode NodeOf(ReadOnlySpan<JsValue> arguments)
    {
        if (arguments.Length == 1)
            return One(arguments[0]);
        var fragment = new HtmlDocumentFragment(Document);
        Heap.Allocate(SizeOf(fragment));
        foreach (JsValue argument in arguments)
        {
            Heap.Step();
            HtmlNode node = One(argument);
            if (node is HtmlDocumentFragment || node is HtmlDocument or HtmlDocumentType)
                CheckInsertion(fragment, node, null, "append", "DocumentFragment");
            fragment.AppendChild(node);
        }
        return fragment;
    }

    private HtmlNode One(JsValue value) => (value.ObjectOrNull as DomNode)?.Node ?? NewText(Text(Realm, value));

    private JsValue QueryOne(HtmlNode root, ReadOnlySpan<JsValue> arguments, string type)
    {
        RequireArguments(arguments, 1, "querySelector", type);
        CssSelector selector = Selector(Text(Realm, arguments[0]), "querySelector", type);
        if (TryById(root, selector, first: true, out HtmlElement? named))
            return Wrap(named);
        SelectorContext context = QueryContext(root);
        foreach (HtmlElement element in Elements(root))
            if (selector.Matches(element, context))
                return Wrap(element);
        return JsValue.Null;
    }

    private JsValue QueryAll(HtmlNode root, ReadOnlySpan<JsValue> arguments, string type)
    {
        RequireArguments(arguments, 1, "querySelectorAll", type);
        CssSelector selector = Selector(Text(Realm, arguments[0]), "querySelectorAll", type);
        if (TryById(root, selector, first: false, out HtmlElement? named))
            return DomList.Static(NodeListPrototype, this, named is null ? [] : [named]).AsValue();
        var found = new List<HtmlNode>();
        SelectorContext context = QueryContext(root);
        foreach (HtmlElement element in Elements(root))
            if (selector.Matches(element, context))
                found.Add(element);
        return DomList.Static(NodeListPrototype, this, found).AsValue();
    }

    // One query's context, with the states the page is in (what is checked, focused, hovered, targeted): its elements
    // share the sibling positions counted, and its walks count against the task.
    private SelectorContext QueryContext(HtmlNode root)
    {
        SelectorContext page = Page.Styles.Context;
        return new SelectorContext
        {
            Scope = root as HtmlElement,
            ShadowHost = (RootOf(root) as HtmlShadowRoot)?.Host,
            Hovered = page.Hovered,
            Active = page.Active,
            HoveredControls = page.HoveredControls,
            ActiveControls = page.ActiveControls,
            Focused = page.Focused,
            FocusVisible = page.FocusVisible,
            Target = page.Target,
            IsChecked = page.IsChecked,
            IsIndeterminate = page.IsIndeterminate,
            IsModal = page.IsModal,
            IsPopoverOpen = page.IsPopoverOpen,
            HasFieldState = page.HasFieldState,
            Meter = TaskMeter.Instance,
        };
    }

    // What the style engine does for a script, as steps and memory of its task.
    internal static ISelectorMeter Meter => TaskMeter.Instance;

    private sealed class TaskMeter : ISelectorMeter
    {
        public static readonly TaskMeter Instance = new();

        public void Step(int count) => Heap.Step(count);

        public void Allocate(long bytes) => Heap.Allocate(bytes);
    }

    private CssSelector Selector(string text, string method, string type)
    {
        ChargeCss(text);
        return CssSelector.TryParse(text, out CssSelector? selector)
            ? selector
            : throw Error("SyntaxError", method, type, $"'{text}' is not a valid selector.");
    }

    // CSS text about to be parsed: a token for each character at worst.
    internal static void ChargeCss(string text)
    {
        Heap.Allocate(64L * text.Length);
        Heap.Step(text.Length / 16);
    }

    internal static List<CssComponentValue> ReadCss(string text)
    {
        ChargeCss(text);
        return CssDeclarationParser.Components(text);
    }

    // ChildNode: Element, CharacterData and DocumentType.

    private void AddChildNode(JsObject p)
    {
        string type =
            ReferenceEquals(p, ElementPrototype) ? "Element"
            : ReferenceEquals(p, CharacterDataPrototype) ? "CharacterData"
            : "DocumentType";
        Method(
            p,
            "remove",
            0,
            static (_, self, _) =>
            {
                HtmlNode node = ChildThis(self).Node;
                node.ParentNode?.RemoveChild(node);
                return JsValue.Undefined;
            }
        );
        Method(p, "before", 0, (realm, self, arguments) => Of(realm).Before(ChildThis(self).Node, arguments, type));
        Method(p, "after", 0, (realm, self, arguments) => Of(realm).After(ChildThis(self).Node, arguments, type));
        Method(p, "replaceWith", 0, (realm, self, arguments) => Of(realm).ReplaceWith(ChildThis(self).Node, arguments, type));
    }

    private JsValue Before(HtmlNode node, ReadOnlySpan<JsValue> arguments, string type)
    {
        if (node.ParentNode is not { } parent)
            return JsValue.Undefined;
        HashSet<HtmlNode> given = NodesAmong(arguments);
        HtmlNode? previous = node.PreviousSibling;
        while (previous is not null && given.Contains(previous))
            previous = previous.PreviousSibling;
        HtmlNode inserted = NodeOf(arguments);
        Insert(parent, inserted, previous is null ? parent.FirstChild : previous.NextSibling, "before", type);
        return JsValue.Undefined;
    }

    private JsValue After(HtmlNode node, ReadOnlySpan<JsValue> arguments, string type)
    {
        if (node.ParentNode is not { } parent)
            return JsValue.Undefined;
        HtmlNode? next = NextNotAmong(node, arguments);
        Insert(parent, NodeOf(arguments), next, "after", type);
        return JsValue.Undefined;
    }

    private JsValue ReplaceWith(HtmlNode node, ReadOnlySpan<JsValue> arguments, string type)
    {
        if (node.ParentNode is not { } parent)
            return JsValue.Undefined;
        HtmlNode? next = NextNotAmong(node, arguments);
        HtmlNode inserted = NodeOf(arguments);
        if (ReferenceEquals(node.ParentNode, parent))
            Replace(parent, node, inserted, "replaceWith", type);
        else
            Insert(parent, inserted, next, "replaceWith", type);
        return JsValue.Undefined;
    }

    // The first sibling after a node that stays where it is when the arguments, the node perhaps among them, are taken out
    // to be put in as one.
    private static HtmlNode? NextNotAmong(HtmlNode node, ReadOnlySpan<JsValue> arguments)
    {
        HashSet<HtmlNode> given = NodesAmong(arguments);
        HtmlNode? next = node.NextSibling;
        while (next is not null && given.Contains(next))
            next = next.NextSibling;
        return next;
    }

    private static HashSet<HtmlNode> NodesAmong(ReadOnlySpan<JsValue> arguments)
    {
        var nodes = new HashSet<HtmlNode>(ReferenceEqualityComparer.Instance);
        foreach (JsValue argument in arguments)
        {
            Heap.Step();
            if ((argument.ObjectOrNull as DomNode)?.Node is { } node)
                nodes.Add(node);
        }
        return nodes;
    }

    // Element's tree members.

    private void AddElement()
    {
        JsObject p = ElementPrototype;
        Getter(p, "tagName", static (_, self, _) => NodeName(ElementThis(self)));
        Getter(p, "localName", static (_, self, _) => LocalNameOf(ElementThis(self)));
        Getter(p, "prefix", static (_, self, _) => PrefixOf(ElementThis(self)) is { } prefix ? prefix : JsValue.Null);
        Getter(p, "namespaceURI", static (_, self, _) => NamespaceOf(ElementThis(self)) is { } name ? name : JsValue.Null);
        Getter(p, "previousElementSibling", static (realm, self, _) => Of(realm).Wrap(PreviousElement(ElementThis(self))));
        Getter(p, "nextElementSibling", static (realm, self, _) => Of(realm).Wrap(NextElement(ElementThis(self))));
        foreach (string name in new[] { "matches", "webkitMatchesSelector" })
            Method(
                p,
                name,
                1,
                (realm, self, arguments) =>
                {
                    HtmlElement element = ElementThis(self);
                    RequireArguments(arguments, 1, name, "Element");
                    DomBindings dom = Of(realm);
                    CssSelector selector = dom.Selector(Text(realm, arguments[0]), name, "Element");
                    return selector.Matches(element, dom.QueryContext(element));
                }
            );
        Method(
            p,
            "closest",
            1,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                RequireArguments(arguments, 1, "closest", "Element");
                DomBindings dom = Of(realm);
                CssSelector selector = dom.Selector(Text(realm, arguments[0]), "closest", "Element");
                SelectorContext context = dom.QueryContext(element);
                for (HtmlElement? candidate = element; candidate is not null; candidate = candidate.ParentElement)
                {
                    Heap.Step();
                    if (selector.Matches(candidate, context))
                        return dom.Wrap(candidate);
                }
                return JsValue.Null;
            }
        );
        Method(
            p,
            "getElementsByTagName",
            1,
            static (realm, self, arguments) => Of(realm).ByTagName(ElementThis(self), arguments, "Element")
        );
        Method(
            p,
            "getElementsByTagNameNS",
            2,
            static (realm, self, arguments) => Of(realm).ByTagNameNS(ElementThis(self), arguments, "Element")
        );
        Method(
            p,
            "getElementsByClassName",
            1,
            static (realm, self, arguments) => Of(realm).ByClassName(ElementThis(self), arguments, "Element")
        );
        Method(
            p,
            "insertAdjacentElement",
            2,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                RequireArguments(arguments, 2, "insertAdjacentElement", "Element");
                string where = Text(realm, arguments[0]);
                if ((arguments[1].ObjectOrNull as DomNode)?.Node is not HtmlElement inserted)
                    throw JsException.Type(
                        "Failed to execute 'insertAdjacentElement' on 'Element': parameter 2 is not of type 'Element'."
                    );
                return Of(realm).InsertAdjacent(element, where, inserted, "insertAdjacentElement") ? arguments[1] : JsValue.Null;
            }
        );
        Method(
            p,
            "insertAdjacentText",
            2,
            static (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                RequireArguments(arguments, 2, "insertAdjacentText", "Element");
                string where = Text(realm, arguments[0]);
                DomBindings dom = Of(realm);
                dom.InsertAdjacent(element, where, dom.NewText(Text(realm, arguments[1])), "insertAdjacentText");
                return JsValue.Undefined;
            }
        );
    }

    // False beside an element without a parent, where there is no place.
    private bool InsertAdjacent(HtmlElement element, string where, HtmlNode node, string method)
    {
        (HtmlNode? parent, HtmlNode? before) = where.ToLowerInvariant() switch
        {
            "beforebegin" => (element.ParentNode, element),
            "afterbegin" => (element, element.FirstChild),
            "beforeend" => (element, null),
            "afterend" => (element.ParentNode, element.NextSibling),
            _ => throw Error(
                "SyntaxError",
                method,
                "Element",
                $"The value provided ('{where}') is not one of 'beforeBegin', 'afterBegin', 'beforeEnd', or 'afterEnd'."
            ),
        };
        if (parent is null)
            return false;
        Insert(parent, node, before, method, "Element");
        return true;
    }

    private JsValue ByTagName(HtmlNode root, ReadOnlySpan<JsValue> arguments, string type)
    {
        RequireArguments(arguments, 1, "getElementsByTagName", type);
        string name = Text(Realm, arguments[0]);
        string lower = name.ToLowerInvariant();
        if (IsXml(root))
            return Collection(root, r => Collect(r, e => name == "*" || DomMarkup.NameOf(e) == name), () => ElementVersion)
                .AsValue();
        return Collection(root, r => Collect(r, e => name == "*" || e.LocalName == lower), () => ElementVersion).AsValue();
    }

    private JsValue ByTagNameNS(HtmlNode root, ReadOnlySpan<JsValue> arguments, string type)
    {
        RequireArguments(arguments, 2, "getElementsByTagNameNS", type);
        string? space = NamespaceArgument(Realm, arguments[0]);
        string name = Text(Realm, arguments[1]);
        return Collection(
                root,
                r => Collect(r, e => (space == "*" || NamespaceOf(e) == space) && (name == "*" || LocalNameOf(e) == name)),
                () => ElementVersion
            )
            .AsValue();
    }

    private JsValue ByClassName(HtmlNode root, ReadOnlySpan<JsValue> arguments, string type)
    {
        RequireArguments(arguments, 1, "getElementsByClassName", type);
        string[] names = Words(Text(Realm, arguments[0]));
        return Collection(root, r => names.Length == 0 ? [] : Collect(r, e => HasClasses(e, names)), () => ClassVersion(names))
            .AsValue();
    }

    private DomList Collection(HtmlNode root, Func<HtmlNode, List<HtmlNode>> collect, Func<long> version) =>
        DomList.Collection(CollectionPrototype, this, root, collect, version);

    internal static readonly char[] AsciiWhitespace = [' ', '\t', '\n', '\f', '\r'];

    // The words of a text, whitespace between them: one for every two characters at worst.
    internal static string[] Words(string text)
    {
        Heap.Allocate(16L * text.Length);
        Heap.StepText(text.Length);
        return text.Split(AsciiWhitespace, StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool HasClasses(HtmlElement element, string[] names)
    {
        if (element.GetAttributeValue("class") is not { } classes)
            return false;
        foreach (string name in names)
        {
            Heap.Step(1 + (classes.Length >> 8));
            if (!ClassSelector.ContainsWord(classes, name, SimpleSelector.NameComparison(element)))
                return false;
        }
        return true;
    }

    private static List<HtmlNode> Collect(HtmlNode root, Func<HtmlElement, bool> match) => [.. Elements(root).Where(match)];

    private JsValue ChildNodesOf(DomNode wrapper) =>
        (wrapper.ChildNodes ??= DomList.Live(NodeListPrototype, this, wrapper.Node, ChildList, () => NodeVersion)).AsValue();

    private JsValue ChildrenOf(DomNode wrapper) =>
        (
            wrapper.Children ??= Collection(
                wrapper.Node,
                static root => ChildList(root).FindAll(c => c is HtmlElement),
                () => ElementVersion
            )
        ).AsValue();

    private static List<HtmlNode> ChildList(HtmlNode root)
    {
        Heap.Step(root.ChildCount);
        return [.. root.ChildNodes];
    }

    // NodeList and HTMLCollection: their iteration is Array.prototype's, as in browsers.

    private void AddLists()
    {
        foreach (JsObject p in new[] { NodeListPrototype, CollectionPrototype })
        {
            Getter(p, "length", static (_, self, _) => ListThis(self).Items.Count);
            Method(
                p,
                "item",
                1,
                static (realm, self, arguments) =>
                {
                    List<HtmlNode> items = ListThis(self).Items;
                    double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
                    return index >= 0 && index < items.Count ? Of(realm).Wrap(items[(int)index]) : JsValue.Null;
                }
            );
            p.Add(Realm.SymbolIterator, Realm.ArrayValues, PropertyFlags.Hidden);
        }
        foreach (string name in new[] { "forEach", "entries", "keys", "values" })
            NodeListPrototype.Add(name, Realm.ArrayPrototype.Get(name), Operation);
        Method(
            CollectionPrototype,
            "namedItem",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "namedItem", "HTMLCollection");
                return ListThis(self).Named(Text(realm, arguments[0])) ?? JsValue.Null;
            }
        );
    }

    private static DomList ListThis(JsValue self) => self.ObjectOrNull as DomList ?? throw JsException.Type("Illegal invocation");
}
