using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Walking a tree with a filter (DOM §6): TreeWalker, NodeIterator and NodeFilter.
internal sealed partial class DomBindings
{
    // The iterators that nodes taken out of a tree move on (§6.1), and how many there may be before those gone are looked for.
    private readonly List<WeakReference<DomIterator>> _iterators = [];
    private int _mostIterators = LeastRanges;

    private JsObject _walkerPrototype = null!;
    private JsObject _iteratorPrototype = null!;

    private void AddTraversal()
    {
        var filterPrototype = new JsObject(Realm.ObjectPrototype);
        NativeFunction filter = Interface("NodeFilter", filterPrototype, null, null);
        foreach (JsObject target in new[] { filter, filterPrototype })
        {
            AddConstants(
                target,
                ("FILTER_ACCEPT", 1),
                ("FILTER_REJECT", 2),
                ("FILTER_SKIP", 3),
                ("SHOW_ELEMENT", 1),
                ("SHOW_ATTRIBUTE", 2),
                ("SHOW_TEXT", 4),
                ("SHOW_CDATA_SECTION", 8),
                ("SHOW_PROCESSING_INSTRUCTION", 0x40),
                ("SHOW_COMMENT", 0x80),
                ("SHOW_DOCUMENT", 0x100),
                ("SHOW_DOCUMENT_TYPE", 0x200),
                ("SHOW_DOCUMENT_FRAGMENT", 0x400)
            );
            target.Add("SHOW_ALL", (double)uint.MaxValue, PropertyFlags.Enumerable);
        }

        JsObject p = _walkerPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("TreeWalker", p, null, null);
        AddTraversalMembers(p);
        Getter(
            p,
            "currentNode",
            static (realm, self, _) => Of(realm).Wrap(WalkThis<DomWalker>(self).Current),
            static (_, self, arguments) =>
            {
                WalkThis<DomWalker>(self).Current =
                    (Argument(arguments, 0).ObjectOrNull as DomNode)?.Node
                    ?? throw JsException.Type(
                        "Failed to set the 'currentNode' property on 'TreeWalker': Failed to convert value to 'Node'."
                    );
                return JsValue.Undefined;
            }
        );
        Step(p, "parentNode", static walker => walker.Parent());
        Step(p, "firstChild", static walker => walker.Child(isForward: true));
        Step(p, "lastChild", static walker => walker.Child(isForward: false));
        Step(p, "nextSibling", static walker => walker.Sibling(isForward: true));
        Step(p, "previousSibling", static walker => walker.Sibling(isForward: false));
        Step(p, "nextNode", static walker => walker.Next());
        Step(p, "previousNode", static walker => walker.Previous());

        p = _iteratorPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("NodeIterator", p, null, null);
        AddTraversalMembers(p);
        Getter(p, "referenceNode", static (realm, self, _) => Of(realm).Wrap(WalkThis<DomIterator>(self).Reference));
        Getter(p, "pointerBeforeReferenceNode", static (_, self, _) => WalkThis<DomIterator>(self).IsBefore);
        Method(p, "nextNode", 0, static (realm, self, _) => Of(realm).Wrap(WalkThis<DomIterator>(self).Move(isForward: true)));
        Method(
            p,
            "previousNode",
            0,
            static (realm, self, _) => Of(realm).Wrap(WalkThis<DomIterator>(self).Move(isForward: false))
        );
        Method(p, "detach", 0, static (_, self, _) => WalkThis<DomIterator>(self) is null ? JsValue.Null : JsValue.Undefined);

        Method(
            DocumentPrototype,
            "createTreeWalker",
            1,
            static (realm, self, arguments) =>
            {
                (HtmlNode root, uint show, JsObject? accepts) = WalkArguments(realm, self, arguments, "createTreeWalker");
                return new DomWalker(Of(realm)._walkerPrototype, realm, root, show, accepts).AsValue();
            }
        );
        Method(
            DocumentPrototype,
            "createNodeIterator",
            1,
            static (realm, self, arguments) =>
            {
                (HtmlNode root, uint show, JsObject? accepts) = WalkArguments(realm, self, arguments, "createNodeIterator");
                DomBindings dom = Of(realm);
                var iterator = new DomIterator(dom._iteratorPrototype, realm, root, show, accepts);
                dom.Remember(iterator);
                return iterator.AsValue();
            }
        );
    }

    private void Remember(DomIterator iterator)
    {
        if (_iterators.Count >= _mostIterators)
        {
            Heap.Step(_iterators.Count);
            _iterators.RemoveAll(static held => !held.TryGetTarget(out _));
            _mostIterators = Math.Max(LeastRanges, 2 * _iterators.Count);
        }
        _iterators.Add(new WeakReference<DomIterator>(iterator));
    }

