using System.Numerics;

namespace Darkraise.Models.Fbx;

/// <summary>
/// A node's transform as the FBX SDK composes it, for row vectors:
/// <c>Sp⁻¹ · S · Sp · Soff · Rp⁻¹ · Rpost⁻¹ · R · Rpre · Rp · Roff · T</c>, with the geometric transform
/// <c>Sg · Rg · Tg</c> applied to the node's geometry only. Pre- and post-rotation and the rotation order apply when
/// <c>RotationActive</c> is set, as in the SDK; the pre- and post-rotation are always in XYZ order.
/// </summary>
internal static class FbxTransforms
{
    private const float Degrees = MathF.PI / 180;

    /// <summary>The node's local transform and the geometric transform of its geometry.</summary>
    public static (Matrix4x4 Local, Matrix4x4 Geometric) Of(FbxProperties properties) =>
        (Local(properties, null), Geometric(properties));

    /// <summary>The node's static translation, Euler rotation in degrees and scale: the values an animation replaces.</summary>
    public static FbxLocal LocalValues(FbxProperties properties) =>
        new(
            properties.Vector("Lcl Translation", Vector3.Zero),
            properties.Vector("Lcl Rotation", Vector3.Zero),
            properties.Vector("Lcl Scaling", Vector3.One)
        );

    /// <summary>The node's local transform, with <paramref name="values"/> in place of its own when given.</summary>
    public static Matrix4x4 Local(FbxProperties properties, FbxLocal? values)
    {
        (Vector3 translation, Vector3 rotation, Vector3 scale) = values ?? LocalValues(properties);
        bool active = properties.Bool("RotationActive", false);
        Vector3 pre = active ? properties.Vector("PreRotation", Vector3.Zero) : Vector3.Zero;
        Vector3 post = active ? properties.Vector("PostRotation", Vector3.Zero) : Vector3.Zero;
        long order = active ? properties.Integer("RotationOrder", 0) : 0;
        Matrix4x4 rotationOffset = Matrix4x4.CreateTranslation(properties.Vector("RotationOffset", Vector3.Zero));
        Matrix4x4 rotationPivot = Matrix4x4.CreateTranslation(properties.Vector("RotationPivot", Vector3.Zero));
        Matrix4x4 scalingOffset = Matrix4x4.CreateTranslation(properties.Vector("ScalingOffset", Vector3.Zero));
        Matrix4x4 scalingPivot = Matrix4x4.CreateTranslation(properties.Vector("ScalingPivot", Vector3.Zero));

        Matrix4x4 local =
            Inverse(scalingPivot)
            * Matrix4x4.CreateScale(scale)
            * scalingPivot
            * scalingOffset
            * Inverse(rotationPivot)
            * Matrix4x4.Transpose(Euler(post, 0))
            * Euler(rotation, order)
            * Euler(pre, 0)
            * rotationPivot
            * rotationOffset
            * Matrix4x4.CreateTranslation(translation);
        return local;
    }

    private static Matrix4x4 Geometric(FbxProperties properties) =>
        Matrix4x4.CreateScale(properties.Vector("GeometricScaling", Vector3.One))
        * Euler(properties.Vector("GeometricRotation", Vector3.Zero), 0)
        * Matrix4x4.CreateTranslation(properties.Vector("GeometricTranslation", Vector3.Zero));

    /// <summary>
    /// The rotation of Euler angles in degrees, in the FBX rotation order <paramref name="order"/>: 0 XYZ (X applied
    /// first), 1 XZY, 2 YZX, 3 YXZ, 4 ZXY, 5 ZYX; 6, spheric XYZ, is taken as XYZ.
    /// </summary>
    public static Matrix4x4 Euler(Vector3 degrees, long order)
    {
        Matrix4x4 x = Matrix4x4.CreateRotationX(degrees.X * Degrees);
        Matrix4x4 y = Matrix4x4.CreateRotationY(degrees.Y * Degrees);
        Matrix4x4 z = Matrix4x4.CreateRotationZ(degrees.Z * Degrees);
        return order switch
        {
            1 => x * z * y,
            2 => y * z * x,
            3 => y * x * z,
            4 => z * x * y,
            5 => z * y * x,
            _ => x * y * z,
        };
    }

