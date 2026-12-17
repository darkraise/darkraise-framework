using System.Numerics;

namespace Darkraise.Models.Editing;

/// <summary>What a weight brush does to the painted joint's weight.</summary>
public enum SkinBrushMode
{
    /// <summary>Raises the joint's weight; the other joints give way in proportion.</summary>
    Add,

    /// <summary>Lowers the joint's weight; the other joints take it up in proportion.</summary>
    Subtract,

    /// <summary>Moves every joint's weight towards the average of the neighbouring vertices.</summary>
    Smooth,

    /// <summary>Moves the joint's weight towards the brush's strength.</summary>
    Replace,
}

/// <summary>Edits of joint influences. Each returns a new model that shares the buffers it did not change.</summary>
public static class SkinOps
{
    /// <summary>
    /// Makes every vertex's weights valid: negative and non-finite weights are dropped, a joint named twice is merged,
    /// the weights sum to 1 and the strongest joint is first. A vertex left without weight is bound whole to its first
    /// joint.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <returns>The model with normalised influences.</returns>
    public static Model Normalize(Model model) => LimitInfluences(model, 4);

    /// <summary>Keeps each vertex's strongest joints and scales their weights to sum to 1.</summary>
    /// <param name="model">The model.</param>
    /// <param name="maxInfluences">The most joints a vertex keeps, 1 to 4.</param>
    /// <returns>The model with limited influences.</returns>
    public static Model LimitInfluences(Model model, int maxInfluences)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxInfluences, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxInfluences, 4);
        var blend = new InfluenceBlend(stackalloc ushort[4], stackalloc float[4]);
        var meshes = new ModelMesh[model.Meshes.Count];
        for (int m = 0; m < meshes.Length; m++)
        {
            ModelMesh mesh = model.Meshes[m];
            var primitives = new MeshPrimitive[mesh.Primitives.Count];
            for (int p = 0; p < primitives.Length; p++)
            {
                MeshPrimitive primitive = mesh.Primitives[p];
                primitives[p] = primitive;
                if (primitive.Influences.Length == 0)
                    continue;
                JointInfluences[] influences = primitive.Influences.ToArray();
                for (int v = 0; v < influences.Length; v++)
                {
                    blend.Clear();
                    blend.Add(influences[v], 1);
                    influences[v] = blend.ToInfluences(maxInfluences, influences[v].Joint0);
                }

                primitives[p] = new PrimitiveEdit(primitive) { Influences = influences }.Build();
            }

            meshes[m] = EditTools.WithPrimitives(mesh, primitives);
        }

        return new ModelEdit(model) { Meshes = meshes }.Build();
    }

    /// <summary>
    /// Smooths one mesh's weights: each vertex moves halfway towards the average of the vertices it shares an edge
    /// with, once per iteration. Vertices at the same position, across UV seams and primitives, stay equal.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="mesh">The mesh's index.</param>
    /// <param name="iterations">How many times to smooth.</param>
    /// <returns>The model with smoothed weights; the model itself when the mesh has no influences.</returns>
    public static Model Smooth(Model model, int mesh, int iterations)
    {
        EditTools.CheckMesh(model, mesh, nameof(mesh));
        ArgumentOutOfRangeException.ThrowIfNegative(iterations);
        ModelMesh old = model.Meshes[mesh];
        int[] skinned = [.. Enumerable.Range(0, old.Primitives.Count).Where(p => HasInfluences(old.Primitives[p]))];
        if (skinned.Length == 0 || iterations == 0)
            return model;
        MeshPrimitive[] parts = [.. skinned.Select(p => old.Primitives[p])];
        Topology topology = Topology.Build(parts);
        JointInfluences[] points = PointInfluences(parts, topology);
        points = SmoothPoints(points, topology, iterations, null);
        MeshPrimitive[] primitives = [.. old.Primitives];
        for (int i = 0; i < skinned.Length; i++)
            primitives[skinned[i]] = WithPointInfluences(parts[i], topology, i, points);
        return EditTools.WithMesh(model, mesh, EditTools.WithPrimitives(old, primitives));
    }

    /// <summary>
    /// One dab of a weight brush on one primitive: vertices within <paramref name="radius"/> of
    /// <paramref name="worldCenter"/> change, most at the centre and not at all at the radius.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="mesh">The mesh's index; a drawn node must place it with a skin.</param>
    /// <param name="primitive">The primitive's index in the mesh; it must have influences.</param>
    /// <param name="jointNode">The node of the joint painted; it must be a joint of the mesh's skin.</param>
    /// <param name="worldCenter">The brush's centre in the model's space.</param>
    /// <param name="radius">The brush's radius.</param>
    /// <param name="strength">How much one dab changes at the centre, 0 to 1; for <see cref="SkinBrushMode.Replace"/> the weight to move to.</param>
    /// <param name="mode">What the brush does.</param>
    /// <param name="posedPositions">
    /// The primitive's vertices in the model's space as the user sees them, such as a <see cref="ModelPicker"/>'s; empty
    /// for the rest pose.
    /// </param>
    /// <returns>The model with the painted weights.</returns>
    public static Model Paint(
        Model model,
        int mesh,
        int primitive,
        int jointNode,
        Vector3 worldCenter,
        float radius,
        float strength,
        SkinBrushMode mode,
        ReadOnlySpan<Vector3> posedPositions = default
    )
    {
        EditTools.CheckMesh(model, mesh, nameof(mesh));
        ArgumentOutOfRangeException.ThrowIfNegative(primitive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(primitive, model.Meshes[mesh].Primitives.Count);
        if (!(radius > 0) || !float.IsFinite(radius))
            throw new ArgumentOutOfRangeException(nameof(radius), "The radius must be positive.");
        if (!float.IsFinite(strength))
            throw new ArgumentOutOfRangeException(nameof(strength), "The strength must be finite.");
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode));
        strength = Math.Clamp(strength, 0, 1);
        int node = -1;
        foreach (int candidate in EditTools.MeshNodes(model))
        {
            if (model.Nodes[candidate].Mesh == mesh && EditTools.ValidSkin(model, model.Nodes[candidate]) >= 0)
            {
                node = candidate;
                break;
            }
        }

        if (node < 0)
            throw new ArgumentException("No drawn node places the mesh with a skin.", nameof(mesh));
        ModelSkin skin = model.Skins[model.Nodes[node].Skin!.Value];
        int joint = -1;
        for (int j = 0; j < skin.Joints.Count; j++)
            if (skin.Joints[j] == jointNode)
                joint = j;
        if (joint < 0)
            throw new ArgumentException("The node is not a joint of the mesh's skin.", nameof(jointNode));
        MeshPrimitive old = model.Meshes[mesh].Primitives[primitive];
        if (!HasInfluences(old))
            throw new ArgumentException("The primitive has no joint influences.", nameof(primitive));
        int count = old.Positions.Length;
        if (!posedPositions.IsEmpty && posedPositions.Length != count)
            throw new ArgumentException("There must be one posed position per vertex.", nameof(posedPositions));
        ReadOnlySpan<Vector3> positions = posedPositions.IsEmpty
            ? Placement.Of(model, node, EditTools.RestWorld(model)).Positions(old)
            : posedPositions;

        float[] amount = new float[count];
        bool any = false;
        for (int v = 0; v < count; v++)
        {
            float fall = 1 - EditTools.SmoothStep(0, radius, Vector3.Distance(positions[v], worldCenter));
            amount[v] = fall > 0 ? fall : 0;
            any |= amount[v] > 0;
        }

        if (!any)
            return model;
        MeshPrimitive changed;
        if (mode == SkinBrushMode.Smooth)
        {
            Topology topology = Topology.Build([old]);
            float[] pointAmount = new float[topology.PointCount];
            for (int v = 0; v < count; v++)
                pointAmount[topology.PointOf[v]] = MathF.Max(pointAmount[topology.PointOf[v]], amount[v] * strength);
            JointInfluences[] points = SmoothPoints(PointInfluences([old], topology), topology, 1, pointAmount);
            changed = WithPointInfluences(old, topology, 0, points, pointAmount);
        }
        else
        {
            JointInfluences[] influences = old.Influences.ToArray();
            var blend = new InfluenceBlend(stackalloc ushort[5], stackalloc float[5]);
            for (int v = 0; v < count; v++)
            {
                if (amount[v] <= 0)
                    continue;
                blend.Clear();
                blend.Add(influences[v], 1);
                float weight = blend.Weight((ushort)joint);
                weight = mode switch
                {
                    SkinBrushMode.Add => MathF.Min(1, weight + (amount[v] * strength)),
                    SkinBrushMode.Subtract => MathF.Max(0, weight - (amount[v] * strength)),
                    _ => weight + ((strength - weight) * amount[v]),
                };
                blend.Set((ushort)joint, weight);
                // The painted joint keeps its place among the four: a weaker one gives way.
                blend.DropWeakestExcept((ushort)joint, 4);
                blend.BalanceAround((ushort)joint);
                influences[v] = blend.ToInfluences(4, influences[v].Joint0);
            }

            changed = new PrimitiveEdit(old) { Influences = influences }.Build();
        }

        MeshPrimitive[] primitives = [.. model.Meshes[mesh].Primitives];
        primitives[primitive] = changed;
        return EditTools.WithMesh(model, mesh, EditTools.WithPrimitives(model.Meshes[mesh], primitives));
    }

    internal static bool HasInfluences(MeshPrimitive primitive) =>
        primitive.Positions.Length > 0 && primitive.Influences.Length == primitive.Positions.Length;

    /// <summary>One influence set per point: the sum of its vertices' weights, normalised.</summary>
    internal static JointInfluences[] PointInfluences(IReadOnlyList<MeshPrimitive> primitives, Topology topology)
    {
        var points = new JointInfluences[topology.PointCount];
        var blend = new InfluenceBlend(stackalloc ushort[InfluenceBlend.Capacity], stackalloc float[InfluenceBlend.Capacity]);
        var vertices = new List<int>[topology.PointCount];
        for (int v = 0; v < topology.VertexCount; v++)
            (vertices[topology.PointOf[v]] ??= []).Add(v);
        JointInfluences[] all = new JointInfluences[topology.VertexCount];
        for (int p = 0; p < primitives.Count; p++)
            primitives[p].Influences.Span.CopyTo(all.AsSpan(topology.Offsets[p]));
        for (int point = 0; point < points.Length; point++)
        {
            List<int> members = vertices[point];
            if (members.Count == 1)
            {
                points[point] = all[members[0]];
                continue;
            }

            blend.Clear();
            foreach (int vertex in members)
                blend.Add(all[vertex], 1);
            points[point] = blend.ToInfluences(4, all[members[0]].Joint0);
        }

        return points;
    }

    /// <summary>
    /// Moves each point's weights towards the average of its neighbours': halfway, or by its own amount when amounts
    /// are given.
    /// </summary>
    internal static JointInfluences[] SmoothPoints(JointInfluences[] points, Topology topology, int iterations, float[]? amount)
    {
        var blend = new InfluenceBlend(stackalloc ushort[InfluenceBlend.Capacity], stackalloc float[InfluenceBlend.Capacity]);
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            var next = new JointInfluences[points.Length];
            for (int point = 0; point < points.Length; point++)
            {
                next[point] = points[point];
                float share = amount is null ? 0.5f : Math.Clamp(amount[point], 0, 1);
                ReadOnlySpan<int> neighbours = topology.NeighboursOf(point);
                if (share <= 0 || neighbours.Length == 0)
                    continue;
                blend.Clear();
                blend.Add(points[point], 1 - share);
                foreach (int neighbour in neighbours)
                    blend.Add(points[neighbour], share / neighbours.Length);
                next[point] = blend.ToInfluences(4, points[point].Joint0);
            }

            points = next;
        }

        return points;
    }

    /// <summary>The primitive with each vertex given its point's influences; only where an amount is positive, when given.</summary>
    internal static MeshPrimitive WithPointInfluences(
        MeshPrimitive primitive,
        Topology topology,
        int index,
        JointInfluences[] points,
        float[]? amount = null
    )
    {
        JointInfluences[] influences = primitive.Influences.ToArray();
        int offset = topology.Offsets[index];
        for (int v = 0; v < influences.Length; v++)
        {
            int point = topology.PointOf[offset + v];
            if (amount is null || amount[point] > 0)
                influences[v] = points[point];
        }

        return new PrimitiveEdit(primitive) { Influences = influences }.Build();
    }
}

