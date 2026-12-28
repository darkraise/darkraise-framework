using System.Numerics;

namespace Darkraise.Models.Fbx;

/// <summary>
/// The blend shapes of one FBX geometry: each <c>BlendShapeChannel</c> of its <c>BlendShape</c> deformers is one morph
/// target, named after the channel, whose rest weight is the channel's <c>DeformPercent</c> over 100 and whose deltas
/// are its <c>Shape</c>'s, given for the control points the shape lists. A channel with in-between shapes keeps its
/// last, the one reached at full weight; one without a shape is left out.
/// </summary>
internal sealed class FbxMorphs
{
    private readonly List<Shape> _shapes = [];
    private readonly int _controlPoints;

    private FbxMorphs(int controlPoints) => _controlPoints = controlPoints;

    /// <summary>The targets' names, one per target.</summary>
    public List<string> Names { get; } = [];

    /// <summary>The targets' rest weights, one per target.</summary>
    public List<float> Weights { get; } = [];

    /// <summary>The id of each target's channel object, which animation curves of <c>DeformPercent</c> connect to.</summary>
    public List<long> Channels { get; } = [];

    /// <summary>Reads the blend shapes deforming <paramref name="geometry"/>, or null when it has none.</summary>
    /// <param name="document">The file's objects.</param>
    /// <param name="geometry">The geometry.</param>
    /// <param name="budget">Charged for the deltas.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public static FbxMorphs? Read(
        FbxDocument document,
        FbxObject geometry,
        ModelBudget budget,
        CancellationToken cancellationToken
    )
    {
        var seen = new HashSet<long>();
        var morphs = new FbxMorphs((geometry.Node.ChildDoubles("Vertices")?.Length ?? 0) / 3);
        foreach (
            FbxObject blendShape in document
                .ChildrenOf(geometry.Id)
                .Select(link => link.Child)
                .Where(child => child.Type == "Deformer" && child.Subclass == "BlendShape")
        )
        {
            foreach (
                FbxObject channel in document
                    .ChildrenOf(blendShape.Id)
                    .Select(link => link.Child)
                    .Where(child => child.Type == "Deformer" && child.Subclass == "BlendShapeChannel")
            )
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (seen.Contains(channel.Id))
                    continue;
                FbxObject? shape = document
                    .ChildrenOf(channel.Id)
                    .Select(link => link.Child)
                    .LastOrDefault(child => child.Type == "Geometry" && child.Subclass == "Shape");
                if (shape is null)
                    continue;
                seen.Add(channel.Id);
                double percent = channel.Properties.OwnNumber("DeformPercent") ?? ChildNumber(channel.Node, "DeformPercent");
                morphs._shapes.Add(Shape.Read(shape.Node, morphs._controlPoints, budget));
                morphs.Names.Add(PlainName(channel.Name.Length > 0 ? channel.Name : shape.Name));
                morphs.Weights.Add((float)(percent / 100));
                morphs.Channels.Add(channel.Id);
            }
        }

        return morphs._shapes.Count == 0 ? null : morphs;
    }

    /// <summary>
    /// The targets of each primitive, each control point's delta given to every vertex made from it. A target that moves
    /// none of a primitive's vertices has no deltas there.
    /// </summary>
    /// <param name="primitives">For each vertex of each primitive, the control point it came from.</param>
    /// <param name="budget">Charged for the targets and their deltas.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public MorphTarget[][] TargetsOf(IReadOnlyList<int[]> primitives, ModelBudget budget, CancellationToken cancellationToken)
    {
        budget.BufferBytes((long)primitives.Count * _shapes.Count * 64);
        MorphTarget[][] targets = [.. primitives.Select(_ => new MorphTarget[_shapes.Count])];
        var slots = new int[_controlPoints];
        Array.Fill(slots, -1);
        for (int t = 0; t < _shapes.Count; t++)
        {
            Shape shape = _shapes[t];
            for (int i = 0; i < shape.Indexes.Length; i++)
                slots[shape.Indexes[i]] = i;
            for (int p = 0; p < primitives.Count; p++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                targets[p][t] = new MorphTarget
                {
                    PositionDeltas = Expand(shape.Positions, slots, primitives[p], budget),
                    NormalDeltas = shape.Normals is null ? default : Expand(shape.Normals, slots, primitives[p], budget),
                };
            }

            foreach (int point in shape.Indexes)
                slots[point] = -1;
        }

        return targets;
    }

    private static ReadOnlyMemory<Vector3> Expand(Vector3[] deltas, int[] slots, int[] controlPoints, ModelBudget budget)
    {
        Vector3[]? result = null;
        for (int v = 0; v < controlPoints.Length; v++)
        {
            int point = controlPoints[v];
            if ((uint)point >= (uint)slots.Length || slots[point] < 0 || deltas[slots[point]] == default)
                continue;
            if (result is null)
            {
                budget.BufferBytes(controlPoints.Length * 12L);
                result = new Vector3[controlPoints.Length];
            }

            result[v] = deltas[slots[point]];
        }

        return result;
    }

    // An ASCII-style name carries its class before "::", as in "SubDeformer::Smile"; a namespace is written the same way.
    private static string PlainName(string name)
    {
        int separator = name.LastIndexOf("::", StringComparison.Ordinal);
        return separator < 0 ? name : name[(separator + 2)..];
    }

    private static double ChildNumber(FbxNode node, string name) =>
        node.Child(name) is { Properties.Length: > 0 } child && child.Properties[0] is double or float or long or int
            ? child.Number(0)
            : 0;

    /// <summary>One shape: the control points it moves, and what it adds to each one's position and normal.</summary>
    private sealed record Shape(int[] Indexes, Vector3[] Positions, Vector3[]? Normals)
    {
        public static Shape Read(FbxNode node, int controlPoints, ModelBudget budget)
        {
            int[] indexes = node.ChildInts("Indexes") ?? [];
            double[] vertices = node.ChildDoubles("Vertices") ?? [];
            double[] normals = node.ChildDoubles("Normals") ?? [];
            int count = Math.Min(indexes.Length, vertices.Length / 3);
            budget.BufferBytes(count * 28L);
            var kept = new List<int>(count);
            var positions = new List<Vector3>(count);
            var normalDeltas = new List<Vector3>(count);
            bool hasNormals = normals.Length >= count * 3;
            bool anyNormal = false;
            for (int i = 0; i < count; i++)
            {
                if ((uint)indexes[i] >= (uint)controlPoints)
                    continue;
                kept.Add(indexes[i]);
                positions.Add(Vector(vertices, i));
                Vector3 normal = hasNormals ? Vector(normals, i) : default;
                normalDeltas.Add(normal);
                anyNormal |= normal != default;
            }

            return new Shape([.. kept], [.. positions], anyNormal ? [.. normalDeltas] : null);
        }

        private static Vector3 Vector(double[] values, int index) =>
            new((float)values[3 * index], (float)values[3 * index + 1], (float)values[3 * index + 2]);
    }
}
