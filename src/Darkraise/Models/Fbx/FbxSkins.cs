using System.Numerics;

namespace Darkraise.Models.Fbx;

/// <summary>
/// The skin of one FBX geometry: its <c>Skin</c> deformer's clusters, each a joint whose inverse bind matrix is the
/// cluster's <c>Transform</c>, and each control point's joint weights. The file stores <c>Transform</c> in the bone's
/// space, the bone's bind matrix inverted times the mesh's (<c>TransformLink</c> is the bone's), although the FBX SDK
/// presents it in global space; Blender's exporter and importer read it so. A control point no cluster weighs follows the mesh's own node, which is added as a
/// joint with an identity inverse bind matrix.
/// </summary>
internal sealed class FbxSkin
{
    // The influences of all control points one after another; those of a point end where the next one's start.
    private readonly (ushort Joint, float Weight)[] _influences;
    private readonly int[] _starts;

    private FbxSkin(string? name, List<int> joints, List<Matrix4x4> inverseBinds, (ushort, float)[] influences, int[] starts)
    {
        Name = name;
        Joints = joints;
        InverseBinds = inverseBinds;
        _influences = influences;
        _starts = starts;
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
    /// <param name="cancellationToken">Stops the read.</param>
    public static FbxSkin? Read(
        FbxDocument document,
        FbxObject geometry,
        Dictionary<long, int> nodeOf,
        int meshNode,
        ModelBudget budget,
        CancellationToken cancellationToken
    )
    {
        FbxObject? skin = document
            .ChildrenOf(geometry.Id)
            .Select(link => link.Child)
            .FirstOrDefault(child => child.Type == "Deformer" && child.Subclass == "Skin");
        if (skin is null)
            return null;

        int controlPoints = (geometry.Node.ChildDoubles("Vertices")?.Length ?? 0) / 3;
        budget.BufferBytes((controlPoints + 1L) * sizeof(int));
        var starts = new int[controlPoints + 1];
        // One that is linked more than once weighs once.
        var seen = new HashSet<long>();
        var clusters = new List<FbxNode>();
        var joints = new List<int>();
        var inverseBinds = new List<Matrix4x4>();
        foreach (
            FbxObject cluster in document
                .ChildrenOf(skin.Id)
                .Select(link => link.Child)
                .Where(child => child.Type == "Deformer" && child.Subclass == "Cluster")
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!seen.Add(cluster.Id))
                continue;
            FbxObject? bone = document
                .ChildrenOf(cluster.Id)
                .Select(link => link.Child)
                .FirstOrDefault(child => child.Type == "Model");
            if (bone is null || !nodeOf.TryGetValue(bone.Id, out int node))
                continue;
            ModelBudget.Check(joints.Count + 1L, ushort.MaxValue, "joints in one skin");
            joints.Add(node);
            inverseBinds.Add(Matrix(cluster.Node.ChildDoubles("Transform")));
            clusters.Add(cluster.Node);
            foreach ((int point, _) in Weights(cluster.Node, controlPoints))
                starts[point + 1] = checked(starts[point + 1] + 1);
        }

        if (joints.Count == 0)
            return null;
        bool weightless = starts.AsSpan(1).Contains(0);
        long total = 0;
        for (int point = 1; point <= controlPoints; point++)
        {
            total += starts[point];
            ModelBudget.Check(total, Array.MaxLength, "weights in one skin");
            starts[point] = (int)total;
        }

        budget.BufferBytes((total * 8) + (controlPoints * (long)sizeof(int)));
        var influences = new (ushort Joint, float Weight)[total];
        int[] next = starts[..controlPoints];
        for (int joint = 0; joint < clusters.Count; joint++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach ((int point, float weight) in Weights(clusters[joint], controlPoints))
                influences[next[point]++] = ((ushort)joint, weight);
        }

        if (weightless)
        {
            ModelBudget.Check(joints.Count + 1L, ushort.MaxValue, "joints in one skin");
            joints.Add(meshNode);
            inverseBinds.Add(Matrix4x4.Identity);
        }

        return new FbxSkin(skin.Name.Length > 0 ? skin.Name : null, joints, inverseBinds, influences, starts);
    }

    private static IEnumerable<(int Point, float Weight)> Weights(FbxNode cluster, int controlPoints)
    {
        int[] indexes = cluster.ChildInts("Indexes") ?? [];
        double[] weights = cluster.ChildDoubles("Weights") ?? [];
        for (int i = 0; i < Math.Min(indexes.Length, weights.Length); i++)
        {
            float weight = (float)weights[i];
            if ((uint)indexes[i] < (uint)controlPoints && weight > 0)
                yield return (indexes[i], weight);
        }
    }

    /// <summary>The strongest four influences of <paramref name="controlPoint"/>, their weights summing to 1.</summary>
    public JointInfluences InfluencesOf(int controlPoint)
    {
        ReadOnlySpan<(ushort Joint, float Weight)> list =
            (uint)controlPoint < (uint)(_starts.Length - 1)
                ? _influences.AsSpan(_starts[controlPoint].._starts[controlPoint + 1])
                : default;
        if (list.IsEmpty)
            return new JointInfluences((ushort)(Joints.Count - 1), 0, 0, 0, Vector4.UnitX);
        if (list.Length > 4)
        {
            Reduced = true;
            list = list.ToArray().OrderByDescending(influence => influence.Weight).Take(4).ToArray();
        }

        double sum = 0;
        foreach ((_, float each) in list)
            sum += each;
        var total = (float)sum;
        Span<ushort> joint = stackalloc ushort[4];
        Span<float> weight = stackalloc float[4];
        for (int i = 0; i < list.Length; i++)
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