/// <summary>Edits of a skeleton's rest pose. Inverse bind matrices are never changed, so a change deforms the skin.</summary>
public static class BoneOps
{
    /// <summary>
    /// Scales a bone at rest, which is how a body proportion slider works: the vertices bound to the bone scale about
    /// it, and its children move with it.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="node">The bone's node.</param>
    /// <param name="scale">The factor on each of the bone's own axes; none may be zero.</param>
    /// <param name="compensateChildren">
    /// True to divide each child's scale by the stretch along its own axes, so that the children move but keep their
    /// size. This is exact for a uniform scale and for children turned by right angles, and close otherwise.
    /// </param>
    /// <returns>The model with the bone scaled.</returns>
    public static Model ScaleBone(Model model, int node, Vector3 scale, bool compensateChildren)
    {
        NodeTransform rest = RestOf(model, node);
        if (!EditTools.IsFinite(scale) || scale.X == 0 || scale.Y == 0 || scale.Z == 0)
            throw new ArgumentOutOfRangeException(nameof(scale), "Every factor must be finite and not zero.");
        ModelNode[] nodes = [.. model.Nodes];
        nodes[node] = WithRest(nodes[node], rest with { Scale = rest.Scale * scale });
        if (compensateChildren)
        {
            foreach (int child in model.Nodes[node].Children)
            {
                if ((uint)child >= (uint)nodes.Length || child == node)
                    continue;
                if (
                    (model.Nodes[child].Rest ?? ModelGeometry.TryDecompose(model.Nodes[child].LocalTransform))
                    is not { } childRest
                )
                    continue;
                Matrix4x4 turn = Matrix4x4.CreateFromQuaternion(childRest.Rotation);
                Vector3 stretch = new(
                    (new Vector3(turn.M11, turn.M12, turn.M13) * scale).Length(),
                    (new Vector3(turn.M21, turn.M22, turn.M23) * scale).Length(),
                    (new Vector3(turn.M31, turn.M32, turn.M33) * scale).Length()
                );
                if (stretch.X > 0 && stretch.Y > 0 && stretch.Z > 0)
                    nodes[child] = WithRest(nodes[child], childRest with { Scale = childRest.Scale / stretch });
            }
        }

        return new ModelEdit(model) { Nodes = nodes }.Build();
    }