    private void IteratorsLeave(HtmlNode parent, HtmlNode child, HtmlNode? previous)
    {
        Heap.Step(_iterators.Count);
        foreach (WeakReference<DomIterator> held in _iterators)
            if (held.TryGetTarget(out DomIterator? iterator))
                iterator.Leave(parent, child, previous);
    }

    private void AddTraversalMembers(JsObject p)
    {
        Getter(p, "root", static (realm, self, _) => Of(realm).Wrap(WalkThis<DomWalk>(self).Root));
        Getter(p, "whatToShow", static (_, self, _) => (double)WalkThis<DomWalk>(self).Show);
        Getter(p, "filter", static (_, self, _) => WalkThis<DomWalk>(self).Accepts?.AsValue() ?? JsValue.Null);
    }

    private void Step(JsObject p, string name, Func<DomWalker, HtmlNode?> step) =>
        Method(p, name, 0, (realm, self, _) => Of(realm).Wrap(step(WalkThis<DomWalker>(self))));

    private static T WalkThis<T>(JsValue self)
        where T : DomWalk => self.ObjectOrNull as T ?? throw JsException.Type("Illegal invocation");

    private static (HtmlNode Root, uint Show, JsObject? Accepts) WalkArguments(
        Realm realm,
        JsValue self,
        ReadOnlySpan<JsValue> arguments,
        string method
    )
    {
        DocumentThis(self);
        RequireArguments(arguments, 1, method, "Document");
        HtmlNode root = NodeArgument(arguments, 0, method, "Document");
        JsValue show = Argument(arguments, 1);
        JsValue accepts = Argument(arguments, 2);
        if (!accepts.IsNullish && !accepts.IsObject)
            throw JsException.Type($"Failed to execute '{method}' on 'Document': parameter 3 is not of type 'NodeFilter'.");
        return (
            root,
            show.IsUndefined ? uint.MaxValue : (uint)Operations.ToInt32(Operations.ToNumber(realm, show)),
            accepts.ObjectOrNull
        );
    }
}

/// <summary>What a walker and an iterator share: where they stay, and what they show.</summary>
internal abstract class DomWalk(JsObject prototype, Realm realm, HtmlNode root, uint show, JsObject? accepts)
    : JsObject(prototype)
{
    protected const int Accept = 1;
    protected const int Reject = 2;
    private const int Skip = 3;

    private bool _isAsking;

    public HtmlNode Root => root;

    public uint Show => show;

    public JsObject? Accepts => accepts;

    protected int Filter(HtmlNode node)
    {
        Heap.Step();
        if (_isAsking)
            throw realm.DomException("InvalidStateError", "Filter function can't be recursive");
        if ((show & 1u << (DomBindings.NodeType(node) - 1)) == 0)
            return Skip;
        if (accepts is null)
            return Accept;
        JsFunction ask =
            accepts as JsFunction
            ?? accepts.Get("acceptNode").ObjectOrNull as JsFunction
            ?? throw JsException.Type("Failed to execute 'acceptNode' on 'NodeFilter': The provided callback is not callable.");
        _isAsking = true;
        try
        {
            JsValue self = accepts is JsFunction ? JsValue.Undefined : accepts.AsValue();
            return Operations.ToInt32(Operations.ToNumber(realm, ask.CallHeld(self, [DomBindings.Of(realm).Wrap(node)])))
                & 0xffff;
        }
        finally
        {
            _isAsking = false;
        }
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(accepts);
        DomBindings.TraceTree(tracer, root);
    }
}

