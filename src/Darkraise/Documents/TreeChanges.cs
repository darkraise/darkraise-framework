using System.Xml.Linq;

namespace Darkraise.Documents;

/// <summary>
/// Changes many elements of a tree at once. An element that is removed or replaced alone is searched for among all children of its
/// parent, which takes quadratic time where one parent has many of them.
/// </summary>
internal static class TreeChanges
{
    /// <summary>Puts other nodes in the place of elements.</summary>
    /// <param name="changes">
    /// What comes in the place of each element: nothing where it goes, and nodes without a parent otherwise, among which may be
    /// elements that are changed too.
    /// </param>
    internal static void Apply(Dictionary<XElement, XNode[]> changes)
    {
        foreach (XElement parent in changes.Keys.Select(element => element.Parent).OfType<XElement>().Distinct().ToArray())
        {
            if (!changes.ContainsKey(parent))
                parent.ReplaceNodes(parent.Nodes().SelectMany(Settle).ToArray());
        }

        IEnumerable<XNode> Settle(XNode node) =>
            node is XElement element && changes.TryGetValue(element, out XNode[]? others) ? others.SelectMany(Settle) : [node];
    }
}
