using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>Moves a <see cref="PolygonMesh"/> as a whole.</summary>
[Experimental("DRMODEL001")]
internal static class PolygonPlacing
{
    public static PolygonMesh Turn(PolygonMesh mesh, TurnStep step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        (double sin, double cos) = Math.SinCos(double.DegreesToRadians(step.Degrees));
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)double.DegreesToRadians(step.Degrees));
        return mesh.With(
            normals: Each(mesh.Normals, Turned, cancellationToken),
            points: Each(mesh.Points, Turned, cancellationToken),
            nodes: [.. mesh.Nodes.Select(node => node with { Place = Turned(node.Place), Turn = turn * node.Turn })]
        );

        Vector3 Turned(Vector3 v) => new((float)((v.X * cos) - (v.Y * sin)), (float)((v.X * sin) + (v.Y * cos)), v.Z);
    }

    public static PolygonMesh Place(PolygonMesh mesh, PlaceStep step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        (Vector3 from, Vector3 to) = mesh.Bounds();
        double scale = step.Height / ((double)to.Z - from.Z);
        if (!double.IsFinite(scale))
            throw new MalformedFileException("the mesh is flat, so it cannot be given a height");
        double middleX = ((double)from.X + to.X) / 2;
        double middleY = ((double)from.Y + to.Y) / 2;
        return mesh.With(
            points: Each(mesh.Points, Placed, cancellationToken),
            nodes: [.. mesh.Nodes.Select(node => node with { Place = Placed(node.Place), Scale = (float)(node.Scale * scale) })]
        );

        Vector3 Placed(Vector3 v) =>
            new((float)((v.X - middleX) * scale), (float)((v.Y - middleY) * scale), (float)(((double)v.Z - from.Z) * scale));
    }

    private static Vector3[] Each(
        ReadOnlyMemory<Vector3> values,
        Func<Vector3, Vector3> change,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var changed = new Vector3[values.Length];
        for (int i = 0; i < changed.Length; i++)
            changed[i] = change(values.Span[i]);
        return changed;
    }
}
