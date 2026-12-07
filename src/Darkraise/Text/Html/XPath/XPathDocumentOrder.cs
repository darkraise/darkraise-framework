using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.XPath;

/// <summary>
/// Puts node-sets of one XPath evaluation in document order: start-tag order, an element's attributes after it (in
/// the order <see cref="HtmlElement.Attributes"/> enumerates them) and before its first child, and the nodes of a
/// tree first met later after every node of the trees met before it.
/// </summary>
/// <remarks>
/// A tree is numbered once, by one pre-order pass from its root, the first time <see cref="Sort"/> meets one of its
/// nodes; the numbers live in this instance only, so one instance serves one evaluation.
/// </remarks>
internal sealed class XPathDocumentOrder
{
    private readonly Dictionary<HtmlNode, int> _numbers = new(ReferenceEqualityComparer.Instance);
    private int _next;

    /// <summary>Returns <paramref name="nodes"/> once each in document order.</summary>
    internal List<HtmlNode> Sort(List<HtmlNode> nodes)
    {
        if (nodes.Count <= 1)
        {
            return nodes;
        }

        var inOrder = true;
        var previous = NumberOf(nodes[0]);
        for (var i = 1; i < nodes.Count; i++)
        {
            var current = NumberOf(nodes[i]);
            if (current <= previous)
            {
                inOrder = false;
            }

            previous = current;
        }

        if (inOrder)
        {
            return nodes;
        }

        var seen = new HashSet<HtmlNode>(ReferenceEqualityComparer.Instance);
        var result = new List<HtmlNode>(nodes.Count);
        foreach (var node in nodes)
        {
            if (seen.Add(node))
            {
                result.Add(node);
            }
        }

        result.Sort((x, y) => _numbers[x].CompareTo(_numbers[y]));
        return result;
    }

    private int NumberOf(HtmlNode node)
    {
        if (!_numbers.TryGetValue(node, out var number))
        {
            NumberTree(node);
            number = _numbers[node];
        }

        return number;
    }

    private void NumberTree(HtmlNode node)
    {
        HtmlNode root = node is HtmlAttribute { OwnerElement: { } owner } ? owner : node;
        while (root.ParentNode is not null)
        {
            root = root.ParentNode;
        }

        var stack = new Stack<HtmlNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            _numbers[current] = _next++;

            if (current is HtmlElement element)
            {
                foreach (var attribute in element.Attributes)
                {
                    _numbers[attribute] = _next++;
                }
            }

            for (var child = current.LastChild; child is not null; child = child.PreviousSibling)
            {
                stack.Push(child);
            }
        }
    }
}