internal sealed class DomWalker(JsObject prototype, Realm realm, HtmlNode root, uint show, JsObject? accepts)
    : DomWalk(prototype, realm, root, show, accepts)
{
    public HtmlNode Current { get; set; } = root;

    private HtmlNode? At(HtmlNode node) => Current = node;

    public HtmlNode? Parent()
    {
        for (HtmlNode? node = Current; node is not null && !ReferenceEquals(node, Root); )
        {
            node = node.ParentNode;
            if (node is not null && Filter(node) == Accept)
                return At(node);
        }
        return null;
    }

    public HtmlNode? Child(bool isForward)
    {
        HtmlNode? node = Inner(Current, isForward);
        while (node is not null)
        {
            int answer = Filter(node);
            if (answer == Accept)
                return At(node);
            if (answer != Reject && Inner(node, isForward) is { } child)
            {
                node = child;
                continue;
            }
            for (HtmlNode? at = node; ; )
            {
                Heap.Step();
                if (Beside(at, isForward) is { } sibling)
                {
                    node = sibling;
                    break;
                }
                at = at.ParentNode;
                if (at is null || ReferenceEquals(at, Root) || ReferenceEquals(at, Current))
                    return null;
            }
        }
        return null;
    }

    public HtmlNode? Sibling(bool isForward)
    {
        HtmlNode node = Current;
        if (ReferenceEquals(node, Root))
            return null;
        while (true)
        {
            HtmlNode? sibling = Beside(node, isForward);
            while (sibling is not null)
            {
                node = sibling;
                int answer = Filter(node);
                if (answer == Accept)
                    return At(node);
                sibling = answer == Reject ? null : Inner(node, isForward);
                sibling ??= Beside(node, isForward);
            }
            if (node.ParentNode is not { } parent || ReferenceEquals(parent, Root))
                return null;
            node = parent;
            if (Filter(node) == Accept)
                return null;
        }
    }

    public HtmlNode? Previous()
    {
        HtmlNode node = Current;
        while (!ReferenceEquals(node, Root))
        {
            HtmlNode? sibling = node.PreviousSibling;
            while (sibling is not null)
            {
                node = sibling;
                int answer = Filter(node);
                while (answer != Reject && node.LastChild is { } last)
                {
                    node = last;
                    answer = Filter(node);
                }
                if (answer == Accept)
                    return At(node);
                sibling = node.PreviousSibling;
            }
            if (ReferenceEquals(node, Root) || node.ParentNode is not { } parent)
                return null;
            node = parent;
            if (Filter(node) == Accept)
                return At(node);
        }
        return null;
    }

    public HtmlNode? Next()
    {
        HtmlNode node = Current;
        int answer = Accept;
        while (true)
        {
            while (answer != Reject && node.FirstChild is { } child)
            {
                node = child;
                answer = Filter(node);
                if (answer == Accept)
                    return At(node);
            }
            HtmlNode? sibling = null;
            for (HtmlNode? at = node; at is not null && sibling is null; at = at.ParentNode)
            {
                Heap.Step();
                if (ReferenceEquals(at, Root))
                    return null;
                sibling = at.NextSibling;
            }
            if (sibling is null)
                return null;
            node = sibling;
            answer = Filter(node);
            if (answer == Accept)
                return At(node);
        }
    }

    private static HtmlNode? Inner(HtmlNode node, bool isForward) => isForward ? node.FirstChild : node.LastChild;

    private static HtmlNode? Beside(HtmlNode node, bool isForward) => isForward ? node.NextSibling : node.PreviousSibling;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        DomBindings.TraceTree(tracer, Current);
    }
}

internal sealed class DomIterator(JsObject prototype, Realm realm, HtmlNode root, uint show, JsObject? accepts)
    : DomWalk(prototype, realm, root, show, accepts)
{
    public HtmlNode Reference { get; private set; } = root;

    // Whether the pointer stands before the reference node and not after it.
    public bool IsBefore { get; private set; } = true;

    public HtmlNode? Move(bool isForward)
    {
        HtmlNode? node = Reference;
        bool isBefore = IsBefore;
        while (true)
        {
            if (isBefore == isForward)
                isBefore = !isForward;
            else
                node = isForward ? After(node, isInside: true) : Before(node);
            if (node is null)
                return null;
            if (Filter(node) != Accept)
                continue;
            (Reference, IsBefore) = (node, isBefore);
            return node;
        }
    }

    // The pre-removal steps (§6.1), told after the child is gone from after `previous`.
    public void Leave(HtmlNode parent, HtmlNode child, HtmlNode? previous)
    {
        if (!IsIn(Reference, child) || IsIn(Root, child))
            return;
        if (IsBefore)
        {
            HtmlNode? next = previous is null
                ? parent.FirstChild ?? After(parent, isInside: false)
                : After(previous, isInside: false);
            if (next is not null)
            {
                Reference = next;
                return;
            }
            IsBefore = false;
        }
        Reference = parent;
        if (previous is not null)
            Reference = Deepest(previous);
    }

    private static bool IsIn(HtmlNode node, HtmlNode around)
    {
        for (HtmlNode? at = node; at is not null; at = at.ParentNode)
        {
            Heap.Step();
            if (ReferenceEquals(at, around))
                return true;
        }
        return false;
    }

    private HtmlNode? After(HtmlNode node, bool isInside)
    {
        if (isInside && node.FirstChild is { } child)
            return child;
        for (HtmlNode? at = node; at is not null && !ReferenceEquals(at, Root); at = at.ParentNode)
        {
            Heap.Step();
            if (at.NextSibling is { } next)
                return next;
        }
        return null;
    }

    private HtmlNode? Before(HtmlNode node) =>
        ReferenceEquals(node, Root) ? null
        : node.PreviousSibling is { } previous ? Deepest(previous)
        : node.ParentNode;

    private static HtmlNode Deepest(HtmlNode node)
    {
        while (node.LastChild is { } last)
        {
            Heap.Step();
            node = last;
        }
        return node;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        DomBindings.TraceTree(tracer, Reference);
    }
}
