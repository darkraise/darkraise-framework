using System.Collections.Immutable;
using Darkraise.Imaging.Documents.Commands;

namespace Darkraise.Imaging.Documents;

public static partial class TreeOps
{
    public static GroupLayer Insert(GroupLayer root, LayerNode node, LayerInsertion at)
    {
        if (at.Anchor == LayerId.Root)
            return root.WithChildren(
                at.Relation == InsertRelation.InsideBottom ? root.Children.Insert(0, node) : root.Children.Add(node)
            );
        var parent =
            FindParent(root, at.Anchor, out int idx)
            ?? throw new InvalidLayerOperationException(LayerOperationError.UnknownLayer, "anchor missing");
        if (at.Relation is InsertRelation.InsideTop or InsertRelation.InsideBottom)
        {
            if (parent.Children[idx] is not GroupLayer g)
                throw new InvalidLayerOperationException(LayerOperationError.UnknownLayer, "anchor not a group");
            var ng = g.WithChildren(
                at.Relation == InsertRelation.InsideBottom ? g.Children.Insert(0, node) : g.Children.Add(node)
            );
            return Replace(root, g.Id, ng);
        }
        int pos = at.Relation == InsertRelation.Above ? idx + 1 : idx;
        return Replace(root, parent.Id, parent.WithChildren(parent.Children.Insert(pos, node)));
    }

    // A layer that is cut to one that draws nothing draws nothing either.
    internal static bool IsCutToNothing(ImmutableArray<LayerNode> siblings, int index)
    {
        if (!siblings[index].ClipsToBelow)
            return false;
        while (index > 0)
        {
            LayerNode below = siblings[--index];
            if (!below.ClipsToBelow)
                return !below.IsVisible || below.Opacity <= 0f;
        }
        return false;
    }

    internal static LayerNode? Find(LayerNode node, LayerId id)
    {
        if (node.Id == id)
            return node;
        if (node is GroupLayer group)
            foreach (var child in group.Children)
                if (Find(child, id) is { } found)
                    return found;
        return null;
    }

    public static GroupLayer Replace(GroupLayer root, LayerId id, LayerNode replacement) =>
        (GroupLayer)ReplaceNode(root, id, replacement);

    private static LayerNode ReplaceNode(LayerNode node, LayerId id, LayerNode rep)
    {
        if (node.Id == id)
            return rep;
        if (node is not GroupLayer g)
            return node;
        var b = g.Children.ToBuilder();
        for (int i = 0; i < b.Count; i++)
            b[i] = ReplaceNode(b[i], id, rep);
        return g.WithChildren(b.ToImmutable());
    }

    public static GroupLayer Remove(GroupLayer root, LayerId id) => (GroupLayer)RemoveNode(root, id);

    private static LayerNode RemoveNode(LayerNode node, LayerId id)
    {
        if (node is not GroupLayer g)
            return node;
        var b = ImmutableArray.CreateBuilder<LayerNode>();
        foreach (var c in g.Children)
            if (c.Id != id)
                b.Add(RemoveNode(c, id));
        return g.WithChildren(b.ToImmutable());
    }

    public static GroupLayer? FindParent(GroupLayer root, LayerId id, out int index)
    {
        for (int i = 0; i < root.Children.Length; i++)
        {
            if (root.Children[i].Id == id)
            {
                index = i;
                return root;
            }
            if (root.Children[i] is GroupLayer g)
            {
                var p = FindParent(g, id, out index);
                if (p is not null)
                    return p;
            }
        }
        index = -1;
        return null;
    }
}
