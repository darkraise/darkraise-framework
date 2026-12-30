using System.Numerics;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Rounds normals to two angles of 16 bits, counted from the mesh's own normal at the point, as modelling programs do that
/// keep edited normals small. Faces that hang together at a point share a normal there; others round it for themselves. A ray that grazes an edge is decided by the last digits of the normal it is turned by, so
/// only with the same rounding does shade come out as such a program would have it.
/// </summary>
/// <remarks>
/// The first angle is the tilt away from the own normal, in steps of the mean angle between that normal and the edges
/// at the point. The second goes round the normal, from the edge the first of these faces leaves by, in steps of the whole
/// turn or, at a border, of the part the faces take up. All of it is reckoned in single precision, on purpose: near a flat
/// tilt the last digit decides which step comes out.
/// </remarks>
internal static class NormalRounding
{
    private const float Steps = short.MaxValue;

    // Two directions whose parts differ by less than this are taken as one, and a turn whose cosine is this near to 1
    // (0.8 degrees) as none.
    private const float Same = 1e-4f;

    /// <summary>The rounded normal of each corner.</summary>
    /// <param name="graph">The faces.</param>
    /// <param name="points">The points.</param>
    /// <param name="normals">The normals to round, one for each point.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static Vector3[] Round(
        FaceGraph graph,
        ReadOnlySpan<Vector3> points,
        ReadOnlySpan<Vector3> normals,
        CancellationToken cancellationToken
    )
    {
        Vector3[] faces = SingleNormals.OfFaces(points, graph.Corners, graph.Sizes, cancellationToken);
        int[] fans = graph.Fans(cancellationToken);
        Way[] ways = Ways(graph);
        // The corner by which a face leaves a point along an edge, for both ends of the edge.
        int[] leaving = new int[graph.EdgeEnds.Count * 2];
        int[] start = [.. fans];
        for (int corner = 0; corner < fans.Length; corner++)
        {
            int edge = graph.Edge[corner];
            if (graph.IsBorder(edge))
                start[fans[corner]] = corner;
            else
                leaving[End(edge, corner)] = corner;
        }

        var rounded = new Vector3[fans.Length];
        var fan = new List<Way>();
        for (int first = 0; first < fans.Length; first++)
        {
            if ((first & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (fans[first] != first)
                continue;
            fan.Clear();
            int corner = start[first];
            bool closed;
            do
            {
                fan.Add(ways[corner]);
                closed = !graph.IsBorder(ways[corner].Coming);
                if (closed)
                    corner = leaving[End(ways[corner].Coming, corner)];
            } while (closed && corner != start[first]);

            int point = graph.Corners[first];
            rounded[first] = Rounded(points, points[point], faces, fan, closed, normals[point]);
        }

        for (int corner = 0; corner < fans.Length; corner++)
            rounded[corner] = rounded[fans[corner]];
        return rounded;

        int End(int edge, int corner) => (edge * 2) + (graph.EdgeEnds[edge].A == graph.Corners[corner] ? 0 : 1);
    }

    private static Vector3 Rounded(
        ReadOnlySpan<Vector3> points,
        Vector3 at,
        Vector3[] faces,
        List<Way> fan,
        bool closed,
        Vector3 wanted
    )
    {
        // The edges of the fan; a closed one ends on the edge it began with, which counts once.
        Vector3 begin = SingleNormals.Unit(points[fan[0].Next] - at);
        Vector3 edge = begin;
        Vector3 own = default;
        float weight = 0;
        foreach (Way way in fan)
        {
            Vector3 next = SingleNormals.Unit(points[way.Previous] - at);
            float angle = SingleNormals.Angle(SingleNormals.Dot(edge, next));
            own += faces[way.Face] * angle;
            weight += angle;
            edge = next;
        }

        // Two sides that hang together all round have none; the caller takes each face's own then.
        if (wanted == default && SingleNormals.CancelsOut(own, weight))
            return default;
        own = SingleNormals.Unit(own);
        wanted = SingleNormals.Unit(wanted);
        Vector3 apart = Vector3.Abs(wanted - own);
        // Where the fans of a point cancel out there is no normal to round, and each keeps its own.
        if (wanted == default || !(MathF.Max(apart.X, MathF.Max(apart.Y, apart.Z)) >= Same))
            return own;

        float mean = SingleNormals.Angle(SingleNormals.Dot(begin, own));
        for (int i = 0; i < fan.Count - (closed ? 1 : 0); i++)
            mean += SingleNormals.Angle(SingleNormals.Dot(SingleNormals.Unit(points[fan[i].Previous] - at), own));
        mean /= fan.Count + (closed ? 0 : 1);
        Vector3 from = Flat(begin, own, SingleNormals.Dot(begin, own));
        Vector3 across = SingleNormals.Unit(SingleNormals.Cross(own, from));
        float whole = closed ? MathF.Tau : Around(Flat(edge, own, SingleNormals.Dot(edge, own)), from, across);
        float cosine = SingleNormals.Dot(own, wanted);
        Vector3 aim = Flat(wanted, own, cosine);
        float tilt = Rounded(SingleNormals.Angle(cosine), mean);
        float turn = SingleNormals.Dot(from, aim) < 1 - Same ? Rounded(Around(aim, from, across), whole) : 0;

        (float sinTilt, float cosTilt) = ((float)Math.Sin(tilt), (float)Math.Cos(tilt));
        (float along, float aside) = (sinTilt * (float)Math.Cos(turn), sinTilt * (float)Math.Sin(turn));
        return new Vector3(
            (own.X * cosTilt) + (from.X * along) + (across.X * aside),
            (own.Y * cosTilt) + (from.Y * along) + (across.Y * aside),
            (own.Z * cosTilt) + (from.Z * along) + (across.Z * aside)
        );
    }

    /// <summary>An angle in steps of a part of the turn, and beyond that part, counted back, in steps of the rest.</summary>
    private static float Rounded(float angle, float part)
    {
        if (angle <= part)
            return part * (Step(angle / part) / Steps);
        float rest = MathF.Tau - part;
        return rest * (-Step((MathF.Tau - angle) / rest) / Steps);
    }

    private static float Step(float share) => MathF.Floor((share * Steps) + 0.5f);

    private static Way[] Ways(FaceGraph graph)
    {
        var ways = new Way[graph.Corners.Length];
        int first = 0;
        for (int face = 0; face < graph.Sizes.Length; first += graph.Sizes[face++])
        {
            int size = graph.Sizes[face];
            for (int i = 0; i < size; i++)
            {
                (int next, int previous) = (first + ((i + 1) % size), first + ((i + size - 1) % size));
                ways[first + i] = new Way(face, graph.Corners[next], graph.Corners[previous], graph.Edge[previous]);
            }
        }

        return ways;
    }

    /// <summary>What is left of a direction beside a normal, with length 1.</summary>
    private static Vector3 Flat(Vector3 way, Vector3 normal, float along) => SingleNormals.Unit(way - (normal * along));

    private static float Around(Vector3 way, Vector3 from, Vector3 across)
    {
        float angle = SingleNormals.Angle(SingleNormals.Dot(from, way));
        return SingleNormals.Dot(across, way) < 0 ? MathF.Tau - angle : angle;
    }

    /// <summary>A corner: its face, the points the face goes on to and comes from there, and the edge it comes by.</summary>
    private readonly record struct Way(int Face, int Next, int Previous, int Coming);
}
