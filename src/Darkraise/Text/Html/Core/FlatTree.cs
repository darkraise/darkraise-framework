namespace Darkraise.Text.Html.Core;

/// <summary>
/// The tree as it is styled and shown (CSS Scoping §3.4): in place of a shadow host's children stands its shadow tree, and in
/// place of a slot's own content the nodes assigned to it. In a document without shadow trees it is the tree itself.
/// </summary>
internal static class FlatTree
{
    internal static HtmlNode? FirstChild(HtmlNode node)
    {
        if (node is not HtmlElement element)
            return node.FirstChild;
        if (element.ShadowRoot is { } root)
            return root.FirstChild;
        return AssignedOf(element) is { Count: > 0 } nodes ? nodes[0] : element.FirstChild;
    }

    internal static HtmlNode? LastChild(HtmlNode node)
    {
        if (node is not HtmlElement element)
            return node.LastChild;
        if (element.ShadowRoot is { } root)
            return root.LastChild;
        return AssignedOf(element) is { Count: > 0 } nodes ? nodes[^1] : element.LastChild;
    }

    internal static HtmlNode? NextSibling(HtmlNode node) =>
        node.ParentNode is HtmlElement { ShadowRoot: { } root } ? root.NextAssigned(node) : node.NextSibling;

    internal static HtmlNode? PreviousSibling(HtmlNode node) =>
        node.ParentNode is HtmlElement { ShadowRoot: { } root } ? root.PreviousAssigned(node) : node.PreviousSibling;

    /// <summary>The element a node is shown in; null for the root element, and for a node that is not shown.</summary>
    internal static HtmlElement? Parent(HtmlNode node) =>
        node.ParentNode switch
        {
            HtmlShadowRoot root => root.Host,
            HtmlElement { ShadowRoot: { } root } => root.SlotOf(node),
            HtmlElement parent when AssignedOf(parent) is not { Count: > 0 } => parent,
            _ => null,
        };

    internal static HtmlElement? FirstElement(HtmlElement element)
    {
        HtmlNode? node = FirstChild(element);
        while (node is not null and not HtmlElement)
            node = NextSibling(node);
        return (HtmlElement?)node;
    }

    internal static HtmlElement? NextElement(HtmlElement element)
    {
        HtmlNode? node = NextSibling(element);
        while (node is not null and not HtmlElement)
            node = NextSibling(node);
        return (HtmlElement?)node;
    }

    /// <summary>The nodes below an element in the order they are shown.</summary>
    internal static IEnumerable<HtmlNode> Descendants(HtmlElement root)
    {
        HtmlNode? node = FirstChild(root);
        while (node is not null)
        {
            yield return node;
            HtmlNode? next = FirstChild(node);
            while (next is null && node is not null && !ReferenceEquals(node, root))
            {
                next = NextSibling(node);
                node = next is null ? Parent(node) : node;
            }
            node = next;
        }
    }

    /// <summary>The parent of a node, and for a shadow root its host: every tree up to the document.</summary>
    internal static HtmlNode? ComposedParent(HtmlNode node) => node is HtmlShadowRoot root ? root.Host : node.ParentNode;

    /// <summary>Where an event goes on from a node: to the slot that shows it, from a shadow root to its host, else to the parent.</summary>
    internal static HtmlNode? EventParent(HtmlNode node) =>
        node.ParentNode is HtmlElement { ShadowRoot: { } root } parent ? root.SlotOf(node) ?? parent : ComposedParent(node);

    /// <summary>A node with all below it, the shadow trees of the elements among it included; a tree comes before what its host holds.</summary>
    internal static IEnumerable<HtmlNode> ComposedDescendants(HtmlNode start)
    {
        if (start is not HtmlElement { ShadowRoot: not null } && start.OwnerDocument is { HasShadowTrees: false })
        {
            yield return start;
            foreach (HtmlNode node in start.Descendants())
                yield return node;
            yield break;
        }
        var pending = new Stack<HtmlNode>();
        pending.Push(start);
        while (pending.TryPop(out HtmlNode? node))
        {
            yield return node;
            for (HtmlNode? child = node.LastChild; child is not null; child = child.PreviousSibling)
                pending.Push(child);
            if (node is HtmlElement { ShadowRoot: { } root })
                pending.Push(root);
        }
    }

    private static IReadOnlyList<HtmlNode>? AssignedOf(HtmlElement element) =>
        element.OwnerDocument is { HasShadowTrees: true }
        && HtmlShadowRoot.IsSlot(element)
        && RootOf(element) is HtmlShadowRoot root
            ? root.AssignedTo(element)
            : null;

    /// <summary>The root of the tree a node is in: a document, a shadow root, or a node that is in none.</summary>
    internal static HtmlNode RootOf(HtmlNode node)
    {
        while (node.ParentNode is { } parent)
            node = parent;
        return node;
    }

    /// <summary>Whether a node is in a document, in one of its shadow trees or outside them.</summary>
    internal static bool IsIn(HtmlDocument? document, HtmlNode node)
    {
        HtmlNode root = RootOf(node);
        while (root is HtmlShadowRoot shadow)
            root = RootOf(shadow.Host);
        return ReferenceEquals(root, document);
    }
}
