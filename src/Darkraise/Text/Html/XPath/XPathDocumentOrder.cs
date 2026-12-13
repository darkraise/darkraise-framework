using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.XPath;

/// <summary>
/// Puts node-sets of one XPath evaluation in document order: start-tag order, an element's attributes after it (in
/// the order <see cref="HtmlElement.Attributes"/> enumerates them) and before its first child, and the nodes of a
/// tree first met later after every node of the trees met before it.
/// </summary>
/// <remarks>
/// The first time <see cref="Sort"/> meets a tree, it numbers only the subtree under the lowest common ancestor of
/// that call's nodes of the tree; when a later call meets a node of the tree outside that subtree, it numbers the
/// whole tree from its root, so each tree is numbered at most twice. A number is the pair (the tree's first-met
/// index, the node's position in the tree's current numbering). The numbers live in this instance only, so one
/// instance serves one evaluation.
/// </remarks>
internal sealed class XPathDocumentOrder
{
    private readonly Dictionary<HtmlNode, long> _numbers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<HtmlNode, int> _trees = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets how many nodes and attributes have been numbered, a node numbered again counted again.</summary>
    internal int NumberedNodes { get; private set; }

    /// <summary>Gets how many parent links have been followed to find lowest common ancestors.</summary>
    internal int AncestorSteps { get; private set; }

    /// <summary>Returns <paramref name="nodes"/> once each in document order.</summary>
    internal List<HtmlNode> Sort(List<HtmlNode> nodes)
    {
        if (nodes.Count <= 1)
        {
            return nodes;
        }

        List<HtmlNode>? unnumbered = null;
        foreach (var node in nodes)
        {
            if (!_numbers.ContainsKey(node))
            {
                (unnumbered ??= []).Add(node);
            }
        }

        if (unnumbered is not null)
        {
            Number(unnumbered);
        }

        var inOrder = true;
        var previous = _numbers[nodes[0]];
        for (var i = 1; i < nodes.Count; i++)
        {
            var current = _numbers[nodes[i]];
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

    private void Number(List<HtmlNode> unnumbered)
    {
        // Each node on a tree's first path (start node to root) maps to its own depth; a node on a later path maps to
        // the depth where that path joins the first one, so the common ancestor is the first path's shallowest join.
        var visited = new Dictionary<HtmlNode, (TreeWalk Walk, int Depth)>(ReferenceEqualityComparer.Instance);
        var walks = new List<TreeWalk>();

        foreach (var node in unnumbered)
        {
            HtmlNode current = node is HtmlAttribute { OwnerElement: { } owner } ? owner : node;
            var path = new List<HtmlNode>();
            while (!visited.ContainsKey(current))
            {
                path.Add(current);
                if (current.ParentNode is not { } parent)
                {
                    break;
                }

                AncestorSteps++;
                current = parent;
            }

            if (visited.TryGetValue(current, out var join))
            {
                foreach (var step in path)
                {
                    visited[step] = join;
                }

                join.Walk.CommonDepth = Math.Min(join.Walk.CommonDepth, join.Depth);
                continue;
            }

            var walk = new TreeWalk(path);
            walks.Add(walk);
            for (var i = 0; i < path.Count; i++)
            {
                visited[path[i]] = (walk, path.Count - 1 - i);
            }
        }

        foreach (var walk in walks)
        {
            var root = walk.Path[^1];
            if (_trees.TryGetValue(root, out var tree))
            {
                NumberSubtree(root, tree);
            }
            else
            {
                tree = _trees.Count;
                _trees.Add(root, tree);
                NumberSubtree(walk.Path[walk.Path.Count - 1 - walk.CommonDepth], tree);
            }
        }
    }

    private void NumberSubtree(HtmlNode top, int tree)
    {
        var number = (long)tree << 32;
        var stack = new Stack<HtmlNode>();
        stack.Push(top);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            _numbers[current] = number++;
            NumberedNodes++;

            if (current is HtmlElement element)
            {
                foreach (var attribute in element.Attributes)
                {
                    _numbers[attribute] = number++;
                    NumberedNodes++;
                }
            }

            for (var child = current.LastChild; child is not null; child = child.PreviousSibling)
            {
                stack.Push(child);
            }
        }
    }

    private sealed class TreeWalk(List<HtmlNode> path)
    {
        internal List<HtmlNode> Path { get; } = path;

        internal int CommonDepth { get; set; } = path.Count - 1;
    }
}
