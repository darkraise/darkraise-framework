using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// The eight ways the source rectangle can be turned and mirrored before the straighten angle applies,
/// named by their EXIF Orientation values (TIFF tag 274) so the file format can store the number.
/// </summary>
public enum DevelopOrientation : byte
{
    Normal = 1,
    MirrorHorizontal = 2,
    Rotate180 = 3,
    MirrorVertical = 4,
    Transpose = 5,
    Rotate90 = 6,
    Transverse = 7,
    Rotate270 = 8,
}

/// <summary>
/// How the develop source sits on the canvas (D113): an orientation, then a straighten angle about the
/// oriented photograph's centre, then an offset, so <c>G(s) = Rot(O(s) − c) + c + Origin</c>.
/// <para>Held in one normal form, the angle in (−45, 45] with quarter turns folded into the
/// orientation, so two records that describe the same map are equal. Equality, the identity test that
/// picks the file schema (D119) and the renderer's exact path all rely on that.</para>
/// </summary>
public sealed record DevelopGeometry(
    DevelopOrientation Orientation,
    double AngleDegrees,
    PointD Origin
)
{
    // Composing a rotation with its inverse leaves rounding residue; without these snaps a canvas
    // rotated by 90 and back would no longer be identity and would resample on every frame.
    private const double AngleSnap = 1e-7;
    private const double OriginSnap = 1e-6;

    public static DevelopGeometry Identity { get; } =
        new(DevelopOrientation.Normal, 0, new PointD(0, 0));

    public bool IsIdentity => Equals(Identity);

    public static SizeI OrientedSize(DevelopOrientation orientation, SizeI source) =>
        orientation >= DevelopOrientation.Transpose
            ? new SizeI(source.Height, source.Width)
            : source;

    internal static Matrix3x2D OrientationMatrix(DevelopOrientation orientation, SizeI source)
    {
        double w = source.Width,
            h = source.Height;
        return orientation switch
        {
            DevelopOrientation.Normal => Matrix3x2D.Identity,
            DevelopOrientation.MirrorHorizontal => new Matrix3x2D(-1, 0, 0, 1, w, 0),
            DevelopOrientation.Rotate180 => new Matrix3x2D(-1, 0, 0, -1, w, h),
            DevelopOrientation.MirrorVertical => new Matrix3x2D(1, 0, 0, -1, 0, h),
            DevelopOrientation.Transpose => new Matrix3x2D(0, 1, 1, 0, 0, 0),
            DevelopOrientation.Rotate90 => new Matrix3x2D(0, -1, 1, 0, h, 0),
            DevelopOrientation.Transverse => new Matrix3x2D(0, -1, -1, 0, h, w),
            DevelopOrientation.Rotate270 => new Matrix3x2D(0, 1, -1, 0, 0, w),
            _ => throw new ArgumentOutOfRangeException(nameof(orientation)),
        };
    }

    internal Matrix3x2D ToDocument(SizeI source)
    {
        var oriented = OrientedSize(Orientation, source);
        var centre = new PointD(oriented.Width / 2.0, oriented.Height / 2.0);
        return Matrix3x2D.Translation(Origin.X, Origin.Y)
            * Matrix3x2D.Rotation(AngleDegrees * Math.PI / 180.0, centre)
            * OrientationMatrix(Orientation, source);
    }

    /// <summary>The same map between level-<paramref name="level"/> coordinates on both sides: the
    /// linear part is unchanged and the translation shrinks by 2^level.</summary>
    internal Matrix3x2D ToDocumentAtLevel(SizeI source, int level)
    {
        var g = ToDocument(source);
        double k = 1 << level;
        return g with { Tx = g.Tx / k, Ty = g.Ty / k };
    }

    /// <summary>True when every level-<paramref name="level"/> destination pixel is exactly one source
    /// pixel, so the renderer copies instead of resampling (D117).</summary>
    internal bool IsExactAt(SizeI source, int level)
    {
        if (AngleDegrees != 0)
            return false;
        var g = ToDocumentAtLevel(source, level);
        return g.Tx == Math.Floor(g.Tx) && g.Ty == Math.Floor(g.Ty);
    }

    /// <summary>The source rectangle's footprint in the document, snapped outward to whole pixels:
    /// the shape a baked base layer takes (spec §3.4).</summary>
    internal RectI BaseBounds(SizeI source)
    {
        var g = ToDocument(source);
        double w = source.Width,
            h = source.Height;
        var p0 = g.Transform(new PointD(0, 0));
        var p1 = g.Transform(new PointD(w, 0));
        var p2 = g.Transform(new PointD(w, h));
        var p3 = g.Transform(new PointD(0, h));
        double minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
        double minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
        double maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
        double maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
        int x0 = (int)Math.Floor(minX + 1e-9),
            y0 = (int)Math.Floor(minY + 1e-9);
        int x1 = (int)Math.Ceiling(maxX - 1e-9),
            y1 = (int)Math.Ceiling(maxY - 1e-9);
        return new RectI(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0));
    }

    internal DevelopGeometry Then(Matrix3x2D documentMap, SizeI source) =>
        FromMatrix(documentMap * ToDocument(source), source);

    /// <summary>
    /// The normal form of a rigid map from the source to the document. For each orientation O the
    /// remaining linear part <c>L·Oᵀ</c> is tried as a rotation; exactly one of the four with the
    /// right handedness has its angle in (−45, 45].
    /// </summary>
    internal static DevelopGeometry FromMatrix(Matrix3x2D map, SizeI source)
    {
        for (var o = DevelopOrientation.Normal; o <= DevelopOrientation.Rotate270; o++)
        {
            var lo = OrientationMatrix(o, source);
            double r11 = map.M11 * lo.M11 + map.M12 * lo.M12,
                r12 = map.M11 * lo.M21 + map.M12 * lo.M22,
                r21 = map.M21 * lo.M11 + map.M22 * lo.M12,
                r22 = map.M21 * lo.M21 + map.M22 * lo.M22;
            if (
                Math.Abs(r11 - r22) > 1e-9
                || Math.Abs(r12 + r21) > 1e-9
                || Math.Abs(r11 * r11 + r21 * r21 - 1) > 1e-9
            )
                continue;
            double angle = Math.Atan2(r21, r11) * 180.0 / Math.PI;
            if (Math.Abs(angle) < AngleSnap)
                angle = 0;
            if (angle <= -45 + AngleSnap || angle > 45 + AngleSnap)
                continue;
            if (angle > 45)
                angle = 45;
            var shape = new DevelopGeometry(o, angle, new PointD(0, 0)).ToDocument(source);
            return new DevelopGeometry(
                o,
                angle,
                new PointD(Snap(map.Tx - shape.Tx), Snap(map.Ty - shape.Ty))
            );
        }
        throw new ArgumentException(
            "The map is not a rotation, a mirror and a translation, so no geometry describes it.",
            nameof(map)
        );
    }

    private static double Snap(double v)
    {
        double r = Math.Round(v);
        return Math.Abs(v - r) < OriginSnap ? r : v;
    }
}
