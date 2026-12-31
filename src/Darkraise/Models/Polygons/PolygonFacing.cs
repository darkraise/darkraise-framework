using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Polygons;

/// <summary>Turns the faces of a <see cref="PolygonMesh"/> to where they are seen from.</summary>
[Experimental("DRMODEL001")]
internal static class PolygonFacing
{
    // A piece with more faces than so many for each edge in the open is a body with a hole, and no sheet.
    private const int FacesOfAnOpenEdge = 100;

    /// <summary>
    /// The faces of each piece agree with each other, on the side most of it had. An open one stays so, for it has no outside.
    /// A closed one that looks inwards is turned, unless it is the wall of a hollow in another piece. Where the faces cannot
    /// all agree, a piece stays as it was when that has less surface inwards.
    /// </summary>
    public static PolygonMesh TurnOut(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Check();
        List<Neighbour>[] neighbours = Neighbours(mesh, out int[] open, cancellationToken);
        (List<int> cut, List<int> faceOf) = PolygonMesh.Triangles(mesh, cancellationToken);
        ILookup<int, int> trianglesOf = Enumerable.Range(0, faceOf.Count).ToLookup(t => faceOf[t]);
        double[] areas = Areas(mesh, cut, faceOf);

        Lazy<MeshSurfaceIndex> whole = new(() =>
            MeshSurfaceIndex.Build(mesh.Points, cut.Select(corner => (uint)mesh.Corners.Span[corner]).ToArray())
        );
        bool[] turned = new bool[neighbours.Length];
        bool[] seen = new bool[neighbours.Length];
        var piece = new List<int>();
        for (int start = 0; start < neighbours.Length; start++)
        {
            if (seen[start])
                continue;
            cancellationToken.ThrowIfCancellationRequested();
            bool isSheet = Agree(start) * (long)FacesOfAnOpenEdge >= piece.Count;
            if (piece.Sum(face => turned[face] ? -areas[face] : areas[face]) < 0)
                TurnPiece();
            if (isSheet)
                continue;

            (double all, double inward) = Inwards(turned);
            if (inward * 2 > all && Inwards(turned, whole.Value).Inward * 2 > all)
            {
                TurnPiece();
                inward = Inwards(turned).Inward;
            }

            if (inward > 0 && piece.Exists(face => turned[face]) && Inwards(null).Inward < inward)
                piece.ForEach(face => turned[face] = false);
        }

        return Turned(mesh, turned);

        // Goes from face to face and turns each so that it agrees with the one it was reached from; counts the open edges.
        int Agree(int start)
        {
            piece.Clear();
            piece.Add(start);
            seen[start] = true;
            int edges = 0;
            for (int i = 0; i < piece.Count; i++)
            {
                int face = piece[i];
                edges += open[face];
                foreach ((int other, bool agrees) in neighbours[face])
                {
                    if (seen[other])
                        continue;
                    seen[other] = true;
                    turned[other] = turned[face] == agrees;
                    piece.Add(other);
                }
            }

            return edges;
        }

        void TurnPiece() => piece.ForEach(face => turned[face] = !turned[face]);

        (double All, double Inward) Inwards(bool[]? turns, MeshSurfaceIndex? among = null)
        {
            var indices = new List<uint>();
            foreach (int face in piece)
            {
                foreach (int t in trianglesOf[face])
                {
                    ReadOnlySpan<int> corners = mesh.Corners.Span;
                    (int a, int b, int c) = (corners[cut[t * 3]], corners[cut[(t * 3) + 1]], corners[cut[(t * 3) + 2]]);
                    indices.AddRange(turns?[face] == true ? [(uint)a, (uint)c, (uint)b] : [(uint)a, (uint)b, (uint)c]);
                }
            }

            return indices.Count == 0 ? (0, 0) : PolygonMeasures.Inwards(mesh.Points, [.. indices], cancellationToken, among);
        }
    }

    /// <summary>A face on the other side of an edge, and whether both are seen from the same side.</summary>
    private readonly record struct Neighbour(int Face, bool Agrees);

    private static List<Neighbour>[] Neighbours(PolygonMesh mesh, out int[] open, CancellationToken cancellationToken)
    {
        ReadOnlySpan<int> corners = mesh.Corners.Span;
        var edges = new Dictionary<(int, int), List<(int Face, bool Forward)>>(corners.Length / 2);
        int first = 0;
        for (int face = 0; face < mesh.Sizes.Length; face++)
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            int size = mesh.Sizes.Span[face];
            for (int i = 0; i < size; i++)
            {
                (int a, int b) = (corners[first + i], corners[first + ((i + 1) % size)]);
                ref var faces = ref CollectionsMarshal.GetValueRefOrAddDefault(edges, a < b ? (a, b) : (b, a), out _);
                (faces ??= new List<(int, bool)>(2)).Add((face, a < b));
            }

            first += size;
        }

        var neighbours = new List<Neighbour>[mesh.Sizes.Length];
        for (int face = 0; face < neighbours.Length; face++)
            neighbours[face] = new List<Neighbour>(3);
        open = new int[neighbours.Length];
        foreach (List<(int Face, bool Forward)> faces in edges.Values)
        {
            if (faces.Count == 1)
                open[faces[0].Face]++;
            if (faces.Count != 2)
                continue;
            bool agrees = faces[0].Forward != faces[1].Forward;
            neighbours[faces[0].Face].Add(new Neighbour(faces[1].Face, agrees));
            neighbours[faces[1].Face].Add(new Neighbour(faces[0].Face, agrees));
        }

        return neighbours;
    }

    private static double[] Areas(PolygonMesh mesh, List<int> cut, List<int> faceOf)
    {
        double[] areas = new double[mesh.Sizes.Length];
        for (int t = 0; t < faceOf.Count; t++)
        {
            Vector3 a = At(t, 0);
            areas[faceOf[t]] += Vector3.Cross(At(t, 1) - a, At(t, 2) - a).Length() / 2;
        }

        return areas;

        Vector3 At(int triangle, int corner) => mesh.Points.Span[mesh.Corners.Span[cut[(triangle * 3) + corner]]];
    }

    private static PolygonMesh Turned(PolygonMesh mesh, bool[] turned)
    {
        if (!turned.Contains(true))
            return mesh;
        var made = new FacesMade(mesh.Corners.Length);
        var normals = new List<Vector3>(mesh.Normals.Length);
        int first = 0;
        for (int face = 0; face < turned.Length; first += mesh.Sizes.Span[face++])
        {
            int[] corners = [.. Enumerable.Range(first, mesh.Sizes.Span[face])];
            if (turned[face])
                Array.Reverse(corners);
            made.Add(corners, face);
            if (mesh.Normals.Length == 0)
                continue;
            foreach (int corner in corners)
                normals.Add(turned[face] ? -mesh.Normals.Span[corner] : mesh.Normals.Span[corner]);
        }

        return made.Of(mesh).With(normals: normals.ToArray());
    }
}
