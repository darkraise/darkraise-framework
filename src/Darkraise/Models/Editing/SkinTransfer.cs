using System.Numerics;

namespace Darkraise.Models.Editing;

/// <summary>How <see cref="SkinTransfer.Transfer"/> binds a model to another's skeleton.</summary>
public sealed record SkinTransferOptions
{
    /// <summary>
    /// The farthest a vertex may be from the source's surface to take its weights there. A vertex farther away takes
    /// the weights of the vertices it is connected to, or of the closest surface point when it is connected to none.
    /// </summary>
    public float MaxDistance { get; init; } = float.PositiveInfinity;

    /// <summary>How many times the transferred weights are smoothed over the mesh's edges.</summary>
    public int SmoothIterations { get; init; }

    /// <summary>
    /// When set, the name of the joint node every vertex is bound whole to, for hair and accessories; the source's
    /// surface is not used.
    /// </summary>
    public string? RigidJointName { get; init; }

    /// <summary>The indices of the target's meshes to bind, or null for every drawn mesh.</summary>
    public IReadOnlyCollection<int>? OnlyMeshes { get; init; }

    /// <summary>The index of the source's skin to transfer, or null for the first one a drawn mesh uses.</summary>
    public int? SourceSkin { get; init; }

    /// <summary>
    /// A second model with the same skeleton whose surface gives part of the weights, as <see cref="SecondShare"/> says:
    /// the source may be a body without its arms and this its arms alone, so that a sleeve follows the arm in it and the
    /// cloth beside it does not. Null for the source alone.
    /// </summary>
    public Model? SecondSource { get; init; }

    /// <summary>
    /// How much of a vertex's weights <see cref="SecondSource"/> gives, 0 to 1, by the target's mesh, primitive and
    /// vertex. Vertices at one place should be given one share.
    /// </summary>
    public Func<int, int, int, float>? SecondShare { get; init; }
}

