using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.XPath.Expressions;

/// <summary>
/// Represents an XPath location path, either absolute (starting with <c>/</c>) or relative.
/// </summary>
/// <remarks>
/// A location path is an ordered sequence of <see cref="LocationStep"/> objects.
/// Each step is evaluated relative to the node-set produced by the previous step.
/// <para>
/// Examples:
/// <list type="bullet">
///   <item><description><c>/html/body/div</c> — absolute path, three steps.</description></item>
///   <item><description><c>foo/bar</c> — relative path, two steps.</description></item>
///   <item><description><c>//div[@class]</c> — absolute path using abbreviated <c>//</c>.</description></item>
/// </list>
/// </para>
/// </remarks>
/// <param name="isAbsolute">
/// <see langword="true"/> when the path starts with <c>/</c> and is evaluated from the
/// document root; <see langword="false"/> when the path is relative to the context node.
/// </param>
/// <param name="steps">
/// The ordered sequence of location steps that make up this path.
/// </param>
internal sealed class LocationPath(bool isAbsolute, IReadOnlyList<LocationStep> steps) : XPathExpression
{
    /// <summary>
    /// Gets a value indicating whether this path is absolute (rooted at the document node).
    /// </summary>
    internal bool IsAbsolute { get; } = isAbsolute;

    /// <summary>
    /// Gets the ordered list of location steps in this path.
    /// </summary>
    internal IReadOnlyList<LocationStep> Steps { get; } = steps;