    /// <summary>
    /// The conversion from the file's axes and unit to Y up, Z front, X right-handed and metres: the file's coordinate
    /// axis becomes X, its up axis Y and its front axis Z, each with its sign, and the unit scale factor (centimetres per
    /// unit) is scaled to metres.
    /// </summary>
    public static Matrix4x4 Conversion(FbxProperties settings)
    {
        int up = Axis(settings.Integer("UpAxis", 1));
        int front = Axis(settings.Integer("FrontAxis", 2));
        int coord = Axis(settings.Integer("CoordAxis", 0));
        // Axes that are not three different ones leave the file's own.
        if (up < 0 || front < 0 || coord < 0 || up == front || up == coord || front == coord)
            (coord, up, front) = (0, 1, 2);

        float unit = (float)(settings.Number("UnitScaleFactor", 1) / 100);
        if (!float.IsFinite(unit) || unit <= 0)
            unit = 0.01f;
        var conversion = new Matrix4x4 { M44 = 1 };
        Set(ref conversion, coord, 0, Sign(settings.Integer("CoordAxisSign", 1)) * unit);
        Set(ref conversion, up, 1, Sign(settings.Integer("UpAxisSign", 1)) * unit);
        Set(ref conversion, front, 2, Sign(settings.Integer("FrontAxisSign", 1)) * unit);
        return conversion;
    }

    /// <summary>The matrix as translation, rotation and scale, when it is exactly one; null when it shears.</summary>
    public static NodeTransform? Decompose(Matrix4x4 matrix)
    {
        if (!Matrix4x4.Decompose(matrix, out Vector3 scale, out Quaternion rotation, out Vector3 translation))
            return null;
        var transform = new NodeTransform(translation, Quaternion.Normalize(rotation), scale);
        Matrix4x4 again = transform.ToMatrix();
        float size = MathF.Max(
            1,
            MathF.Max(MathF.Abs(translation.X), MathF.Max(MathF.Abs(translation.Y), MathF.Abs(translation.Z)))
        );
        for (int row = 0; row < 4; row++)
        {
            for (int column = 0; column < 4; column++)
            {
                float tolerance = row == 3 ? 1e-4f * size : 1e-4f * MathF.Max(1, MathF.Abs(matrix[row, column]));
                if (MathF.Abs(again[row, column] - matrix[row, column]) > tolerance)
                    return null;
            }
        }

        return transform;
    }

    /// <summary>
    /// The matrix as translation, rotation and scale, the nearest when it shears: what an animated node's channels need.
    /// </summary>
    public static NodeTransform DecomposeLoosely(Matrix4x4 matrix)
    {
        if (Decompose(matrix) is { } exact)
            return exact;
        return Matrix4x4.Decompose(matrix, out Vector3 scale, out Quaternion rotation, out Vector3 translation)
            ? new NodeTransform(translation, Quaternion.Normalize(rotation), scale)
            : NodeTransform.Identity with
            {
                Translation = matrix.Translation,
            };
    }

    private static Matrix4x4 Inverse(Matrix4x4 translation) => Matrix4x4.CreateTranslation(-translation.Translation);

    private static int Axis(long value) => value is >= 0 and <= 2 ? (int)value : -1;

    private static float Sign(long value) => value < 0 ? -1 : 1;

    private static void Set(ref Matrix4x4 matrix, int row, int column, float value) => matrix[row, column] = value;
}

/// <summary>A node's translation, Euler rotation in degrees and scale, as its <c>Lcl</c> properties hold them.</summary>
internal readonly record struct FbxLocal(Vector3 Translation, Vector3 Rotation, Vector3 Scale);
