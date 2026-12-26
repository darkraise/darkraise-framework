using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Comparing;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Rigging;

/// <summary>The skin of a whole model as one list of points and triangles, part by part, that can be put into any moment of a clip.</summary>
[Experimental("DRMODEL001")]
internal sealed class MovingSkin
{
    private readonly Model _model;
    private readonly Piece[] _pieces;

    /// <summary>For every part the place of its first index in <see cref="Indices"/>, and after the last their number.</summary>
    private readonly int[] _firstIndex;

    public MovingSkin(Model model, CancellationToken cancellationToken)
    {
        _model = model;
        Matrix4x4[] world = EditTools.RestWorld(model);
        var pieces = new List<Piece>();
        var names = new List<string>();
        var indices = new List<uint>();
        var firstIndex = new List<int>();
        int points = 0;
        foreach ((int node, ModelMesh mesh, _) in ModelScene.Instances(model, cancellationToken))
        {
            firstIndex.Add(indices.Count);
            Placement placement = Placement.Of(model, node, world);
            foreach (MeshPrimitive primitive in mesh.Primitives)
            {
                AddTriangles(primitive, placement, points, indices);
                pieces.Add(new Piece(names.Count, node, mesh, primitive, points, NormalsOf(primitive)));
                points += primitive.Positions.Length;
            }

            names.Add(GreyModel.NameOf(model, node));
        }

        firstIndex.Add(indices.Count);
        _pieces = [.. pieces];
        _firstIndex = [.. firstIndex];
        Names = names;
        Indices = [.. indices];
        PartOf = new int[points];
        Unposed = new Vector3[points];
        foreach (Piece piece in _pieces)
        {
            PartOf.AsSpan(piece.First, piece.Primitive.Positions.Length).Fill(piece.Part);
            piece.Primitive.Positions.Span.CopyTo(Unposed.AsSpan(piece.First));
        }

        IsDrawn = new bool[points];
        foreach (uint index in Indices)
            IsDrawn[index] = true;
        Rest = Place(null, 0, world);
    }

    /// <summary>The name of every part.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>Three points a triangle, the parts one after the other, every triangle wound so that it is seen from outside.</summary>
    public uint[] Indices { get; }

    /// <summary>For every point its part.</summary>
    public int[] PartOf { get; }

    /// <summary>For every point whether a triangle uses it.</summary>
    public bool[] IsDrawn { get; }

    /// <summary>
    /// The points as their meshes have them. Points of a part that are one are at the same place here to the last bit; once
    /// bones have moved them, rounding keeps them apart.
    /// </summary>
    public Vector3[] Unposed { get; }

    /// <summary>The skin at rest.</summary>
    public SkinPose Rest { get; }

    /// <summary>The triangles of one part.</summary>
    public ReadOnlyMemory<uint> IndicesOf(int part) => Indices.AsMemory(_firstIndex[part].._firstIndex[part + 1]);

    /// <summary>From the first key of any channel to the last: outside of it the clip stands still.</summary>
    public static (float Start, float Length) SpanOf(ModelAnimation clip)
    {
        if (clip.Channels.Count == 0)
            return default;
        float start = clip.Channels.Min(channel => channel.Times.Span[0]);
        return (start, clip.Duration - start);
    }

    /// <summary>The skin at one moment of a clip.</summary>
    public SkinPose At(ModelAnimation clip, float time)
    {
        var local = new Matrix4x4[_model.Nodes.Count];
        var world = new Matrix4x4[_model.Nodes.Count];
        ModelPose.Sample(_model, clip, time, local);
        ModelPose.World(_model, local, world);
        return Place(clip, time, world);
    }

