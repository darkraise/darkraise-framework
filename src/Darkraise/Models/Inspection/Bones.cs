using Darkraise.Models.Editing;

namespace Darkraise.Models.Inspection;

/// <summary>Which bone holds what.</summary>
internal static class Bones
{
    /// <summary>The name of the bone that holds a point most, or null when no bone does.</summary>
    public static string? Of(Model model, int node, MeshPrimitive primitive, int vertex)
    {
        int joint = StrongestOf(model, node, primitive, vertex);
        return joint < 0 ? null : Numbers.NameOf(model, joint);
    }

    /// <summary>The node of the bone that holds a point most, or -1.</summary>
    public static int StrongestOf(Model model, int node, MeshPrimitive primitive, int vertex)
    {
        int skin = EditTools.ValidSkin(model, model.Nodes[node]);
        if (skin < 0 || vertex >= primitive.Influences.Length)
            return -1;
        JointInfluences at = primitive.Influences.Span[vertex];
        (int joint, float weight) = (at.Joint0, at.Weights.X);
        if (at.Weights.Y > weight)
            (joint, weight) = (at.Joint1, at.Weights.Y);
        if (at.Weights.Z > weight)
            (joint, weight) = (at.Joint2, at.Weights.Z);
        if (at.Weights.W > weight)
            (joint, weight) = (at.Joint3, at.Weights.W);
        return weight > 0 && joint < model.Skins[skin].Joints.Count ? model.Skins[skin].Joints[joint] : -1;
    }

    /// <summary>Whether a node is another one or stands below it.</summary>
    public static bool IsUnder(Model model, int node, int above)
    {
        // At most one step for each node, so a circle of parents ends.
        for (int step = 0; step <= model.Nodes.Count && (uint)node < (uint)model.Nodes.Count; step++)
        {
            if (node == above)
                return true;
            node = model.Nodes[node].Parent;
        }

        return false;
    }

    /// <summary>The first node of a name, or -1.</summary>
    public static int Find(Model model, string name)
    {
        for (int node = 0; node < model.Nodes.Count; node++)
        {
            if (string.Equals(model.Nodes[node].Name, name, StringComparison.Ordinal))
                return node;
        }

        return -1;
    }

    /// <summary>The nodes of a list that have no other node of the list above them, in the order of the list.</summary>
    public static List<int> Topmost(Model model, List<int> nodes) =>
        [.. nodes.Where(node => !nodes.Any(other => other != node && IsUnder(model, node, other))).Distinct()];
}