/// <summary>Gives a model another model's skeleton and weights.</summary>
public static class SkinTransfer
{
    /// <summary>
    /// Binds the meshes of <paramref name="target"/> to the skeleton of <paramref name="source"/>. The source's joints
    /// and their ancestors are added to the target, or matched by name with nodes it already has that place no mesh; a
    /// skin with the same joints and inverse bind matrices is added; and each vertex takes the influences of the
    /// closest point of the source's skinned surface, blended from that triangle's three vertices. Both models must be
    /// in the same space in their rest poses. The target's vertices are stored in the skin's bind space, so that the
    /// bound mesh is drawn at rest exactly where it was.
    /// </summary>
    /// <param name="target">The model to bind, such as a garment.</param>
    /// <param name="source">The skinned model, such as a body.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <returns>The bound model.</returns>
    /// <exception cref="ArgumentException">
    /// The source has no usable skin, has no skinned surface to take weights from, or has no joint of the rigid name.
    /// </exception>
    public static Model Transfer(Model target, Model source, SkinTransferOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        options ??= new SkinTransferOptions();
        ArgumentOutOfRangeException.ThrowIfNegative(options.SmoothIterations, nameof(options));
        if (!(options.MaxDistance >= 0))
            throw new ArgumentOutOfRangeException(nameof(options), "The distance must be zero or more.");

        int sourceSkin = FindSkin(source, options.SourceSkin);
        ModelSkin skin = source.Skins[sourceSkin];
        if (skin.Joints.Count > ushort.MaxValue)
            throw new ArgumentException("The source's skin has too many joints.", nameof(source));

        int rigidJoint = -1;
        ModelSurface? surface = null;
        ModelSurface? second = null;
        if (options.RigidJointName is { } rigidName)
        {
            for (int j = 0; j < skin.Joints.Count && rigidJoint < 0; j++)
                if (string.Equals(source.Nodes[skin.Joints[j]].Name, rigidName, StringComparison.Ordinal))
                    rigidJoint = j;
            if (rigidJoint < 0)
                throw new ArgumentException($"The source's skin has no joint named '{rigidName}'.", nameof(options));
        }
        else
        {
            surface = SkinnedSurface(source, sourceSkin, skin.Joints.Count);
            if (surface.Index.TriangleCount == 0)
                throw new ArgumentException("The source has no skinned surface to take weights from.", nameof(source));
            if (options is { SecondSource: { } other, SecondShare: not null })
            {
                if ((uint)sourceSkin >= (uint)other.Skins.Count || other.Skins[sourceSkin].Joints.Count != skin.Joints.Count)
                    throw new ArgumentException("The second source must have the source's skeleton.", nameof(options));
                second = SkinnedSurface(other, sourceSkin, skin.Joints.Count);
                if (second.Index.TriangleCount == 0)
                    second = null;
            }
        }

        // The skeleton: the joints and their ancestors, parents first.
        List<ModelNode> nodes = [.. target.Nodes];
        int[] nodeMap = AddSkeleton(target, source, skin, nodes, out List<int> newRoots);
        var newSkin = new ModelSkin
        {
            Name = skin.Name,
            Joints = [.. skin.Joints.Select(joint => nodeMap[joint])],
            InverseBindMatrices = skin.InverseBindMatrices,
            Skeleton =
                skin.Skeleton is int root && (uint)root < (uint)nodeMap.Length && nodeMap[root] >= 0 ? nodeMap[root] : null,
        };
        List<ModelSkin> skins = [.. target.Skins];
        int skinIndex = skins.FindIndex(existing =>
            existing.Joints.SequenceEqual(newSkin.Joints)
            && existing
                .InverseBindMatrices.Take(newSkin.Joints.Count)
                .SequenceEqual(newSkin.InverseBindMatrices.Take(newSkin.Joints.Count))
        );
        if (skinIndex < 0)
        {
            skinIndex = skins.Count;
            skins.Add(newSkin);
        }

        // The joints' matrices at rest in the result: a vertex is stored where these bring it back to its place.
        var withSkeleton = new ModelEdit(target) { Nodes = nodes, Skins = skins }.Build();
        var jointMatrices = new Matrix4x4[newSkin.Joints.Count];
        ModelPose.JointMatrices(newSkin, EditTools.RestWorld(withSkeleton), jointMatrices);

        Matrix4x4[] targetWorld = EditTools.RestWorld(target);
        List<ModelMesh> meshes = [.. target.Meshes];
        var done = new HashSet<int>();
        foreach (int node in EditTools.MeshNodes(target))
        {
            int mesh = target.Nodes[node].Mesh!.Value;
            if (options.OnlyMeshes is not null && !options.OnlyMeshes.Contains(mesh))
                continue;
            ModelMesh bound = Bind(target, source, node, targetWorld, surface, second, rigidJoint, jointMatrices, options);
            int at = mesh;
            if (done.Add(mesh))
            {
                meshes[mesh] = bound;
            }
            else
            {
                // A mesh placed by a second node is bound again where that node draws it.
                at = meshes.Count;
                meshes.Add(bound);
            }

            nodes[node] = new NodeEdit(nodes[node]) { Mesh = at, Skin = skinIndex }.Build();
        }

        return new ModelEdit(target)
        {
            Nodes = nodes,
            Meshes = meshes,
            Skins = skins,
            SceneRoots =
                target.SceneRoots.Count == 0 || newRoots.Count == 0 ? target.SceneRoots : [.. target.SceneRoots, .. newRoots],
        }.Build();
    }

    private static int FindSkin(Model source, int? wanted)
    {
        if (wanted is int index)
        {
            if ((uint)index >= (uint)source.Skins.Count || !Usable(source, source.Skins[index]))
                throw new ArgumentException("The source has no usable skin at that index.", nameof(source));
            return index;
        }

        foreach (int node in EditTools.MeshNodes(source))
        {
            int skin = EditTools.ValidSkin(source, source.Nodes[node]);
            if (skin >= 0)
                return skin;
        }

        for (int s = 0; s < source.Skins.Count; s++)
            if (Usable(source, source.Skins[s]))
                return s;
        throw new ArgumentException("The source has no usable skin.", nameof(source));
    }

    private static bool Usable(Model model, ModelSkin skin) =>
        skin.Joints.Count > 0
        && skin.InverseBindMatrices.Count >= skin.Joints.Count
        && skin.Joints.All(joint => (uint)joint < (uint)model.Nodes.Count);

    /// <summary>
    /// Adds the skin's joints and their ancestors to <paramref name="nodes"/>, or finds them by name among the target's
    /// nodes that place no mesh. Returns each source node's index in the target, or -1 for a node not needed.
    /// </summary>
    private static int[] AddSkeleton(Model target, Model source, ModelSkin skin, List<ModelNode> nodes, out List<int> newRoots)
    {
        int count = source.Nodes.Count;
        bool[] needed = new bool[count];
        foreach (int joint in skin.Joints)
            for (
                int at = joint, steps = 0;
                (uint)at < (uint)count && !needed[at] && steps <= count;
                at = source.Nodes[at].Parent, steps++
            )
                needed[at] = true;
        if (skin.Skeleton is int root && (uint)root < (uint)count)
            needed[root] = true;

        var byName = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < target.Nodes.Count; i++)
            if (target.Nodes[i].Name is { } name && target.Nodes[i].Mesh is null)
                byName.TryAdd(name, i);