    private SkinPose Place(ModelAnimation? clip, float time, Matrix4x4[] world)
    {
        var pose = new SkinPose(new Vector3[PartOf.Length], new Vector3[PartOf.Length]);
        foreach (Piece piece in _pieces)
        {
            int count = piece.Primitive.Positions.Length;
            Span<Vector3> positions = pose.Positions.AsSpan(piece.First, count);
            Span<Vector3> normals = pose.Normals.AsSpan(piece.First, count);
            piece.Primitive.Positions.Span.CopyTo(positions);
            piece.Normals.CopyTo(normals);
            if (piece.Primitive.Targets.Count > 0)
            {
                var weights = new float[piece.Mesh.TargetCount];
                ModelPose.SampleWeights(_model, clip, time, piece.Node, weights);
                ModelPose.Morph(piece.Primitive, weights, positions, normals);
            }

            Placement placement = Placement.Of(_model, piece.Node, world);
            ReadOnlySpan<JointInfluences> influences = placement.Influences(piece.Primitive);
            for (int i = 0; i < count; i++)
            {
                Matrix4x4 at = placement.At(influences, i);
                positions[i] = Vector3.Transform(positions[i], at);
                normals[i] = EditTools.SafeNormalize(NormalBy(at, normals[i]), normals[i]);
            }
        }

        return pose;
    }

    /// <summary>
    /// A normal turned with its skin, not of length 1. By the cofactors, so that it stays upright on a skin that is scaled
    /// unevenly, and on one that is pressed flat.
    /// </summary>
    private static Vector3 NormalBy(Matrix4x4 at, Vector3 normal)
    {
        var x = new Vector3(at.M11, at.M12, at.M13);
        var y = new Vector3(at.M21, at.M22, at.M23);
        var z = new Vector3(at.M31, at.M32, at.M33);
        Vector3 yz = Vector3.Cross(y, z);
        Vector3 turned = (normal.X * yz) + (normal.Y * Vector3.Cross(z, x)) + (normal.Z * Vector3.Cross(x, y));
        return Vector3.Dot(x, yz) < 0 ? -turned : turned;
    }

    private static void AddTriangles(MeshPrimitive primitive, Placement placement, int first, List<uint> indices)
    {
        ReadOnlySpan<uint> its = primitive.Indices.Span;
        int points = primitive.Positions.Length;
        // A node that mirrors its mesh turns every triangle round.
        bool isMirrored = points > 0 && placement.At(placement.Influences(primitive), 0).GetDeterminant() < 0;
        for (int t = 0; t + 2 < its.Length; t += 3)
        {
            (uint a, uint b, uint c) = (its[t], its[t + 1], its[t + 2]);
            if (a >= points || b >= points || c >= points)
                continue;
            if (isMirrored)
                (b, c) = (c, b);
            indices.AddRange([(uint)first + a, (uint)first + b, (uint)first + c]);
        }
    }

    /// <summary>The normals of a primitive, worked out of its triangles when it has none.</summary>
    private static Vector3[] NormalsOf(MeshPrimitive primitive)
    {
        ReadOnlySpan<Vector3> positions = primitive.Positions.Span;
        if (primitive.Normals.Length == positions.Length)
            return primitive.Normals.ToArray();
        var normals = new Vector3[positions.Length];
        ReadOnlySpan<uint> indices = primitive.Indices.Span;
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            (uint a, uint b, uint c) = (indices[t], indices[t + 1], indices[t + 2]);
            if (a >= positions.Length || b >= positions.Length || c >= positions.Length)
                continue;
            Vector3 across = Vector3.Cross(positions[(int)b] - positions[(int)a], positions[(int)c] - positions[(int)a]);
            normals[a] += across;
            normals[b] += across;
            normals[c] += across;
        }

        for (int i = 0; i < normals.Length; i++)
            normals[i] = EditTools.SafeNormalize(normals[i]);
        return normals;
    }

    private readonly record struct Piece(
        int Part,
        int Node,
        ModelMesh Mesh,
        MeshPrimitive Primitive,
        int First,
        Vector3[] Normals
    );
}

/// <summary>A place and a normal for every point of a <see cref="MovingSkin"/>.</summary>
internal sealed record SkinPose(Vector3[] Positions, Vector3[] Normals);
