using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.Extensions;

/// <summary>
/// LINQ-style extension methods for navigating and mutating the HTML DOM tree from any <see cref="HtmlNode"/>.
/// </summary>
public static class HtmlNodeExtensions
{
    // -------------------------------------------------------------------------
    // Ancestor traversal
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns all ancestor nodes of <paramref name="node"/> that are <see cref="HtmlElement"/> instances,
    /// starting from the immediate parent and walking toward the document root.
    /// </summary>
    /// <param name="node">The node whose ancestors are enumerated.</param>
    /// <returns>A lazy sequence of ancestor elements in document-root direction.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="node"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlElement> Ancestors(this HtmlNode node)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        return AncestorsIterator(node);

        static IEnumerable<HtmlElement> AncestorsIterator(HtmlNode source)
        {
            var current = source.ParentNode;
            while (current is not null)
            {
                if (current is HtmlElement element)
                {
                    yield return element;
                }

                current = current.ParentNode;
            }
        }
    }

    /// <summary>
    /// Returns <paramref name="node"/> followed by all of its ancestor nodes,
    /// starting with the node itself and walking toward the document root.
    /// </summary>
    /// <param name="node">The node to include first.</param>
    /// <returns>A lazy sequence containing the node and all of its ancestors.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="node"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlNode> AncestorsAndSelf(this HtmlNode node)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        return AncestorsAndSelfIterator(node);

        static IEnumerable<HtmlNode> AncestorsAndSelfIterator(HtmlNode source)
        {
            var current = source;
            while (current is not null)
            {
                yield return current;
                current = current.ParentNode;
            }
        }
    }

    // -------------------------------------------------------------------------
    // Direct child traversal
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns all direct child nodes of <paramref name="node"/> that are <see cref="HtmlElement"/> instances.
    /// </summary>
    /// <param name="node">The parent node.</param>
    /// <returns>A lazy sequence of direct child elements.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="node"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlElement> Elements(this HtmlNode node)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        return ElementsIterator(node);

        static IEnumerable<HtmlElement> ElementsIterator(HtmlNode parent)
        {
            foreach (var child in parent.ChildNodes)
            {
                if (child is HtmlElement element)
                {
                    yield return element;
                }
            }
        }
    }

    /// <summary>
    /// Returns all direct child nodes of <paramref name="node"/> that are <see cref="HtmlElement"/> instances
    /// with the given <paramref name="tagName"/>. The comparison is case-insensitive.
    /// </summary>
    /// <param name="node">The parent node.</param>
    /// <param name="tagName">The tag name to match (e.g. <c>"div"</c> or <c>"DIV"</c>).</param>
    /// <returns>A lazy sequence of matching direct child elements.</returns>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="node"/> or <paramref name="tagName"/> is <see langword="null"/>.
    /// </exception>
    public static IEnumerable<HtmlElement> Elements(this HtmlNode node, string tagName)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        if (tagName is null)
        {
            throw new ArgumentNullException(nameof(tagName));
        }

        return ElementsByTagIterator(node, tagName);

        static IEnumerable<HtmlElement> ElementsByTagIterator(HtmlNode parent, string tag)
        {
            foreach (var child in parent.ChildNodes)
            {
                if (child is HtmlElement element &&
                    element.LocalName.Equals(tag, StringComparison.OrdinalIgnoreCase))
                {
                    yield return element;
                }
            }
        }
    }

    // -------------------------------------------------------------------------
    // Descendant traversal
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns all descendant nodes of <paramref name="node"/> in document order (depth-first, pre-order).
    /// Delegates to <see cref="HtmlNode.Descendants"/>.
    /// </summary>
    /// <param name="node">The node whose descendants are enumerated.</param>
    /// <returns>A lazy sequence of all descendant nodes.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="node"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlNode> Descendants(this HtmlNode node)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        return node.Descendants();
    }

    /// <summary>
    /// Returns <paramref name="node"/> followed by all of its descendant nodes in document order.
    /// </summary>
    /// <param name="node">The node to include first.</param>
    /// <returns>A lazy sequence containing the node itself and all of its descendants.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="node"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlNode> DescendantsAndSelf(this HtmlNode node)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        return DescendantsAndSelfIterator(node);

        static IEnumerable<HtmlNode> DescendantsAndSelfIterator(HtmlNode source)
        {
            yield return source;

            foreach (var descendant in source.Descendants())
            {
                yield return descendant;
            }
        }
    }

    /// <summary>
    /// Returns all descendant nodes of <paramref name="node"/> that are <see cref="HtmlElement"/> instances,
    /// in document order. Delegates to <see cref="HtmlNode.DescendantElements"/>.
    /// </summary>
    /// <param name="node">The node whose descendant elements are enumerated.</param>
    /// <returns>A lazy sequence of all descendant elements.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="node"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlElement> DescendantElements(this HtmlNode node)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        return node.DescendantElements();
    }

    /// <summary>
    /// Returns all descendant nodes of <paramref name="node"/> that are <see cref="HtmlElement"/> instances
    /// with the given <paramref name="tagName"/>, in document order. The comparison is case-insensitive.
    /// </summary>
    /// <param name="node">The node whose descendant elements are enumerated.</param>
    /// <param name="tagName">The tag name to match (e.g. <c>"span"</c>).</param>
    /// <returns>A lazy sequence of matching descendant elements.</returns>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="node"/> or <paramref name="tagName"/> is <see langword="null"/>.
    /// </exception>
    public static IEnumerable<HtmlElement> DescendantElements(this HtmlNode node, string tagName)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        if (tagName is null)
        {
            throw new ArgumentNullException(nameof(tagName));
        }

        return DescendantElementsByTagIterator(node, tagName);

        static IEnumerable<HtmlElement> DescendantElementsByTagIterator(HtmlNode source, string tag)
        {
            foreach (var element in source.DescendantElements())
            {
                if (element.LocalName.Equals(tag, StringComparison.OrdinalIgnoreCase))
                {
                    yield return element;
                }
            }
        }
    }

    // -------------------------------------------------------------------------
    // Sibling traversal
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns all sibling nodes that follow <paramref name="node"/> in the parent's child list,
    /// in document order. Only nodes that are <see cref="HtmlElement"/> instances are returned.
    /// </summary>
    /// <param name="node">The reference node.</param>
    /// <returns>A lazy sequence of following sibling nodes.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="node"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlNode> FollowingSiblings(this HtmlNode node)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        return FollowingSiblingsIterator(node);

        static IEnumerable<HtmlNode> FollowingSiblingsIterator(HtmlNode source)
        {
            var current = source.NextSibling;
            while (current is not null)
            {
                yield return current;
                current = current.NextSibling;
            }
        }
    }

    /// <summary>
    /// Returns all sibling nodes that precede <paramref name="node"/> in the parent's child list,
    /// in reverse document order (nearest sibling first).
    /// </summary>
    /// <param name="node">The reference node.</param>
    /// <returns>A lazy sequence of preceding sibling nodes, nearest first.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="node"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlNode> PrecedingSiblings(this HtmlNode node)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        return PrecedingSiblingsIterator(node);

        static IEnumerable<HtmlNode> PrecedingSiblingsIterator(HtmlNode source)
        {
            var current = source.PreviousSibling;
            while (current is not null)
            {
                yield return current;
                current = current.PreviousSibling;
            }
        }
    }

    /// <summary>
    /// Returns all nodes in <paramref name="node"/>'s parent child list that come after
    /// <paramref name="node"/>, in document order. Equivalent to <see cref="FollowingSiblings"/>.
    /// </summary>
    /// <param name="node">The reference node.</param>
    /// <returns>A lazy sequence of nodes after this node within the same parent.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="node"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlNode> NodesAfterSelf(this HtmlNode node)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        return NodesAfterSelfIterator(node);

        static IEnumerable<HtmlNode> NodesAfterSelfIterator(HtmlNode source)
        {
            var current = source.NextSibling;
            while (current is not null)
            {
                yield return current;
                current = current.NextSibling;
            }
        }
    }

    /// <summary>
    /// Returns all nodes in <paramref name="node"/>'s parent child list that come before
    /// <paramref name="node"/>, in document order (earliest sibling first).
    /// </summary>
    /// <param name="node">The reference node.</param>
    /// <returns>A lazy sequence of nodes before this node within the same parent, in document order.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="node"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlNode> NodesBeforeSelf(this HtmlNode node)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        return NodesBeforeSelfIterator(node);

        static IEnumerable<HtmlNode> NodesBeforeSelfIterator(HtmlNode source)
        {
            // Collect into a stack so we can yield in document order (first to last).
            var stack = new Stack<HtmlNode>();
            var current = source.PreviousSibling;
            while (current is not null)
            {
                stack.Push(current);
                current = current.PreviousSibling;
            }

            while (stack.Count > 0)
            {
                yield return stack.Pop();
            }
        }
    }

    // -------------------------------------------------------------------------
    // Mutation
    // -------------------------------------------------------------------------

    /// <summary>
    /// Removes <paramref name="node"/> from its parent node.
    /// If <paramref name="node"/> has no parent this call is a no-op.
    /// </summary>
    /// <param name="node">The node to remove.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="node"/> is <see langword="null"/>.</exception>
    public static void Remove(this HtmlNode node)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        node.ParentNode?.RemoveChild(node);
    }
}
