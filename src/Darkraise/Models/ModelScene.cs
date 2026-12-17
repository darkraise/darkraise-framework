using System.Numerics;

namespace Darkraise.Models;

/// <summary>The scene of a model as it is drawn: each node reached from the roots once, with its world transform.</summary>
internal static class ModelScene
{
    /// <summary>
    /// The meshes the scene draws, each with its node and the node's world transform, depth first in node order. A model without
    /// scene roots draws every node without a parent. A node is visited once, so a cycle ends; an index out of range is
    /// skipped.
    /// </summary>
    public static IEnumerable<(int Node, ModelMesh Mesh, Matrix4x4 World)> Instances(
        Model model,
        CancellationToken cancellationToken = default
    )
    {
        IEnumerable<int> roots =
            model.SceneRoots.Count > 0
                ? model.SceneRoots
                : Enumerable.Range(0, model.Nodes.Count).Where(node => model.Nodes[node].Parent < 0);
        var visited = new bool[model.Nodes.Count];
        var pending = new Stack<(int Node, Matrix4x4 Parent)>();
        foreach (int root in roots.Reverse())
            pending.Push((root, Matrix4x4.Identity));
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (int index, Matrix4x4 parent) = pending.Pop();
            if ((uint)index >= (uint)visited.Length || visited[index])
                continue;
            visited[index] = true;
            ModelNode node = model.Nodes[index];
            Matrix4x4 world = node.LocalTransform * parent;
            if (node.Mesh is int mesh && (uint)mesh < (uint)model.Meshes.Count)
                yield return (index, model.Meshes[mesh], world);
            for (int child = node.Children.Count - 1; child >= 0; child--)
                pending.Push((node.Children[child], world));
        }
    }
}