        int[] map = new int[count];
        Array.Fill(map, -1);
        newRoots = [];
        var added = new Dictionary<int, List<int>>();
        // Parents before children: a node is placed once its parent is.
        int[] depth = new int[count];
        for (int i = 0; i < count; i++)
        for (
            int at = source.Nodes[i].Parent, steps = 0;
            (uint)at < (uint)count && steps <= count;
            at = source.Nodes[at].Parent, steps++
        )
            depth[i]++;
        foreach (int node in Enumerable.Range(0, count).Where(i => needed[i]).OrderBy(i => depth[i]))
        {
            ModelNode from = source.Nodes[node];
            if (from.Name is { } name && byName.TryGetValue(name, out int existing))
            {
                map[node] = existing;
                continue;
            }

            int parent = (uint)from.Parent < (uint)count ? map[from.Parent] : -1;
            map[node] = nodes.Count;
            nodes.Add(
                new NodeEdit(from)
                {
                    Parent = parent,
                    Children = [],
                    Mesh = null,
                    Skin = null,
                }.Build()
            );
            if (parent < 0)
                newRoots.Add(map[node]);
            else if (added.TryGetValue(parent, out List<int>? children))
                children.Add(map[node]);
            else
                added[parent] = [map[node]];
        }

        foreach ((int parent, List<int> children) in added)
            nodes[parent] = new NodeEdit(nodes[parent]) { Children = [.. nodes[parent].Children, .. children] }.Build();
        return map;
    }

    private static ModelMesh Bind(
        Model target,
        Model source,
        int node,
        Matrix4x4[] targetWorld,
        ModelSurface? surface,
        ModelSurface? second,
        int rigidJoint,
        Matrix4x4[] jointMatrices,
        SkinTransferOptions options
    )
    {
        ModelMesh mesh = target.Meshes[target.Nodes[node].Mesh!.Value];
        Placement placement = Placement.Of(target, node, targetWorld);
        Topology topology = Topology.Build(mesh.Primitives);
        var points = new JointInfluences[topology.PointCount];
        var world = new Vector3[mesh.Primitives.Count][];
        for (int p = 0; p < world.Length; p++)
            world[p] = placement.Positions(mesh.Primitives[p]);

        if (rigidJoint >= 0)
        {
            Array.Fill(points, new JointInfluences((ushort)rigidJoint, 0, 0, 0, new Vector4(1, 0, 0, 0)));
        }
        else
        {
            bool[] assigned = new bool[points.Length];
            var blend = new InfluenceBlend(stackalloc ushort[InfluenceBlend.Capacity], stackalloc float[InfluenceBlend.Capacity]);
            for (int p = 0; p < world.Length; p++)
            {
                SurfaceHit?[] hits = surface!.Index.ClosestMany(world[p], options.MaxDistance);
                for (int v = 0; v < hits.Length; v++)
                {
                    int point = topology.PointOf[topology.Offsets[p] + v];
                    if (assigned[point] || hits[v] is not { } hit)
                        continue;
                    points[point] = InfluencesAt(source, surface, hit, ref blend);
                    assigned[point] = true;
                }
            }

            FillUnassigned(points, assigned, topology, world, source, surface!, ref blend);
            if (second is not null)
                BlendSecond(points, topology, world, target.Nodes[node].Mesh!.Value, second, options, ref blend);

            points = SkinOps.SmoothPoints(points, topology, options.SmoothIterations, null);
        }

        var primitives = new MeshPrimitive[mesh.Primitives.Count];
        for (int p = 0; p < primitives.Length; p++)
        {
            MeshPrimitive primitive = mesh.Primitives[p];
            int count = primitive.Positions.Length;
            var influences = new JointInfluences[count];
            for (int v = 0; v < count; v++)
                influences[v] = points[topology.PointOf[topology.Offsets[p] + v]];
            primitives[p] = ToBindSpace(primitive, placement, influences, jointMatrices);
        }

        return EditTools.WithPrimitives(mesh, primitives);
    }

    // The skinned primitives a model draws with one skin, indexed: only primitives the skin deforms have weights to give.
    private static ModelSurface SkinnedSurface(Model source, int sourceSkin, int joints)
    {
        ModelSurface surface = ModelGeometry.Surface(
            source,
            node => EditTools.ValidSkin(source, source.Nodes[node]) == sourceSkin
        );
        var skinned = new List<SurfaceSource>();
        var geometry = new List<SurfaceGeometry>();
        foreach (SurfaceSource part in surface.Sources)
        {
            MeshPrimitive primitive = source.Meshes[part.Mesh].Primitives[part.Primitive];
            if (!EditTools.IsSkinned(primitive, joints))
                continue;
            skinned.Add(part);
            geometry.Add(new SurfaceGeometry(part.Positions, primitive.Indices));
        }

        return new ModelSurface(MeshSurfaceIndex.Build(geometry), skinned);
    }

    // Mixes the second source's weights in, by each point's share.
    private static void BlendSecond(
        JointInfluences[] points,
        Topology topology,
        Vector3[][] world,
        int mesh,
        ModelSurface second,
        SkinTransferOptions options,
        ref InfluenceBlend blend
    )
    {
        bool[] done = new bool[points.Length];
        for (int p = 0; p < world.Length; p++)
        {
            SurfaceHit?[] hits = second.Index.ClosestMany(world[p]);
            for (int v = 0; v < hits.Length; v++)
            {
                int point = topology.PointOf[topology.Offsets[p] + v];
                if (done[point] || hits[v] is not { } hit)
                    continue;
                done[point] = true;
                float share = Math.Clamp(options.SecondShare!(mesh, p, v), 0, 1);
                if (!(share > 0))
                    continue;
                JointInfluences theirs = InfluencesAt(options.SecondSource!, second, hit, ref blend);
                JointInfluences own = points[point];
                blend.Clear();
                blend.Add(own, 1 - share);
                blend.Add(theirs, share);
                points[point] = blend.ToInfluences();
            }
        }
    }

    private static JointInfluences InfluencesAt(Model source, ModelSurface surface, SurfaceHit hit, ref InfluenceBlend blend)
    {
        SurfaceSource from = surface.Sources[hit.Primitive];
        MeshPrimitive primitive = source.Meshes[from.Mesh].Primitives[from.Primitive];
        ReadOnlySpan<uint> indices = primitive.Indices.Span;
        ReadOnlySpan<JointInfluences> influences = primitive.Influences.Span;
        blend.Clear();
        blend.Add(influences[(int)indices[hit.Triangle * 3]], hit.Barycentric.X);
        blend.Add(influences[(int)indices[(hit.Triangle * 3) + 1]], hit.Barycentric.Y);
        blend.Add(influences[(int)indices[(hit.Triangle * 3) + 2]], hit.Barycentric.Z);
        // At a corner two of the three weights are zero; the corner's own influences still count.
        return blend.ToInfluences(4, influences[(int)indices[hit.Triangle * 3]].Joint0);
    }

    // A vertex too far from the source takes the average of its assigned neighbours, ring after ring; what is still
    // left is not connected to any assigned vertex and takes the closest surface point whatever the distance.
    private static void FillUnassigned(
        JointInfluences[] points,
        bool[] assigned,
        Topology topology,
        Vector3[][] world,
        Model source,
        ModelSurface surface,
        ref InfluenceBlend blend
    )
    {
        if (Array.TrueForAll(assigned, value => value))
            return;
        var ring = new List<int>();
        if (Array.Exists(assigned, value => value))
        {
            while (true)
            {
                ring.Clear();
                var filled = new List<JointInfluences>();
                for (int point = 0; point < points.Length; point++)
                {
                    if (assigned[point])
                        continue;
                    blend.Clear();
                    bool any = false;
                    foreach (int neighbour in topology.NeighboursOf(point))
                    {
                        if (!assigned[neighbour])
                            continue;
                        blend.Add(points[neighbour], 1);
                        any = true;
                    }

                    if (!any)
                        continue;
                    ring.Add(point);
                    filled.Add(blend.ToInfluences());
                }

                if (ring.Count == 0)
                    break;
                for (int i = 0; i < ring.Count; i++)
                {
                    points[ring[i]] = filled[i];
                    assigned[ring[i]] = true;
                }
            }
        }

        for (int p = 0; p < world.Length; p++)
        {
            for (int v = 0; v < world[p].Length; v++)
            {
                int point = topology.PointOf[topology.Offsets[p] + v];
                if (assigned[point])
                    continue;
                assigned[point] = true;
                points[point] = surface.Index.Closest(world[p][v]) is { } hit
                    ? InfluencesAt(source, surface, hit, ref blend)
                    : new JointInfluences(0, 0, 0, 0, new Vector4(1, 0, 0, 0));
            }
        }
    }

    // Stores the primitive so that the new skin, at rest, draws it where its node drew it: each vertex goes through its
    // old placement and back through the inverse of its new joints' blend.
    private static MeshPrimitive ToBindSpace(
        MeshPrimitive primitive,
        Placement placement,
        JointInfluences[] influences,
        Matrix4x4[] joints
    )
    {
        int count = primitive.Positions.Length;
        ReadOnlySpan<JointInfluences> oldInfluences = placement.Influences(primitive);
        var move = new Matrix4x4[count];
        bool moved = false;
        for (int v = 0; v < count; v++)
        {
            Matrix4x4 blend = ModelPose.Blend(influences[v], joints);
            move[v] = Matrix4x4.Invert(blend, out Matrix4x4 inverse)
                ? placement.At(oldInfluences, v) * inverse
                : placement.At(oldInfluences, v);
            moved |= !IsNearIdentity(move[v]);
        }

        var edit = new PrimitiveEdit(primitive) { Influences = influences };
        if (!moved)
            return edit.Build();

        edit.Positions = Map(primitive.Positions, move, (value, matrix) => Vector3.Transform(value, matrix));
        var normalMove = new Matrix4x4[count];
        var unit = new float[count];
        for (int v = 0; v < count; v++)
        {
            unit[v] = MathF.Cbrt(MathF.Abs(move[v].GetDeterminant()));
            normalMove[v] = EditTools.NormalTransform(move[v]) * unit[v];
        }

        if (primitive.Normals.Length == count)
            edit.Normals = Map(
                primitive.Normals,
                normalMove,
                (value, matrix) => EditTools.SafeNormalize(Vector3.TransformNormal(value, matrix), value)
            );
        if (primitive.Tangents.Length == count)
        {
            ReadOnlySpan<Vector4> old = primitive.Tangents.Span;
            var tangents = new Vector4[count];
            for (int v = 0; v < count; v++)
            {
                Vector3 direction = EditTools.SafeNormalize(
                    Vector3.TransformNormal(old[v].AsVector3(), move[v]),
                    old[v].AsVector3()
                );
                tangents[v] = new Vector4(direction, move[v].GetDeterminant() < 0 ? -old[v].W : old[v].W);
            }

            edit.Tangents = tangents;
        }

        if (primitive.Targets.Count > 0)
        {
            edit.Targets =
            [
                .. primitive.Targets.Select(target => new MorphTarget
                {
                    PositionDeltas =
                        target.PositionDeltas.Length == count
                            ? Map(target.PositionDeltas, move, (value, matrix) => Vector3.TransformNormal(value, matrix))
                            : target.PositionDeltas,
                    NormalDeltas =
                        target.NormalDeltas.Length == count
                            ? Map(target.NormalDeltas, normalMove, (value, matrix) => Vector3.TransformNormal(value, matrix))
                            : target.NormalDeltas,
                    TangentDeltas =
                        target.TangentDeltas.Length == count
                            ? Map(target.TangentDeltas, move, (value, matrix) => Vector3.TransformNormal(value, matrix))
                            : target.TangentDeltas,
                }),
            ];
        }

        return edit.Build();
    }

    private static Vector3[] Map(ReadOnlyMemory<Vector3> source, Matrix4x4[] matrices, Func<Vector3, Matrix4x4, Vector3> apply)
    {
        ReadOnlySpan<Vector3> span = source.Span;
        var result = new Vector3[span.Length];
        for (int i = 0; i < result.Length; i++)
            result[i] = apply(span[i], matrices[i]);
        return result;
    }

    private static bool IsNearIdentity(Matrix4x4 matrix)
    {
        Matrix4x4 difference = matrix - Matrix4x4.Identity;
        float linear = 0;
        for (int row = 0; row < 3; row++)
        for (int column = 0; column < 3; column++)
            linear = MathF.Max(linear, MathF.Abs(difference[row, column]));
        // Float noise in a joint matrix that is the identity in effect must not rewrite the vertices.
        return linear <= 1e-5f && difference.Translation.Length() <= 1e-5f;
    }
}
