using System.Numerics;
using System.Runtime.InteropServices;

namespace Darkraise.Models.Rendering;

/// <summary>How one vertex is posed: up to four matrices of the palette, and where its morph target deltas are.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct ScenePoseVertex
{
    /// <summary>The first matrix in the palette.</summary>
    public uint Joint0;

    /// <summary>The second matrix in the palette.</summary>
    public uint Joint1;

    /// <summary>The third matrix in the palette.</summary>
    public uint Joint2;

    /// <summary>The fourth matrix in the palette.</summary>
    public uint Joint3;

    /// <summary>The four matrices' weights.</summary>
    public Vector4 Weights;

    /// <summary>This vertex's delta for its first target; the next target's is <see cref="Stride"/> further on.</summary>
    public uint DeltaStart;

    /// <summary>The number of morph targets.</summary>
    public uint Targets;

    /// <summary>The first target's weight in <see cref="ScenePose.WeightsNow"/>.</summary>
    public uint WeightStart;

    /// <summary>The distance between two targets' deltas of one vertex.</summary>
    public uint Stride;
}

/// <summary>
/// A scene's pose as a GPU computes it: the vertices without any target applied, each vertex's matrices and deltas, and
/// per pose only a palette of matrices and the targets' weights. A skinned vertex blends its joints' matrices; a rigid
/// one has its instance's. What the CPU still needs of a pose (bounds, the order of blended triangles) it computes for
/// the few vertices asked for (<see cref="Posed"/>).
/// </summary>
public sealed class ScenePose
{
    internal ScenePose(int vertices)
    {
        Positions = new Vector3[vertices];
        Normals = new Vector3[vertices];
        Tangents = new Vector4[vertices];
        Vertices = new ScenePoseVertex[vertices];
    }

    /// <summary>The vertices' positions before targets and matrices.</summary>
    public Vector3[] Positions { get; }

    /// <summary>The vertices' normals before targets and matrices.</summary>
    public Vector3[] Normals { get; }

    /// <summary>The vertices' tangents before matrices; targets do not move them on the GPU.</summary>
    public Vector4[] Tangents { get; }

    /// <summary>Each vertex's matrices and deltas.</summary>
    public ScenePoseVertex[] Vertices { get; }

    /// <summary>Six floats per target and vertex: the position's delta, then the normal's.</summary>
    public float[] Deltas { get; internal set; } = [];

    /// <summary>The matrices of the last <see cref="Update"/>: every skin's joints, then one per rigid instance.</summary>
    public Matrix4x4[] Palette { get; internal set; } = [];

    /// <summary>The targets' weights of the last <see cref="Update"/>.</summary>
    public float[] WeightsNow { get; internal set; } = [];

    internal int SkinCount { get; set; }
    internal ModelSkin[] Skins { get; set; } = [];
    internal int[] SkinStart { get; set; } = [];
    internal (int Node, Matrix4x4 RestInverse)[] Rigid { get; set; } = [];
    internal int RigidStart { get; set; }
    internal (int Mesh, float[] AtRest)[] Meshes { get; set; } = [];

    /// <summary>Brings the palette and the weights to a pose: the only work a frame costs the CPU.</summary>
    /// <param name="world">One transform per node of the model.</param>
    /// <param name="morphs">The meshes' target weights, or null for their rest weights.</param>
    public void Update(ReadOnlySpan<Matrix4x4> world, ModelMorphWeights? morphs)
    {
        for (int s = 0; s < SkinCount; s++)
            ModelPose.JointMatrices(Skins[s], world, Palette.AsSpan(SkinStart[s], Skins[s].Joints.Count));
        for (int r = 0; r < Rigid.Length; r++)
            Palette[RigidStart + r] = Rigid[r].RestInverse * world[Rigid[r].Node];
        int at = 0;
        foreach ((int mesh, float[] rest) in Meshes)
        {
            ReadOnlySpan<float> weights = morphs?[mesh] ?? rest;
            for (int t = 0; t < rest.Length; t++)
                WeightsNow[at++] = t < weights.Length ? weights[t] : 0;
        }
    }

    /// <summary>Where the last <see cref="Update"/> puts a vertex, computed as the GPU does.</summary>
    /// <param name="vertex">The vertex's index.</param>
    /// <returns>Its position in the model's space.</returns>
    public Vector3 Posed(int vertex)
    {
        ScenePoseVertex v = Vertices[vertex];
        Vector3 p = Positions[vertex];
        for (uint t = 0; t < v.Targets; t++)
        {
            float w = WeightsNow[v.WeightStart + t];
            if (w == 0)
                continue;
            uint d = (v.DeltaStart + (t * v.Stride)) * 6;
            p += new Vector3(Deltas[d], Deltas[d + 1], Deltas[d + 2]) * w;
        }

        Matrix4x4 blend =
            (Palette[v.Joint0] * v.Weights.X)
            + (Palette[v.Joint1] * v.Weights.Y)
            + (Palette[v.Joint2] * v.Weights.Z)
            + (Palette[v.Joint3] * v.Weights.W);
        return Vector3.Transform(p, blend);
    }
}
