using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Comparing;

/// <summary>
/// What is wrong with the surface of a model's parts. A part is a node with a mesh; points at the same place count as
/// one, so the seam of a texture or a sharp edge is no fault, and neither are two parts that touch.
/// </summary>
[Experimental("DRMODEL001")]
public sealed class MeshFaults
{
    private MeshFaults(IReadOnlyList<MeshFault> all) => All = all;

    /// <summary>Every fault, part by part.</summary>
    public IReadOnlyList<MeshFault> All { get; }

    /// <summary>The number of bad edges: every fault but the triangles without area.</summary>
    public int BadEdges => All.Count(fault => fault.Kind != MeshFaultKind.EmptyTriangle);

    /// <summary>The number of triangles without area.</summary>
    public int EmptyTriangles => All.Count - BadEdges;

    /// <summary>Looks for faults in the parts <paramref name="model"/> draws.</summary>
    /// <param name="model">The model.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The faults.</returns>
    public static MeshFaults Find(Model model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        var faults = new List<MeshFault>();
        Matrix4x4[] world = EditTools.RestWorld(model);
        foreach ((int node, ModelMesh mesh, _) in ModelScene.Instances(model, cancellationToken))
            AddFaults(GreyModel.NameOf(model, node), mesh, Placement.Of(model, node, world), faults, cancellationToken);
        return new MeshFaults(faults);
    }

    private static void AddFaults(
        string part,
        ModelMesh mesh,
        Placement placement,
        List<MeshFault> faults,
        CancellationToken cancellationToken
    )
    {
        var numbers = new Dictionary<Vector3, int>();
        var places = new List<Vector3>();
        var drawn = new List<Vector3>();
        var edges = new List<Edge>();
        foreach (MeshPrimitive primitive in mesh.Primitives)
        {
            ReadOnlySpan<Vector3> positions = primitive.Positions.Span;
            Vector3[] placed = placement.Positions(primitive);
            ReadOnlySpan<uint> indices = primitive.Indices.Span;
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                if (t % 3072 == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                if (indices[t] >= positions.Length || indices[t + 1] >= positions.Length || indices[t + 2] >= positions.Length)
                    continue;
                int a = Number(positions[(int)indices[t]], placed[indices[t]]);
                int b = Number(positions[(int)indices[t + 1]], placed[indices[t + 1]]);
                int c = Number(positions[(int)indices[t + 2]], placed[indices[t + 2]]);
                if (IsEmpty(places[a], places[b], places[c]))
                    faults.Add(new MeshFault(MeshFaultKind.EmptyTriangle, part, (drawn[a] + drawn[b] + drawn[c]) / 3));
                // A triangle folded onto a line between two points closes nothing and opens nothing.
                if (a == b || b == c || c == a)
                    continue;
                edges.Add(new Edge(a, b));
                edges.Add(new Edge(b, c));
                edges.Add(new Edge(c, a));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        edges.Sort();
        for (int from = 0, to; from < edges.Count; from = to)
        {
            to = from + 1;
            int forward = edges[from].IsForward ? 1 : 0;
            for (; to < edges.Count && edges[to].Key == edges[from].Key; to++)
                forward += edges[to].IsForward ? 1 : 0;
            MeshFaultKind? kind = (to - from) switch
            {
                1 => MeshFaultKind.OpenEdge,
                2 => forward == 1 ? null : MeshFaultKind.TurnedNeighbours,
                _ => MeshFaultKind.CrowdedEdge,
            };
            if (kind is MeshFaultKind found)
                faults.Add(new MeshFault(found, part, (drawn[edges[from].Low] + drawn[edges[from].High]) / 2));
        }

        int Number(Vector3 place, Vector3 at)
        {
            if (!numbers.TryGetValue(place, out int number))
            {
                number = places.Count;
                numbers.Add(place, number);
                places.Add(place);
                drawn.Add(at);
            }

            return number;
        }
    }

    /// <summary>Whether the triangle's height over its longest side is nothing next to that side.</summary>
    private static bool IsEmpty(Vector3 a, Vector3 b, Vector3 c)
    {
        float longest = MathF.Max((b - a).LengthSquared(), MathF.Max((c - b).LengthSquared(), (a - c).LengthSquared()));
        return !(Vector3.Cross(b - a, c - a).Length() > longest * 1e-6f);
    }

    private readonly struct Edge(int from, int to) : IComparable<Edge>
    {
        public int Low { get; } = Math.Min(from, to);

        public int High { get; } = Math.Max(from, to);

        public bool IsForward { get; } = from < to;

        public long Key => ((long)Low << 32) | (uint)High;

        public int CompareTo(Edge other) => Key.CompareTo(other.Key);
    }
}

/// <summary>One fault of a part's surface.</summary>
/// <param name="Kind">What is wrong.</param>
/// <param name="Part">The part: the node's name, else the mesh's.</param>
/// <param name="Place">The middle of the edge or triangle, in the model's space; <see cref="ReferenceSet.PlaceOf"/> gives it in dots.</param>
[Experimental("DRMODEL001")]
public readonly record struct MeshFault(MeshFaultKind Kind, string Part, Vector3 Place);

/// <summary>What can be wrong with a surface.</summary>
[Experimental("DRMODEL001")]
public enum MeshFaultKind
{
    /// <summary>An edge of one triangle only: a hole's or a loose sheet's border.</summary>
    OpenEdge,

    /// <summary>An edge of more than two triangles.</summary>
    CrowdedEdge,

    /// <summary>Two neighbours wound against each other: one of them shows its inside.</summary>
    TurnedNeighbours,

    /// <summary>A triangle without area.</summary>
    EmptyTriangle,
}
