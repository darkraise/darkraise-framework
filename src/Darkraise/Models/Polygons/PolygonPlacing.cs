using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>Moves a <see cref="PolygonMesh"/> as a whole.</summary>
[Experimental("DRMODEL001")]
internal static class PolygonPlacing
{
    // A mesh lower than this share of its longest side is flat, and its height what turning it left over in single precision.
    private const double LeastHeight = 1e-6;

    public static PolygonMesh Turn(PolygonMesh mesh, TurnStep step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        (double sin, double cos) = Math.SinCos(double.DegreesToRadians(step.Degrees));
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)double.DegreesToRadians(step.Degrees));
        return mesh.With(
            normals: Each(mesh.Normals, Turned, cancellationToken),
            points: Each(mesh.Points, Turned, cancellationToken),
            nodes: [.. mesh.Nodes.Select(node => node with { Place = Turned(node.Place), Turn = turn * node.Turn })],
            skin: mesh.Skin?.With(bone => bone with { Place = Near(bone), Turn = Quaternion.Normalize(turn * bone.Turn) })
        );

        Vector3 Near(PolygonBone bone)
        {
            Vector3 turned = Turned(bone.Place);
            Vector3 far = Vector3.Abs(turned);
            return MathF.Max(far.X, far.Y) <= PolygonMeshFile.Largest
                ? turned
                : throw new ModelLimitExceededException(
                    $"turned so the bone '{bone.Name}' would lie farther out than {PolygonMeshFile.Largest} metres"
                );
        }

        Vector3 Turned(Vector3 v) => new((float)((v.X * cos) - (v.Y * sin)), (float)((v.X * sin) + (v.Y * cos)), v.Z);
    }

    public static PolygonMesh Place(PolygonMesh mesh, PlaceStep step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        (Vector3 from, Vector3 to) = mesh.Bounds();
        double height = (double)to.Z - from.Z;
        double scale = step.Height / height;
        if (!(height > LeastHeight * mesh.Largest()) || !double.IsFinite(scale))
            throw new MalformedFileException("the mesh is flat, so it cannot be given a height");
        double middleX = ((double)from.X + to.X) / 2;
        double middleY = ((double)from.Y + to.Y) / 2;
        return mesh.With(
            points: Each(mesh.Points, Placed, cancellationToken),
            nodes: [.. mesh.Nodes.Select(node => node with { Place = Placed(node.Place), Scale = Grown(node) })],
            skin: mesh.Skin?.With(bone => bone with { Place = Placed(bone.Place) })
        );

        float Grown(PolygonNode node) =>
            (float)(node.Scale * scale) is var grown && float.IsFinite(grown)
                ? grown
                : throw new ModelLimitExceededException(
                    $"at this height the node {node.Name} would have no size that can be told"
                );

        Vector3 Placed(Vector3 v)
        {
            var placed = new Vector3(
                (float)((v.X - middleX) * scale),
                (float)((v.Y - middleY) * scale),
                (float)(((double)v.Z - from.Z) * scale)
            );
            Vector3 far = Vector3.Abs(placed);
            return MathF.Max(far.X, MathF.Max(far.Y, far.Z)) <= PolygonMeshFile.Largest
                ? placed
                : throw new ModelLimitExceededException(
                    $"at this height the mesh would reach farther out than {PolygonMeshFile.Largest} metres"
                );
        }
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
