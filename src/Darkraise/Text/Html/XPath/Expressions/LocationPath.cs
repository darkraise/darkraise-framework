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

    private readonly List<LocationStep> _evaluationSteps = JoinDescendantSteps(steps);

    /// <summary>
    /// Gets the number of steps evaluated: <see cref="Steps"/> with each <c>descendant-or-self::node()</c> step that
    /// has no predicate and is followed by a <c>child</c> step with only position-free predicates joined with that
    /// step into one <c>descendant</c> step.
    /// </summary>
    internal int EvaluationStepCount => _evaluationSteps.Count;

    // -------------------------------------------------------------------------
    // Evaluation
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    /// <returns>
    /// An <see cref="IReadOnlyList{T}"/> of <see cref="HtmlNode"/> representing
    /// the node-set produced by evaluating each step in sequence; an attribute step
    /// (e.g., <c>@id</c>) contributes <see cref="HtmlAttribute"/> nodes.
    /// </returns>
    internal override object Evaluate(XPathEvaluationContext context)
    {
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
                // Detached element: walk up to the root of its subtree (from an attribute, its element's).
                startNode = context.ContextNode is HtmlAttribute { OwnerElement: { } owner } ? owner : context.ContextNode;
                while (startNode.ParentNode is not null)
                    startNode = startNode.ParentNode;
            }
        }
        else
        {
            startNode = context.ContextNode;
        }

        List<HtmlNode> currentNodes = [startNode];

        foreach (var step in _evaluationSteps)
        {
            if (currentNodes.Count == 1)
            {
                currentNodes = EvaluateStep(step, context.WithNode(currentNodes[0], 1, 1));
                continue;
            }

            var nextNodes = new List<HtmlNode>();

            for (var i = 0; i < currentNodes.Count; i++)
            {
                var stepContext = context.WithNode(currentNodes[i], i + 1, currentNodes.Count);
                nextNodes.AddRange(EvaluateStep(step, stepContext));
            }

            currentNodes = context.Order.Sort(nextNodes);
        }

        return currentNodes;
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    private static List<LocationStep> JoinDescendantSteps(IReadOnlyList<LocationStep> steps)
    {
        var joined = new List<LocationStep>(steps.Count);
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (
                i + 1 < steps.Count
                && step is { Axis: XPathAxis.DescendantOrSelf, NodeTest.Kind: NodeTestKind.Node, Predicates.Count: 0 }
                && steps[i + 1] is { Axis: XPathAxis.Child } child
                && child.Predicates.All(IsPositionFree)
            )
            {
                joined.Add(new LocationStep(XPathAxis.Descendant, child.NodeTest, child.Predicates));
                i++;
                continue;
            }

            joined.Add(step);
        }

        return joined;
    }

    // A predicate is position-free when it is statically a boolean or a node-set, so it never compares with the
    // position, and reads neither position() nor last(): its result is then the same along the child and the
    // descendant axis.
    private static bool IsPositionFree(XPathExpression predicate) =>
        predicate switch
        {
            BinaryExpression binary => binary.Operator
                is BinaryOperator.Equal
                    or BinaryOperator.NotEqual
                    or BinaryOperator.LessThan
                    or BinaryOperator.LessThanOrEqual
                    or BinaryOperator.GreaterThan
                    or BinaryOperator.GreaterThanOrEqual
                    or BinaryOperator.And
                    or BinaryOperator.Or,
            FunctionCallExpression function => function.FunctionName
                is "not"
                    or "boolean"
                    or "true"
                    or "false"
                    or "contains"
                    or "starts-with",
            LocationPath or UnionExpression => true,
            _ => false,
        } && !ReadsPosition(predicate);

    private static bool ReadsPosition(XPathExpression expression) =>
        expression switch
        {
            FunctionCallExpression function => function.FunctionName is "position" or "last"
                || function.Arguments.Any(ReadsPosition),
            BinaryExpression binary => ReadsPosition(binary.Left) || ReadsPosition(binary.Right),
            UnionExpression union => ReadsPosition(union.Left) || ReadsPosition(union.Right),
            UnaryExpression unary => ReadsPosition(unary.Operand),
            LocationPath path => path.Steps.Any(step => step.Predicates.Any(ReadsPosition)),
            PathExpression path => ReadsPosition(path.FilterExpression) || path.Predicates.Any(ReadsPosition),
            _ => false,
        };

    private static List<HtmlNode> EvaluateStep(LocationStep step, XPathEvaluationContext context)
    {
        var axisNodes = SelectAxis(step.Axis, context.ContextNode);
        var filtered = axisNodes.Where(n => MatchesNodeTest(step.Axis, step.NodeTest, n)).ToList();

        // Apply predicates left-to-right, counting positions along the axis (nearest first on a reverse axis).
        foreach (var predicate in step.Predicates)
        {
            filtered = ApplyPredicate(predicate, filtered, context);
        }

        if (IsReverseAxis(step.Axis))
        {
            filtered.Reverse();
        }

        return filtered;
    }

    private static bool IsReverseAxis(XPathAxis axis) =>
        axis is XPathAxis.Ancestor or XPathAxis.AncestorOrSelf or XPathAxis.Preceding or XPathAxis.PrecedingSibling;

    private static IEnumerable<HtmlNode> SelectAxis(XPathAxis axis, HtmlNode contextNode)
    {
        if (contextNode is HtmlAttribute attribute)
        {
            return SelectAxisFromAttribute(axis, attribute);
        }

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
            // An element's attributes, in the order Attributes enumerates them; no other node has any.
            XPathAxis.Attribute => contextNode is HtmlElement element ? element.Attributes : [],
            XPathAxis.Namespace or _ => [],
        };
    }

    private static IEnumerable<HtmlNode> SelectAxisFromAttribute(XPathAxis axis, HtmlAttribute attribute)
    {
        var owner = attribute.OwnerElement;
        if (owner is null)
        {
            return axis is XPathAxis.Self or XPathAxis.DescendantOrSelf or XPathAxis.AncestorOrSelf ? [attribute] : [];
        }

        return axis switch
        {
            XPathAxis.Self or XPathAxis.DescendantOrSelf => [attribute],
            XPathAxis.Parent => [owner],
            XPathAxis.Ancestor => Prepend(owner, owner.Ancestors()),
            XPathAxis.AncestorOrSelf => Prepend(attribute, Prepend(owner, owner.Ancestors())),
            XPathAxis.Following => owner.Descendants().Concat(Following(owner)),
            XPathAxis.Preceding => Preceding(owner),
            _ => [],
        };
    }

    private static bool MatchesNodeTest(XPathAxis axis, NodeTest nodeTest, HtmlNode node)
    {
        if (axis == XPathAxis.Attribute)
        {
            return nodeTest.Kind switch
            {
                NodeTestKind.Wildcard or NodeTestKind.Node => node is HtmlAttribute,
                NodeTestKind.Name => node is HtmlAttribute attribute
                    && string.Equals(attribute.Name, nodeTest.Name, StringComparison.OrdinalIgnoreCase),
                _ => false,
            };
        }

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
        // All nodes that come before in document order, excluding ancestors, nearest first: each previous
        // sibling's subtree in reverse document order, then the same from the parent.
        var current = node;
        while (current is not null)
        {
            var prev = current.PreviousSibling;
            while (prev is not null)
            {
                foreach (var descendantOrSelf in ReverseSubtree(prev))
                {
                    yield return descendantOrSelf;
                }

                prev = prev.PreviousSibling;
            }

            current = current.ParentNode;
        }
    }

    private static Stack<HtmlNode> ReverseSubtree(HtmlNode root)
    {
        // Reverse pre-order: last descendant first, the root last.
        var stack = new Stack<HtmlNode>();
        stack.Push(root);
        var output = new Stack<HtmlNode>();
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            output.Push(current);
            for (var child = current.LastChild; child is not null; child = child.PreviousSibling)
            {
                stack.Push(child);
            }
        }

        return output;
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
