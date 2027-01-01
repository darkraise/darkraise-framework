using Darkraise.Layout;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// What a Range compares, makes and changes (DOM §5.5), without recursion: scripts nest nodes to any depth. A range's ends stand
// behind a child, so they move with what a change takes out or puts in.
internal sealed partial class DomBindings
{
    private void AddRangeContents(JsObject p, JsObject constructor)
    {
        foreach (JsObject target in new[] { p, constructor })
            AddConstants(target, ("START_TO_START", 0), ("START_TO_END", 1), ("END_TO_END", 2), ("END_TO_START", 3));
        Method(
            p,
            "compareBoundaryPoints",
            2,
            static (realm, self, arguments) =>
            {
                const string method = "compareBoundaryPoints";
                DomRange range = RangeThis(self);
                RequireArguments(arguments, 2, method, "Range");
                uint how = Operations.ToUint32(Operations.ToNumber(realm, arguments[0])) & 0xFFFF;
                if (arguments[1].ObjectOrNull is not DomRange other)
                    throw JsException.Type(
                        "Failed to execute 'compareBoundaryPoints' on 'Range': parameter 2 is not of type 'Range'."
                    );
                if (how > 3)
                    throw Of(realm)
                        .Error(
                            "NotSupportedError",
                            method,
                            "Range",
                            "The comparison method provided must be one of 'START_TO_START', 'START_TO_END', 'END_TO_END', or 'END_TO_START'."
                        );
                if (!ReferenceEquals(RootOf(range.Start.Node), RootOf(other.Start.Node)))
                    throw Of(realm)
                        .Error(
                            "WrongDocumentError",
                            method,
                            "Range",
                            "The source range is in a different document than this range."
                        );
                return Math.Sign(Compare(how is 0 or 3 ? range.Start : range.End, how is 0 or 1 ? other.Start : other.End));
            }
        );
        Method(
            p,
            "comparePoint",
            2,
            static (realm, self, arguments) =>
            {
                DomRange range = RangeThis(self);
                TextAnchor at = Of(realm).PointArgument(range, arguments, "comparePoint", out bool isApart);
                if (isApart)
                    throw Of(realm)
                        .Error(
                            "WrongDocumentError",
                            "comparePoint",
                            "Range",
                            "The node provided and the Range are not in the same tree."
                        );
                return Compare(at, range.Start) < 0 ? -1
                    : Compare(at, range.End) > 0 ? 1
                    : 0;
            }
        );
        Method(
            p,
            "isPointInRange",
            2,
            static (realm, self, arguments) =>
            {
                DomRange range = RangeThis(self);
                TextAnchor at = Of(realm).PointArgument(range, arguments, "isPointInRange", out bool isApart);
                return !isApart && Compare(at, range.Start) >= 0 && Compare(at, range.End) <= 0;
            }
        );
        Method(
            p,
            "intersectsNode",
            1,
            static (_, self, arguments) =>
            {
                DomRange range = RangeThis(self);
                HtmlNode node = NodeArgument(arguments, 0, "intersectsNode", "Range");
                return ReferenceEquals(RootOf(node), RootOf(range.Start.Node))
                    && (
                        node.ParentNode is null
                        || Compare(TextAnchor.Before(node), range.End) < 0 && Compare(TextAnchor.Behind(node), range.Start) > 0
                    );
            }
        );
        Method(
            p,
            "cloneContents",
            0,
            static (realm, self, _) => Of(realm).Wrap(Of(realm).TakeContents(RangeThis(self), copies: true, "cloneContents"))
        );
        Method(
            p,
            "extractContents",
            0,
            static (realm, self, _) => Of(realm).Wrap(Of(realm).TakeContents(RangeThis(self), copies: false, "extractContents"))
        );
        Method(
            p,
            "deleteContents",
            0,
            static (realm, self, _) =>
            {
                Of(realm).DeleteContents(RangeThis(self));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "insertNode",
            1,
            static (realm, self, arguments) =>
            {
                DomRange range = RangeThis(self);
                Of(realm).InsertAt(range, NodeArgument(arguments, 0, "insertNode", "Range"), "insertNode");
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "surroundContents",
            1,
            static (realm, self, arguments) =>
            {
                DomRange range = RangeThis(self);
                Of(realm).Surround(range, NodeArgument(arguments, 0, "surroundContents", "Range"));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "createContextualFragment",
            1,
            static (realm, self, arguments) =>
            {
                HtmlNode node = RangeThis(self).Start.Node;
                RequireArguments(arguments, 1, "createContextualFragment", "Range");
                string markup = Checked(
                    realm,
                    arguments[0],
                    TrustedKind.Html,
                    "Range",
                    "createContextualFragment",
                    isMethod: true
                );
                DomBindings dom = Of(realm);
                HtmlElement? context = node as HtmlElement ?? node.ParentNode as HtmlElement;
                if (context is null or { LocalName: "html", IsSvg: false, IsMathMl: false, Foreign: null })
                    context = (node as HtmlDocument ?? node.OwnerDocument ?? dom.Document).CreateElement("body");
                HtmlDocumentFragment made = dom.Parse(markup, context, RunsScriptsIn(node));
                dom.LetRun(made);
                return dom.Wrap(made);
            }
        );
        Method(p, "getClientRects", 0, static (realm, self, _) => Of(realm).ClientRects(Of(realm).BoxesOf(RangeThis(self))));
    }

    private TextAnchor PointArgument(DomRange range, ReadOnlySpan<JsValue> arguments, string method, out bool isApart)
    {
        RequireArguments(arguments, 2, method, "Range");
        HtmlNode node = NodeArgument(arguments, 0, method, "Range");
        uint offset = Offset(Realm, arguments, 1);
        isApart = !ReferenceEquals(RootOf(node), RootOf(range.Start.Node));
        return isApart ? default : EndAt(node, offset, method, "Range");
    }

    // The node among the ancestors of an end, itself among them, that has the parent.
    private static HtmlNode ChildTowards(HtmlNode parent, HtmlNode node)
    {
        while (!ReferenceEquals(node.ParentNode, parent))
        {
            Heap.Step();
            node = node.ParentNode!;
        }
        return node;
    }

    private static HtmlNode CommonAncestor(DomRange range)
    {
        HtmlNode node = range.Start.Node;
        while (!HoldsNode(node, range.End.Node))
        {
            Heap.Step();
            node = node.ParentNode!;
        }
        return node;
    }

    private static bool HoldsNode(HtmlNode node, HtmlNode inner) =>
        ReferenceEquals(node, inner) || (PositionOf(inner, node) & TreePosition.ContainedBy) != 0;

    // The children after an end that stands in their parent, up to one that is not among them.
    private static List<HtmlNode> ChildrenAfter(HtmlNode parent, HtmlNode? previous, HtmlNode? until)
    {
        var children = new List<HtmlNode>();
        HtmlNode? child = previous is null ? parent.FirstChild : previous.NextSibling;
        for (; child is not null && !ReferenceEquals(child, until); child = child.NextSibling)
        {
            Heap.Step();
            Heap.Allocate(IntPtr.Size);
            children.Add(child);
        }
        return children;
    }

    // Clone the contents of a range, or extract them: what is whole in it moves then, and what an end stands in is copied as
    // far as the range goes.
    private HtmlDocumentFragment TakeContents(DomRange range, bool copies, string method)
    {
        (TextAnchor start, TextAnchor end) = (range.Start, range.End);
        HtmlDocument owner = start.Node as HtmlDocument ?? start.Node.OwnerDocument ?? Document;
        var fragment = new HtmlDocumentFragment(owner);
        Heap.Allocate(SizeOf(fragment));
        if (start == end)
            return fragment;
        if (ReferenceEquals(start.Node, end.Node) && DataOf(start.Node) is not null)
        {
            fragment.AppendChild(TakeText(start.Node, start.Offset, end.Offset, copies));
            if (!copies)
                SetRange(range, start, start);
            return fragment;
        }
        HtmlNode common = CommonAncestor(range);
        HtmlNode? first = ReferenceEquals(start.Node, common) ? null : ChildTowards(common, start.Node);
        HtmlNode? last = ReferenceEquals(end.Node, common) ? null : ChildTowards(common, end.Node);
        List<HtmlNode> between = ChildrenAfter(common, first ?? start.Previous, last ?? NextOf(end));
        if (between.Exists(node => node is HtmlDocumentType))
            throw Error("HierarchyRequestError", method, "Range", "A doctype may not be inserted by this method.");
        TextAnchor after = AfterTaking(range);

        if (first is not null)
        {
            HtmlNode part = TakeStart(start, copies);
            for (HtmlNode node = start.Node; !ReferenceEquals(node, first); )
            {
                HtmlNode parent = node.ParentNode!;
                HtmlNode outer = CopyNode(parent, deep: false, owner);
                outer.AppendChild(part);
                TakeAll(ChildrenAfter(parent, node, null), outer, copies, owner);
                (node, part) = (parent, outer);
            }
            fragment.AppendChild(part);
        }
        TakeAll(between, fragment, copies, owner);
        if (last is not null)
        {
            HtmlNode part = TakeEnd(end, copies);
            for (HtmlNode node = end.Node; !ReferenceEquals(node, last); )
            {
                HtmlNode parent = node.ParentNode!;
                HtmlNode outer = CopyNode(parent, deep: false, owner);
                TakeAll(ChildrenAfter(parent, null, node), outer, copies, owner);
                outer.AppendChild(part);
                (node, part) = (parent, outer);
            }
            fragment.AppendChild(part);
        }
        if (!copies)
            SetRange(range, after, after);
        return fragment;

        HtmlNode TakeStart(TextAnchor at, bool copying)
        {
            if (DataOf(at.Node) is { } data)
                return TakeText(at.Node, at.Offset, data.Length, copying);
            HtmlNode copy = CopyNode(at.Node, deep: false, owner);
            TakeAll(ChildrenAfter(at.Node, at.Previous, null), copy, copying, owner);
            return copy;
        }

        HtmlNode TakeEnd(TextAnchor at, bool copying)
        {
            if (DataOf(at.Node) is not null)
                return TakeText(at.Node, 0, at.Offset, copying);
            HtmlNode copy = CopyNode(at.Node, deep: false, owner);
            TakeAll(ChildrenAfter(at.Node, null, NextOf(at)), copy, copying, owner);
            return copy;
        }
    }

    private static HtmlNode? NextOf(TextAnchor at) => at.Previous is null ? at.Node.FirstChild : at.Previous.NextSibling;

    private void TakeAll(List<HtmlNode> nodes, HtmlNode parent, bool copies, HtmlDocument owner)
    {
        foreach (HtmlNode node in nodes)
        {
            Heap.Step();
            parent.AppendChild(copies ? CopyNode(node, deep: true, owner) : node);
        }
    }

    // A text or a comment with the characters between two places, which the node itself loses unless they are copied.
    private HtmlNode TakeText(HtmlNode node, int from, int to, bool copies)
    {
        string data = DataOf(node)!;
        to = Math.Min(to, data.Length);
        from = Math.Min(from, to);
        HtmlNode part = CopyNode(node, deep: false, node.OwnerDocument ?? Document);
        Heap.Allocate(Heap.StringBytes(to - from));
        part.NodeValue = data[from..to];
        if (!copies)
            ReplaceData(node, from, to - from, "");
        return part;
    }

    // Where a range stands once its contents are gone: at its start, or behind what held the start and not the end.
    private static TextAnchor AfterTaking(DomRange range)
    {
        HtmlNode node = range.Start.Node;
        if (HoldsNode(node, range.End.Node))
            return range.Start;
        while (node.ParentNode is { } parent && !HoldsNode(parent, range.End.Node))
        {
            Heap.Step();
            node = parent;
        }
        return TextAnchor.Behind(node);
    }

    private void DeleteContents(DomRange range)
    {
        (TextAnchor start, TextAnchor end) = (range.Start, range.End);
        if (start == end)
            return;
        if (ReferenceEquals(start.Node, end.Node) && DataOf(start.Node) is not null)
        {
            ReplaceData(start.Node, start.Offset, end.Offset - start.Offset, "");
            SetRange(range, start, start);
            return;
        }
        TextAnchor after = AfterTaking(range);
        var whole = new List<HtmlNode>();
        HtmlNode? past = null;
        bool isInside = false;
        foreach (HtmlNode node in Between(start, end))
        {
            isInside &= !ReferenceEquals(node, past);
            if (isInside || ReferenceEquals(node, start.Node) || HoldsNode(node, end.Node))
                continue;
            (isInside, past) = (true, Past(node));
            Heap.Allocate(IntPtr.Size);
            whole.Add(node);
        }
        if (DataOf(start.Node) is { } first)
            ReplaceData(start.Node, start.Offset, first.Length - start.Offset, "");
        foreach (HtmlNode node in whole)
        {
            Heap.Step();
            node.ParentNode?.RemoveChild(node);
        }
        if (DataOf(end.Node) is not null)
            ReplaceData(end.Node, 0, end.Offset, "");
        SetRange(range, after, after);
    }

    private void InsertAt(DomRange range, HtmlNode node, string method)
    {
        TextAnchor start = range.Start;
        if (start.Node is HtmlComment)
            throw Error(
                "HierarchyRequestError",
                method,
                "Range",
                $"Nodes of type '{NodeName(node)}' may not be inserted inside nodes of type '#comment'."
            );
        if (ReferenceEquals(start.Node, node) || start.Node is HtmlTextNode { ParentNode: null })
            throw Error(
                "HierarchyRequestError",
                method,
                "Range",
                "The text that would be split has no parent or is the node itself."
            );
        var text = start.Node as HtmlTextNode;
        HtmlNode? before = text ?? NextOf(start);
        HtmlNode parent = text?.ParentNode ?? start.Node;
        CheckInsertion(parent, node, before, method, "Range");
        if (text is not null)
            before = SplitText(text, start.Offset);
        if (ReferenceEquals(before, node))
            before = node.NextSibling;
        Insert(parent, node, before, method, "Range");
        if (range.Start != range.End)
            return;
        if ((before is null ? parent.LastChild : before.PreviousSibling) is { } last)
            SetRange(range, range.Start, TextAnchor.Behind(last));
    }

    private void Surround(DomRange range, HtmlNode around)
    {
        const string method = "surroundContents";
        HtmlNode common = CommonAncestor(range);
        foreach (HtmlNode end in new[] { range.Start.Node, range.End.Node })
            if (!ReferenceEquals(end, common) && !(end is HtmlTextNode && ReferenceEquals(end.ParentNode, common)))
                throw Error("InvalidStateError", method, "Range", "The Range has partially selected a non-Text node.");
        if (around is HtmlDocument or HtmlDocumentType or HtmlDocumentFragment)
            throw Error("InvalidNodeTypeError", method, "Range", $"The node provided is of type '{NodeName(around)}'.");
        if (DataOf(around) is not null)
            throw Error("HierarchyRequestError", method, "Range", "This node type does not support this method.");
        HtmlDocumentFragment contents = TakeContents(range, copies: false, method);
        if (around.FirstChild is not null)
            ReplaceAll(around, null);
        InsertAt(range, around, method);
        Insert(around, contents, null, method, "Range");
        SetRange(range, TextAnchor.Before(around), TextAnchor.Behind(around));
    }

    // CharacterData's and Text's methods, which ranges are changed with.

    private void AddTextMethods()
    {
        JsObject p = CharacterDataPrototype;
        Method(
            p,
            "substringData",
            2,
            static (realm, self, arguments) =>
            {
                HtmlNode node = CharacterDataThis(self);
                (int from, int count) = Of(realm).PartArguments(node, arguments, "substringData");
                Heap.Allocate(Heap.StringBytes(count));
                return DataOf(node)!.Substring(from, count);
            }
        );
        Method(
            p,
            "appendData",
            1,
            static (realm, self, arguments) =>
            {
                HtmlNode node = CharacterDataThis(self);
                RequireArguments(arguments, 1, "appendData", "CharacterData");
                string data = Text(realm, arguments[0]);
                Of(realm).ReplaceData(node, DataOf(node)!.Length, 0, data);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "insertData",
            2,
            static (realm, self, arguments) =>
            {
                HtmlNode node = CharacterDataThis(self);
                RequireArguments(arguments, 2, "insertData", "CharacterData");
                uint from = Operations.ToUint32(Operations.ToNumber(realm, arguments[0]));
                string data = Text(realm, arguments[1]);
                Of(realm).ReplaceData(node, Of(realm).PlaceIn(node, from, "insertData"), 0, data);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "deleteData",
            2,
            static (realm, self, arguments) =>
            {
                HtmlNode node = CharacterDataThis(self);
                (int from, int count) = Of(realm).PartArguments(node, arguments, "deleteData");
                Of(realm).ReplaceData(node, from, count, "");
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "replaceData",
            3,
            static (realm, self, arguments) =>
            {
                HtmlNode node = CharacterDataThis(self);
                RequireArguments(arguments, 3, "replaceData", "CharacterData");
                string data = Text(realm, arguments[2]);
                (int from, int count) = Of(realm).PartArguments(node, arguments, "replaceData");
                Of(realm).ReplaceData(node, from, count, data);
                return JsValue.Undefined;
            }
        );
        Method(
            TextPrototype,
            "splitText",
            1,
            static (realm, self, arguments) =>
            {
                var text = CharacterDataThis(self) as HtmlTextNode ?? throw JsException.Type("Illegal invocation");
                RequireArguments(arguments, 1, "splitText", "Text");
                uint at = Operations.ToUint32(Operations.ToNumber(realm, arguments[0]));
                return Of(realm).Wrap(Of(realm).SplitText(text, Of(realm).PlaceIn(text, at, "splitText", "Text")));
            }
        );
        Getter(
            TextPrototype,
            "wholeText",
            static (_, self, _) =>
            {
                HtmlNode node = CharacterDataThis(self);
                while (node.PreviousSibling is HtmlTextNode previous)
                {
                    Heap.Step();
                    node = previous;
                }
                var whole = new DomMarkup.Builder();
                for (HtmlNode? text = node; text is HtmlTextNode part; text = text.NextSibling)
                {
                    Heap.Step();
                    whole.Append(part.Text);
                }
                return whole.ToString();
            }
        );
    }

    private int PlaceIn(HtmlNode node, uint offset, string method, string type = "CharacterData") =>
        DataOf(node)!.Length is var length && offset <= length
            ? (int)offset
            : throw Error(
                "IndexSizeError",
                method,
                type,
                type == "Text"
                    ? $"The offset {offset} is larger than the Text node's length."
                    : $"The offset {offset} is greater than the node's length ({length})."
            );

    private (int From, int Count) PartArguments(HtmlNode node, ReadOnlySpan<JsValue> arguments, string method)
    {
        RequireArguments(arguments, 2, method, "CharacterData");
        uint from = Operations.ToUint32(Operations.ToNumber(Realm, arguments[0]));
        uint count = Operations.ToUint32(Operations.ToNumber(Realm, arguments[1]));
        int at = PlaceIn(node, from, method);
        return (at, (int)Math.Min(count, (uint)(DataOf(node)!.Length - at)));
    }

    // The change that a text is told of while a part of it is replaced.
    private TextEdit? _edit;

    private void ReplaceData(HtmlNode node, int from, int count, string data)
    {
        if (count == 0 && data.Length == 0)
            return;
        string old = DataOf(node)!;
        long length = (long)old.Length - count + data.Length;
        if (length > Realm.MaxStringLength)
            throw JsException.Range("Invalid string length");
        Heap.Allocate(Heap.StringBytes(length));
        Heap.StepText((int)length);
        _edit = new TextEdit(from, count, data.Length);
        try
        {
            node.NodeValue = string.Concat(old.AsSpan(0, from), data, old.AsSpan(from + count));
        }
        finally
        {
            _edit = null;
        }
    }

    // The text behind a place as a node of its own after this one, to which the ends of ranges go with it.
    private HtmlTextNode SplitText(HtmlTextNode text, int at)
    {
        string data = text.Text;
        Heap.Allocate(Heap.StringBytes(data.Length - at));
        var rest = (HtmlTextNode)CopyNode(text, deep: false, text.OwnerDocument ?? Document);
        rest.Text = data[at..];
        if (text.ParentNode is { } parent)
        {
            Insert(parent, rest, text.NextSibling, "splitText", "Text");
            MoveRanges(end =>
                ReferenceEquals(end.Node, text) && end.Offset > at ? new TextAnchor(rest, end.Offset - at)
                : ReferenceEquals(end.Previous, text) ? end with { Previous = rest }
                : end
            );
        }
        ReplaceData(text, at, data.Length - at, "");
        return rest;
    }
}
