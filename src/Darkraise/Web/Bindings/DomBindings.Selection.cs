using System.Text;
using Darkraise.Layout;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Selection and Range (Selection API, DOM §5) over the page's own text selection. An end is a TextAnchor, which stands
// behind a child instead of at its number, so that only what leaves a tree or changes a text has to move it.
internal sealed partial class DomBindings
{
    // How many ranges are kept before those that nothing holds are let go of.
    private const int LeastRanges = 64;

    private readonly List<WeakReference<DomRange>> _ranges = [];
    private int _mostRanges = LeastRanges;
    private JsObject _rangePrototype = null!;
    private JsObject? _selectionObject;

    // The range the selection was last given or asked for: while it has the selection's ends it is the selection's own.
    private DomRange? SelectedRange => (_selectionObject as DomSelection)?.Range;

    private void AddSelection()
    {
        var p = new JsObject(Realm.ObjectPrototype);
        Interface(
            "Selection",
            p,
            null,
            (_, _, _) => throw JsException.Type("Failed to construct 'Selection': Illegal constructor")
        );
        var selection = new DomSelection(p);
        _selectionObject = selection;
        Method(Realm.GlobalObject, "getSelection", 0, (_, _, _) => selection.AsValue());
        Method(
            DocumentPrototype,
            "getSelection",
            0,
            (_, self, _) => ReferenceEquals(DocumentThis(self), Document) ? selection.AsValue() : JsValue.Null
        );
        AddHandler(DocumentPrototype, "selectionchange");
        AddHandler(Realm.GlobalObject, "selectionchange");

        Getter(p, "anchorNode", static (realm, self, _) => Of(realm).Wrap(EndsThis(realm, self)?.Anchor.Node));
        Getter(p, "anchorOffset", static (realm, self, _) => EndsThis(realm, self) is { } at ? OffsetOf(at.Anchor) : 0);
        Getter(p, "focusNode", static (realm, self, _) => Of(realm).Wrap(EndsThis(realm, self)?.Focus.Node));
        Getter(p, "focusOffset", static (realm, self, _) => EndsThis(realm, self) is { } at ? OffsetOf(at.Focus) : 0);
        Getter(p, "isCollapsed", static (realm, self, _) => EndsThis(realm, self) is not { } at || at.Anchor == at.Focus);
        Getter(p, "rangeCount", static (realm, self, _) => EndsThis(realm, self) is null ? 0 : 1);
        Getter(
            p,
            "type",
            static (realm, self, _) =>
                EndsThis(realm, self) is not { } at ? "None"
                : at.Anchor == at.Focus ? "Caret"
                : "Range"
        );
        Method(
            p,
            "toString",
            0,
            static (realm, self, _) =>
            {
                SelectionThis(self);
                string text = Of(realm).Page.SelectedText(forScript: true);
                Heap.Allocate(Heap.StringBytes(text.Length));
                realm.Interpreter.RequestCheck();
                return text;
            }
        );
        Method(
            p,
            "getRangeAt",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "getRangeAt", "Selection");
                uint index = Operations.ToUint32(Operations.ToNumber(realm, arguments[0]));
                if (index > 0 || EndsThis(realm, self) is not { } at)
                    throw Of(realm).Error("IndexSizeError", "getRangeAt", "Selection", $"{index} is not a valid index.");
                return Of(realm).RangeOf(SelectionThis(self), at).AsValue();
            }
        );
        Method(
            p,
            "addRange",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "addRange", "Selection");
                if (arguments[0].ObjectOrNull is not DomRange range)
                    throw NoRange("addRange");
                // A page has one selected range, and the first stays.
                if (EndsThis(realm, self) is null && Of(realm).Select(range.Start, range.End))
                    SelectionThis(self).Range = range;
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "removeRange",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "removeRange", "Selection");
                if (arguments[0].ObjectOrNull is not DomRange range)
                    throw NoRange("removeRange");
                if (EndsThis(realm, self) is not { } at || !ReferenceEquals(Of(realm).RangeOf(SelectionThis(self), at), range))
                    throw Of(realm).Error("NotFoundError", "removeRange", "Selection", "Range not found.");
                Of(realm).Unselect();
                return JsValue.Undefined;
            }
        );
        foreach (string name in new[] { "removeAllRanges", "empty" })
            Method(
                p,
                name,
                0,
                static (realm, self, _) =>
                {
                    SelectionThis(self);
                    Of(realm).Unselect();
                    return JsValue.Undefined;
                }
            );
        foreach (string name in new[] { "collapse", "setPosition" })
            Method(
                p,
                name,
                1,
                (realm, self, arguments) =>
                {
                    SelectionThis(self);
                    if (NullableNodeArgument(arguments, 0, name, "Selection") is not { } node)
                    {
                        Of(realm).Unselect();
                        return JsValue.Undefined;
                    }
                    TextAnchor at = Of(realm).EndAt(node, Offset(realm, arguments, 1), name, "Selection");
                    Of(realm).Select(at, at);
                    return JsValue.Undefined;
                }
            );
        foreach ((string name, bool toStart) in new[] { ("collapseToStart", true), ("collapseToEnd", false) })
            Method(
                p,
                name,
                0,
                (realm, self, _) =>
                {
                    if (EndsThis(realm, self) is not { } ends)
                        throw Of(realm).Error("InvalidStateError", name, "Selection", "there is no selection.");
                    (TextAnchor start, TextAnchor end) = Ordered(ends);
                    TextAnchor at = toStart ? start : end;
                    Of(realm).Select(at, at);
                    return JsValue.Undefined;
                }
            );
        Method(
            p,
            "extend",
            1,
            static (realm, self, arguments) =>
            {
                HtmlNode node = NodeArgument(arguments, 0, "extend", "Selection");
                uint offset = Offset(realm, arguments, 1);
                SelectionThis(self);
                if (!ReferenceEquals(RootOf(node), Of(realm).Document))
                    return JsValue.Undefined;
                if (EndsThis(realm, self) is not { } ends)
                    throw Of(realm)
                        .Error("InvalidStateError", "extend", "Selection", "This Selection object doesn't have any Ranges.");
                Of(realm).Select(ends.Anchor, Of(realm).EndAt(node, offset, "extend", "Selection"));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "setBaseAndExtent",
            4,
            static (realm, self, arguments) =>
            {
                const string method = "setBaseAndExtent";
                SelectionThis(self);
                RequireArguments(arguments, 4, method, "Selection");
                HtmlNode? anchor = NullableNodeArgument(arguments, 0, method, "Selection");
                HtmlNode? focus = NullableNodeArgument(arguments, 2, method, "Selection");
                // A conversion may run the script's code, so both come before the ends.
                uint anchorOffset = Offset(realm, arguments, 1);
                uint focusOffset = Offset(realm, arguments, 3);
                DomBindings dom = Of(realm);
                if (anchor is null)
                {
                    dom.Unselect();
                    return JsValue.Undefined;
                }
                TextAnchor start = dom.EndAt(anchor, anchorOffset, method, "Selection");
                dom.Select(start, focus is null ? start : dom.EndAt(focus, focusOffset, method, "Selection"));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "selectAllChildren",
            1,
            static (realm, self, arguments) =>
            {
                SelectionThis(self);
                HtmlNode node = NodeArgument(arguments, 0, "selectAllChildren", "Selection");
                (TextAnchor start, TextAnchor end) = Of(realm).Contents(node, "selectAllChildren", "Selection");
                // A text has no children.
                Of(realm).Select(start, DataOf(node) is null ? end : start);
                return JsValue.Undefined;
            }
        );
        AddRange();
    }

    private void AddRange()
    {
        JsObject p = _rangePrototype = new JsObject(Realm.ObjectPrototype);
        NativeFunction constructor = Interface(
            "Range",
            p,
            null,
            (_, _, newTarget) => NewRange(Realm.PrototypeFor(newTarget, p)).AsValue()
        );
        Method(
            DocumentPrototype,
            "createRange",
            0,
            static (realm, self, _) =>
            {
                HtmlDocument document = DocumentThis(self);
                DomRange range = Of(realm).NewRange(Of(realm)._rangePrototype);
                range.Start = range.End = new TextAnchor(document, -1);
                return range.AsValue();
            }
        );
        Getter(p, "startContainer", static (realm, self, _) => Of(realm).Wrap(RangeThis(self).Start.Node));
        Getter(p, "startOffset", static (_, self, _) => OffsetOf(RangeThis(self).Start));
        Getter(p, "endContainer", static (realm, self, _) => Of(realm).Wrap(RangeThis(self).End.Node));
        Getter(p, "endOffset", static (_, self, _) => OffsetOf(RangeThis(self).End));
        Getter(p, "collapsed", static (_, self, _) => RangeThis(self) is var range && range.Start == range.End);
        Getter(p, "commonAncestorContainer", static (realm, self, _) => Of(realm).Wrap(CommonAncestor(RangeThis(self))));
        foreach ((string name, bool isStart) in new[] { ("setStart", true), ("setEnd", false) })
            Method(
                p,
                name,
                2,
                (realm, self, arguments) =>
                {
                    DomRange range = RangeThis(self);
                    RequireArguments(arguments, 2, name, "Range");
                    HtmlNode node = NodeArgument(arguments, 0, name, "Range");
                    TextAnchor at = Of(realm).EndAt(node, Offset(realm, arguments, 1), name, "Range");
                    Of(realm).MoveEnd(range, at, isStart);
                    return JsValue.Undefined;
                }
            );
        foreach (
            (string name, bool isStart, bool isBefore) in new[]
            {
                ("setStartBefore", true, true),
                ("setStartAfter", true, false),
                ("setEndBefore", false, true),
                ("setEndAfter", false, false),
            }
        )
            Method(
                p,
                name,
                1,
                (realm, self, arguments) =>
                {
                    DomRange range = RangeThis(self);
                    HtmlNode node = Of(realm).Held(arguments, name);
                    Of(realm).MoveEnd(range, isBefore ? TextAnchor.Before(node) : TextAnchor.Behind(node), isStart);
                    return JsValue.Undefined;
                }
            );
        Method(
            p,
            "selectNode",
            1,
            static (realm, self, arguments) =>
            {
                DomRange range = RangeThis(self);
                HtmlNode node = Of(realm).Held(arguments, "selectNode");
                Of(realm).SetRange(range, TextAnchor.Before(node), TextAnchor.Behind(node));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "selectNodeContents",
            1,
            static (realm, self, arguments) =>
            {
                DomRange range = RangeThis(self);
                HtmlNode node = NodeArgument(arguments, 0, "selectNodeContents", "Range");
                (TextAnchor start, TextAnchor end) = Of(realm).Contents(node, "selectNodeContents", "Range");
                Of(realm).SetRange(range, start, end);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "collapse",
            0,
            static (realm, self, arguments) =>
            {
                DomRange range = RangeThis(self);
                TextAnchor at = Operations.ToBoolean(Argument(arguments, 0)) ? range.Start : range.End;
                Of(realm).SetRange(range, at, at);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "cloneRange",
            0,
            static (realm, self, _) =>
            {
                DomRange range = RangeThis(self);
                DomRange copy = Of(realm).NewRange(Of(realm)._rangePrototype);
                (copy.Start, copy.End) = (range.Start, range.End);
                return copy.AsValue();
            }
        );
        Method(p, "detach", 0, static (_, self, _) => RangeThis(self) is null ? JsValue.Null : JsValue.Undefined);
        Method(p, "toString", 0, static (_, self, _) => TextOf(RangeThis(self)));
        Method(p, "getBoundingClientRect", 0, static (realm, self, _) => Of(realm).Rect(Of(realm).BoxOf(RangeThis(self))));
        AddRangeContents(p, constructor);
    }

    private static JsException NoRange(string method) =>
        JsException.Type($"Failed to execute '{method}' on 'Selection': parameter 1 is not of type 'Range'.");

    private static DomSelection SelectionThis(JsValue self) =>
        self.ObjectOrNull as DomSelection ?? throw JsException.Type("Illegal invocation");

    private static (TextAnchor Anchor, TextAnchor Focus)? EndsThis(Realm realm, JsValue self)
    {
        SelectionThis(self);
        return Of(realm).Page.Selection is { } at ? (Shown(at.Anchor), Shown(at.Focus)) : null;

        // An end in a shadow tree is told as the place of its host.
        static TextAnchor Shown(TextAnchor end)
        {
            if (end.Node.OwnerDocument is { HasShadowTrees: true })
                while (RootOf(end.Node) is HtmlShadowRoot tree)
                {
                    if (tree.Host.ParentNode is null)
                        return new TextAnchor(tree.Host, -1);
                    end = TextAnchor.Before(tree.Host);
                }
            return end;
        }
    }

    private static DomRange RangeThis(JsValue self) =>
        self.ObjectOrNull as DomRange ?? throw JsException.Type("Illegal invocation");

    private DomRange NewRange(JsObject prototype)
    {
        if (_ranges.Count >= _mostRanges)
        {
            Heap.Step(_ranges.Count);
            _ranges.RemoveAll(static held => !held.TryGetTarget(out _));
            _mostRanges = Math.Max(LeastRanges, 2 * _ranges.Count);
        }
        var start = new TextAnchor(Document, -1);
        var range = new DomRange(prototype, start);
        _ranges.Add(new WeakReference<DomRange>(range));
        return range;
    }

    private DomRange RangeOf(DomSelection selection, (TextAnchor Anchor, TextAnchor Focus) ends)
    {
        (TextAnchor start, TextAnchor end) = Ordered(ends);
        if (selection.Range is { } own && own.Start == start && own.End == end)
            return own;
        DomRange range = NewRange(_rangePrototype);
        (range.Start, range.End) = (start, end);
        return selection.Range = range;
    }

    // Selects from one end to the other; what is not in the page's document is not selected.
    private bool Select(TextAnchor anchor, TextAnchor focus)
    {
        if (!ReferenceEquals(RootOf(anchor.Node), Document) || !ReferenceEquals(RootOf(focus.Node), Document))
            return false;
        Forget();
        Page.Selection = (anchor, focus);
        return true;
    }

    private void Unselect()
    {
        Forget();
        Page.Selection = null;
    }

    // The range that was the selection's is one of its own from here on.
    private void Forget() => ((DomSelection)_selectionObject!).Range = null;

    private void SetRange(DomRange range, TextAnchor start, TextAnchor end)
    {
        bool isSelected =
            ReferenceEquals(range, SelectedRange)
            && Page.Selection is { } ends
            && Ordered(ends) is var (first, last)
            && (first, last) == (range.Start, range.End);
        (range.Start, range.End) = (start, end);
        if (!isSelected)
            return;
        if (Select(start, end))
            ((DomSelection)_selectionObject!).Range = range;
        else
            Unselect();
    }

    // The other end comes along when the two would change places, or are in two trees.
    private void MoveEnd(DomRange range, TextAnchor at, bool isStart)
    {
        TextAnchor other = isStart ? range.End : range.Start;
        bool isApart = !ReferenceEquals(RootOf(at.Node), RootOf(other.Node));
        if (isStart)
            SetRange(range, at, isApart || Compare(at, other) > 0 ? at : other);
        else
            SetRange(range, isApart || Compare(other, at) > 0 ? at : other, at);
    }

    // A node that a parent holds, for the ends beside it.
    private HtmlNode Held(ReadOnlySpan<JsValue> arguments, string method)
    {
        HtmlNode node = NodeArgument(arguments, 0, method, "Range");
        return node.ParentNode is not null
            ? node
            : throw Error("InvalidNodeTypeError", method, "Range", "the given Node has no parent.");
    }

    private static string? DataOf(HtmlNode node) =>
        node switch
        {
            HtmlTextNode text => text.Text,
            HtmlComment comment => comment.Data,
            _ => null,
        };

    private (TextAnchor Start, TextAnchor End) Contents(HtmlNode node, string method, string type)
    {
        RefuseDoctype(node, method, type);
        return DataOf(node) is { } data
            ? (new TextAnchor(node, 0), new TextAnchor(node, data.Length))
            : (new TextAnchor(node, -1), new TextAnchor(node, -1, node.LastChild));
    }

    private void RefuseDoctype(HtmlNode node, string method, string type)
    {
        if (node is HtmlDocumentType doctype)
            throw Error("InvalidNodeTypeError", method, type, $"The node provided is of type '{doctype.Name}'.");
    }

    private static uint Offset(Realm realm, ReadOnlySpan<JsValue> arguments, int index) =>
        Argument(arguments, index) is { IsUndefined: false } given ? Operations.ToUint32(Operations.ToNumber(realm, given)) : 0;

    private TextAnchor EndAt(HtmlNode node, uint offset, string method, string type)
    {
        RefuseDoctype(node, method, type);
        if (DataOf(node) is { } data)
            return offset <= data.Length
                ? new TextAnchor(node, (int)offset)
                : throw Error(
                    "IndexSizeError",
                    method,
                    type,
                    $"The offset {offset} is larger than the node's length ({data.Length})."
                );
        HtmlNode? previous = null;
        for (uint i = 0; i < offset; i++)
        {
            Heap.Step();
            previous =
                (previous is null ? node.FirstChild : previous.NextSibling)
                ?? throw Error("IndexSizeError", method, type, $"There is no child at offset {offset}.");
        }
        return new TextAnchor(node, -1, previous);
    }

    private static int OffsetOf(TextAnchor end) =>
        DataOf(end.Node) is { } data ? Math.Clamp(end.Offset, 0, data.Length)
        : end.Previous is { } previous ? NumberOf(previous) + 1
        : 0;

    private static int NumberOf(HtmlNode node)
    {
        int number = 0;
        for (HtmlNode? before = node.PreviousSibling; before is not null; before = before.PreviousSibling)
        {
            Heap.Step();
            number++;
        }
        return number;
    }

    private static (TextAnchor Start, TextAnchor End) Ordered((TextAnchor Anchor, TextAnchor Focus) ends) =>
        Compare(ends.Anchor, ends.Focus) <= 0 ? ends : (ends.Focus, ends.Anchor);

    // The order of two ends in one tree.
    private static int Compare(TextAnchor a, TextAnchor b)
    {
        if (ReferenceEquals(a.Node, b.Node))
            return OffsetOf(a).CompareTo(OffsetOf(b));
        TreePosition position = PositionOf(b.Node, a.Node);
        if ((position & TreePosition.Contains) != 0)
            return -Compare(b, a);
        if ((position & TreePosition.ContainedBy) == 0)
            return (position & TreePosition.Following) != 0 ? -1 : 1;
        HtmlNode child = b.Node;
        for (; !ReferenceEquals(child.ParentNode, a.Node); child = child.ParentNode!)
            Heap.Step();
        return OffsetOf(a) <= NumberOf(child) ? -1 : 1;
    }

    private void MoveRanges(Func<TextAnchor, TextAnchor> moved)
    {
        if (_ranges.Count == 0)
            return;
        Heap.Step(_ranges.Count);
        foreach (WeakReference<DomRange> held in _ranges)
            if (held.TryGetTarget(out DomRange? range))
                (range.Start, range.End) = (moved(range.Start), moved(range.End));
    }

    private void RangesLeave(HtmlNode parent, HtmlNode child, HtmlNode? previous) =>
        MoveRanges(end =>
            ReferenceEquals(end.Previous, child) ? end with { Previous = previous }
            : ReferenceEquals(RootOf(end.Node), child) ? new TextAnchor(parent, -1, previous)
            : end
        );

    // The nodes between two ends in tree order, from the one that holds or follows the start to the last before the end.
    // Those that hold the end are among them.
    private static IEnumerable<HtmlNode> Between(TextAnchor start, TextAnchor end)
    {
        HtmlNode? last = After(end);
        for (HtmlNode? node = After(start); node is not null && !ReferenceEquals(node, last); node = Next(node))
        {
            Heap.Step();
            yield return node;
        }
        if (last is not null && ReferenceEquals(last, end.Node))
            yield return last;

        static HtmlNode? After(TextAnchor at) =>
            DataOf(at.Node) is not null ? at.Node
            : at.Previous is { } previous ? Past(previous)
            : Next(at.Node);
    }

    private static HtmlNode? Next(HtmlNode node) => node.FirstChild ?? Past(node);

    private static HtmlNode? Past(HtmlNode node)
    {
        for (HtmlNode? at = node; at is not null; at = at.ParentNode)
        {
            Heap.Step();
            if (at.NextSibling is { } next)
                return next;
        }
        return null;
    }

    // The part of a text that is between two ends around it.
    private static (int From, int To) PartOf(HtmlTextNode text, TextAnchor start, TextAnchor end)
    {
        int to = ReferenceEquals(text, end.Node) ? Math.Min(end.Offset, text.Text.Length) : text.Text.Length;
        return (ReferenceEquals(text, start.Node) ? Math.Min(start.Offset, to) : 0, to);
    }

    private static string TextOf(DomRange range)
    {
        var joined = new StringBuilder();
        foreach (HtmlNode node in Between(range.Start, range.End))
        {
            if (node is not HtmlTextNode text)
                continue;
            (int from, int to) = PartOf(text, range.Start, range.End);
            Heap.Allocate(2 * Heap.StringBytes(to - from));
            joined.Append(text.Text, from, to - from);
        }
        return joined.ToString();
    }

    // The box around the texts of a range and the elements that are whole in it.
    private LayoutRect BoxOf(DomRange range)
    {
        LayoutRect? box = null;
        foreach (LayoutRect part in BoxesOf(range))
            box = box is { } joined ? joined.UnionShown(part) : part;
        return box ?? default;
    }

    // In the order of the nodes: the boxes of an element's lines come before those of the texts in it.
    private List<LayoutRect> BoxesOf(DomRange range)
    {
        if (Page.Layout() is not { } layout)
            return [];
        var boxes = new List<(int Place, LayoutRect Box)>();
        var parts = new Dictionary<HtmlTextNode, (int From, int To)>(ReferenceEqualityComparer.Instance);
        var places = new Dictionary<HtmlTextNode, (int Own, int Inline)>(ReferenceEqualityComparer.Instance);
        var inline = new Dictionary<int, (LayoutRect Whole, List<LayoutRect> Lines)>();
        HtmlNode? past = null;
        int place = 0;
        // The place of the inline element that is whole in the range and holds the node.
        int holder = -1;
        bool isInside = false;
        foreach (HtmlNode node in Between(range.Start, range.End))
        {
            place++;
            if (isInside && ReferenceEquals(node, past))
                (isInside, holder) = (false, -1);
            if (node is HtmlTextNode text)
            {
                Heap.Allocate(2 * Heap.ObjectBytes);
                parts[text] = PartOf(text, range.Start, range.End);
                places[text] = (place, holder);
            }
            else if (!isInside && node is HtmlElement element && !HoldsNode(element, range.End.Node))
            {
                (isInside, past) = (true, Past(element));
                if (layout.BorderBox(element) is not { } border)
                    continue;
                Heap.Allocate(2 * Heap.ObjectBytes);
                if (BlockBox(element) is not null)
                    boxes.Add((place, border));
                else
                    inline[holder = place] = (border, []);
            }
        }
        foreach ((HtmlTextNode text, LayoutRect part) in TextBoxes.ByText(layout, parts))
        {
            (int own, int inlineOf) = places[text];
            Heap.Allocate(2 * Heap.ObjectBytes);
            boxes.Add((own, part));
            if (inlineOf >= 0)
                JoinLine(inline[inlineOf].Lines, part);
        }
        foreach ((int at, (LayoutRect whole, List<LayoutRect> lines)) in inline)
        foreach (LayoutRect line in lines.Count < 2 ? [whole] : lines)
            boxes.Add((at, line));
        Heap.Step(boxes.Count);
        return [.. boxes.OrderBy(static box => box.Place).Select(static box => box.Box)];
    }
}

/// <summary>The page's selection, one object for all: what is selected is the page's to know.</summary>
internal sealed class DomSelection(JsObject prototype) : JsObject(prototype)
{
    public DomRange? Range { get; set; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Range);
    }
}

/// <summary>A range between two ends, which a change of the document moves with what they stand by.</summary>
internal sealed class DomRange(JsObject prototype, TextAnchor start) : JsObject(prototype)
{
    public TextAnchor Start { get; set; } = start;

    public TextAnchor End { get; set; } = start;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        // The ends and the page's weak reference to the range.
        tracer.Add(2 * Heap.ObjectBytes);
        DomBindings.TraceTree(tracer, Start.Node);
        DomBindings.TraceTree(tracer, End.Node);
    }
}