    // -------------------------------------------------------------------------
    // Evaluation
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    /// <returns>
    /// An <see cref="IReadOnlyList{T}"/> of <see cref="HtmlNode"/> representing
    /// the node-set produced by evaluating each step in sequence.
    /// For a single-step attribute path (e.g., <c>@id</c>), returns the attribute
    /// value as a <see cref="string"/> or an empty string if not found.
    /// </returns>
    internal override object Evaluate(XPathEvaluationContext context)
    {
        // Special case: single-step relative attribute path like @id or @class
        // Return the attribute value as a string instead of a node set.
        if (!IsAbsolute && Steps.Count == 1 && Steps[0].Axis == XPathAxis.Attribute)
        {
            var attrValue = EvaluateAttributeStep(Steps[0], context.ContextNode);
            return attrValue ?? string.Empty;
        }

        // Start from the document root for absolute paths; from the context node otherwise.
        HtmlNode startNode;
        if (IsAbsolute)
        {
            var doc = context.ContextNode.OwnerDocument;
            if (doc is not null && doc.HasChildNodes)
            {
                startNode = doc;
            }
            else
            {
                // Detached element: walk up to the root of its subtree.
                startNode = context.ContextNode;
                while (startNode.ParentNode is not null)
                    startNode = startNode.ParentNode;
            }
        }
        else
        {
            startNode = context.ContextNode;
        }

        IReadOnlyList<HtmlNode> currentNodes = [startNode];

        foreach (var step in Steps)
        {
            var nextNodes = new List<HtmlNode>();

            for (var i = 0; i < currentNodes.Count; i++)
            {
                var stepContext = context.WithNode(currentNodes[i], i + 1, currentNodes.Count);
                var stepNodes = EvaluateStep(step, stepContext);
                nextNodes.AddRange(stepNodes);
            }

            // Deduplicate and preserve document order.
            currentNodes = DeduplicateInDocumentOrder(nextNodes);
        }

        return currentNodes;
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    private static IReadOnlyList<HtmlNode> EvaluateStep(LocationStep step, XPathEvaluationContext context)
    {
        var axisNodes = SelectAxis(step.Axis, context.ContextNode);
        var filtered = axisNodes.Where(n => MatchesNodeTest(step.NodeTest, n)).ToList();

        // Apply predicates left-to-right.
        foreach (var predicate in step.Predicates)
        {
            filtered = ApplyPredicate(predicate, filtered, context);
        }

        return filtered;
    }

    /// <summary>
    /// Evaluates a single attribute step (e.g., @id, @class) and returns the attribute value
    /// as a string. Returns null if the attribute doesn't exist or context is not an element.
    /// </summary>
    internal static string? EvaluateAttributeStep(LocationStep step, HtmlNode contextNode)
    {
        if (step.Axis != XPathAxis.Attribute)
        {
            return null;
        }

        if (contextNode is not HtmlElement element)
        {
            return null;
        }

        // For wildcard (@*), return null - not supported for string access
        if (step.NodeTest.Kind == NodeTestKind.Wildcard)
        {
            return null;
        }

        // For named attribute (@name), return the value if it exists
        if (step.NodeTest.Kind == NodeTestKind.Name && step.NodeTest.Name is not null)
        {
            return element.GetAttributeValue(step.NodeTest.Name);
        }

        return null;
    }

    private static IEnumerable<HtmlNode> SelectAxis(XPathAxis axis, HtmlNode contextNode)
    {
        return axis switch
        {
            XPathAxis.Child => contextNode.ChildNodes,
            XPathAxis.Self => [contextNode],
            XPathAxis.Parent => contextNode.ParentNode is not null ? [contextNode.ParentNode] : [],
            XPathAxis.Descendant => contextNode.Descendants(),
            XPathAxis.DescendantOrSelf => Prepend(contextNode, contextNode.Descendants()),
            XPathAxis.Ancestor => contextNode.Ancestors(),
            XPathAxis.AncestorOrSelf => Prepend(contextNode, contextNode.Ancestors()),
            XPathAxis.FollowingSibling => FollowingSiblings(contextNode),
            XPathAxis.PrecedingSibling => PrecedingSiblings(contextNode),
            XPathAxis.Following => Following(contextNode),
            XPathAxis.Preceding => Preceding(contextNode),
            // HtmlAttribute is not an HtmlNode subclass; the attribute axis returns no
            // nodes within this node-set model.  Attribute values are accessed via
            // EvaluateAttributeStep for direct attribute access in expressions.
            XPathAxis.Attribute or XPathAxis.Namespace or _ => [],
        };
    }

    private static bool MatchesNodeTest(NodeTest nodeTest, HtmlNode node)
    {
        return nodeTest.Kind switch
        {
            NodeTestKind.Wildcard => node is HtmlElement,
            NodeTestKind.Name => node is HtmlElement el
                && string.Equals(el.LocalName, nodeTest.Name, StringComparison.OrdinalIgnoreCase),
            NodeTestKind.Node => true,
            NodeTestKind.Text => node is HtmlTextNode,
            NodeTestKind.Comment => node is HtmlComment,
            NodeTestKind.ProcessingInstruction => false,
            _ => false,
        };
    }

    private static List<HtmlNode> ApplyPredicate(
        XPathExpression predicate,
        List<HtmlNode> nodes,
        XPathEvaluationContext parentContext
    )
    {
        var result = new List<HtmlNode>(nodes.Count);
        var size = nodes.Count;

        for (var i = 0; i < nodes.Count; i++)
        {
            var predicateContext = parentContext.WithNode(nodes[i], i + 1, size);
            var value = predicate.Evaluate(predicateContext);

            var matches = value switch
            {
                bool b => b,
                double d => d == i + 1,
                string s => s.Length > 0,
                IReadOnlyList<HtmlNode> ns => ns.Count > 0,
                _ => false,
            };

            if (matches)
            {
                result.Add(nodes[i]);
            }
        }

        return result;
    }

    private static IReadOnlyList<HtmlNode> DeduplicateInDocumentOrder(List<HtmlNode> nodes)
    {
        if (nodes.Count <= 1)
        {
            return nodes;
        }

        // Use identity equality; rely on the order already being roughly document order.
        var seen = new HashSet<HtmlNode>(ReferenceEqualityComparer.Instance);
        var result = new List<HtmlNode>(nodes.Count);

        foreach (var node in nodes)
        {
            if (seen.Add(node))
            {
                result.Add(node);
            }
        }

        return result;
    }

    private static IEnumerable<HtmlNode> Prepend(HtmlNode first, IEnumerable<HtmlNode> rest)
    {
        yield return first;
        foreach (var n in rest)
        {
            yield return n;
        }
    }

    private static IEnumerable<HtmlNode> FollowingSiblings(HtmlNode node)
    {
        var sibling = node.NextSibling;
        while (sibling is not null)
        {
            yield return sibling;
            sibling = sibling.NextSibling;
        }
    }

    private static IEnumerable<HtmlNode> PrecedingSiblings(HtmlNode node)
    {
        var sibling = node.PreviousSibling;
        while (sibling is not null)
        {
            yield return sibling;
            sibling = sibling.PreviousSibling;
        }
    }

    private static IEnumerable<HtmlNode> Following(HtmlNode node)
    {
        // All nodes that come after in document order, excluding descendants.
        var current = node;
        while (current is not null)
        {
            var next = current.NextSibling;
            while (next is not null)
            {
                foreach (var descendantOrSelf in Prepend(next, next.Descendants()))
                {
                    yield return descendantOrSelf;
                }

                next = next.NextSibling;
            }

            current = current.ParentNode;
        }
    }

    private static IEnumerable<HtmlNode> Preceding(HtmlNode node)
    {
        // All nodes that come before in document order, excluding ancestors.
        var current = node;
        while (current is not null)
        {
            var prev = current.PreviousSibling;
            while (prev is not null)
            {
                foreach (var descendantOrSelf in Prepend(prev, prev.Descendants()))
                {
                    yield return descendantOrSelf;
                }

                prev = prev.PreviousSibling;
            }

            current = current.ParentNode;
        }
    }

    // -------------------------------------------------------------------------
    // Diagnostics
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string ToString()
    {
        var separator = IsAbsolute ? "/" : string.Empty;
        return separator + string.Join("/", Steps.Select(s => s.ToString()));
    }
}