    /// <summary>Sets a node's rest transform, and its local transform to match.</summary>
    /// <param name="model">The model.</param>
    /// <param name="node">The node.</param>
    /// <param name="rest">The new rest transform.</param>
    /// <returns>The model with the node's rest pose replaced.</returns>
    public static Model SetRest(Model model, int node, NodeTransform rest)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentOutOfRangeException.ThrowIfNegative(node);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(node, model.Nodes.Count);
        if (!EditTools.IsFinite(rest.Translation) || !EditTools.IsFinite(rest.Scale) || !(rest.Rotation.LengthSquared() > 0))
            throw new ArgumentException("The transform must be finite, with a rotation that is not zero.", nameof(rest));
        ModelNode[] nodes = [.. model.Nodes];
        nodes[node] = WithRest(nodes[node], rest with { Rotation = Quaternion.Normalize(rest.Rotation) });
        return new ModelEdit(model) { Nodes = nodes }.Build();
    }

    /// <summary>A node's rest transform: its own, or its matrix taken apart when the file gave a matrix.</summary>
    /// <param name="model">The model.</param>
    /// <param name="node">The node.</param>
    /// <returns>The rest transform.</returns>
    /// <exception cref="InvalidOperationException">The node's matrix is not a translation, rotation and scale.</exception>
    public static NodeTransform RestOf(Model model, int node)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentOutOfRangeException.ThrowIfNegative(node);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(node, model.Nodes.Count);
        return model.Nodes[node].Rest
            ?? ModelGeometry.TryDecompose(model.Nodes[node].LocalTransform)
            ?? throw new InvalidOperationException("The node's transform is not a translation, rotation and scale.");
    }

    private static ModelNode WithRest(ModelNode node, NodeTransform rest) =>
        new NodeEdit(node) { Rest = rest, LocalTransform = rest.ToMatrix() }.Build();
}
