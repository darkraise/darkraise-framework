using System.Numerics;

namespace Darkraise.Models.Fbx;

/// <summary>
/// The skin of one FBX geometry: its <c>Skin</c> deformer's clusters, each a joint whose inverse bind matrix is the
/// cluster's <c>Transform · TransformLink⁻¹</c> (the mesh's bind matrix, then into the bone's space at bind), and each
/// control point's joint weights. A control point no cluster weighs follows the mesh's own node, which is added as a
/// joint with an identity inverse bind matrix.
/// </summary>
internal sealed class FbxSkin
{
    private readonly List<(ushort Joint, float Weight)>[] _influences;

    private FbxSkin(string? name, List<int> joints, List<Matrix4x4> inverseBinds, List<(ushort, float)>[] influences)
    {
        Name = name;
        Joints = joints;
        InverseBinds = inverseBinds;
        _influences = influences;
    }

    public string? Name { get; }

    public List<int> Joints { get; }

    public List<Matrix4x4> InverseBinds { get; }

    /// <summary>Whether some control point had more than four weights and was reduced to its strongest four.</summary>
    public bool Reduced { get; private set; }

    /// <summary>
    /// Reads the skin deforming <paramref name="geometry"/>, or null when none does or no cluster names a bone.
    /// </summary>
    /// <param name="document">The file's objects.</param>
    /// <param name="geometry">The geometry.</param>
    /// <param name="nodeOf">The node index of each model object.</param>
    /// <param name="meshNode">The node placing the geometry, which weightless control points follow.</param>
    /// <param name="budget">Charged for the weights.</param>
    public static FbxSkin? Read(
        FbxDocument document,
        FbxObject geometry,
        Dictionary<long, int> nodeOf,
        int meshNode,
        ModelBudget budget
    )
    {
        FbxObject? skin = document
            .ChildrenOf(geometry.Id)
            .Select(link => link.Child)
            .FirstOrDefault(child => child.Type == "Deformer" && child.Subclass == "Skin");
        if (skin is null)
            return null;

        int controlPoints = (geometry.Node.ChildDoubles("Vertices")?.Length ?? 0) / 3;
        var influences = new List<(ushort, float)>[controlPoints];
        var joints = new List<int>();
        var inverseBinds = new List<Matrix4x4>();
        foreach (
            FbxObject cluster in document
                .ChildrenOf(skin.Id)
                .Select(link => link.Child)
                .Where(child => child.Type == "Deformer" && child.Subclass == "Cluster")
        )
        {
            FbxObject? bone = document
                .ChildrenOf(cluster.Id)
                .Select(link => link.Child)
                .FirstOrDefault(child => child.Type == "Model");
            if (bone is null || !nodeOf.TryGetValue(bone.Id, out int node))
                continue;
            ModelBudget.Check(joints.Count + 1L, ushort.MaxValue, "joints in one skin");
            var joint = (ushort)joints.Count;
            joints.Add(node);
            Matrix4x4 transform = Matrix(cluster.Node.ChildDoubles("Transform"));
            Matrix4x4 link = Matrix(cluster.Node.ChildDoubles("TransformLink"));
            inverseBinds.Add(Matrix4x4.Invert(link, out Matrix4x4 inverse) ? transform * inverse : Matrix4x4.Identity);

            int[] indexes = cluster.Node.ChildInts("Indexes") ?? [];
            double[] weights = cluster.Node.ChildDoubles("Weights") ?? [];
            for (int i = 0; i < Math.Min(indexes.Length, weights.Length); i++)
            {
                int point = indexes[i];
                float weight = (float)weights[i];
                if ((uint)point >= (uint)controlPoints || !(weight > 0))
                    continue;
                budget.BufferBytes(8);
                (influences[point] ??= []).Add((joint, weight));
            }
        }

        if (joints.Count == 0)
            return null;
        if (influences.Any(list => list is null))
        {
            ModelBudget.Check(joints.Count + 1L, ushort.MaxValue, "joints in one skin");
            joints.Add(meshNode);
            inverseBinds.Add(Matrix4x4.Identity);
        }

        return new FbxSkin(skin.Name.Length > 0 ? skin.Name : null, joints, inverseBinds, influences);
    }

    /// <summary>The strongest four influences of <paramref name="controlPoint"/>, their weights summing to 1.</summary>
    public JointInfluences InfluencesOf(int controlPoint)
    {
        List<(ushort Joint, float Weight)>? list =
            (uint)controlPoint < (uint)_influences.Length ? _influences[controlPoint] : null;
        if (list is null || list.Count == 0)
            return new JointInfluences((ushort)(Joints.Count - 1), 0, 0, 0, Vector4.UnitX);
        if (list.Count > 4)
        {
            Reduced = true;
            list = [.. list.OrderByDescending(influence => influence.Weight).Take(4)];
        }

        float total = list.Sum(influence => influence.Weight);
        Span<ushort> joint = stackalloc ushort[4];
        Span<float> weight = stackalloc float[4];
        for (int i = 0; i < list.Count; i++)
        {
            joint[i] = list[i].Joint;
            weight[i] = list[i].Weight / total;
        }

        return new JointInfluences(
            joint[0],
            joint[1],
            joint[2],
            joint[3],
            new Vector4(weight[0], weight[1], weight[2], weight[3])
        );
    }

    // FBX stores a matrix as sixteen numbers, column by column for column vectors: the same order as a row-vector matrix.
    private static Matrix4x4 Matrix(double[]? values)
    {
        if (values is not { Length: 16 })
            return Matrix4x4.Identity;
        float[] m = [.. values.Select(value => (float)value)];
        return new Matrix4x4(
            m[0],
            m[1],
            m[2],
            m[3],
            m[4],
            m[5],
            m[6],
            m[7],
            m[8],
            m[9],
            m[10],
            m[11],
            m[12],
            m[13],
            m[14],
            m[15]
        );
    }
}
