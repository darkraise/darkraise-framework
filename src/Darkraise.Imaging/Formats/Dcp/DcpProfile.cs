using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Dcp;

/// <summary>
/// A parsed Adobe camera profile (`.dcp`): the colour data this renderer uses, with the calibration
/// signature, embed policy and copyright a profile also carries deliberately left unread.
/// </summary>
/// <remarks>
/// Matrices are nine floats in row-major order rather than <c>Matrix3</c> because illuminant
/// interpolation reads and writes individual components, which <c>Matrix3</c> keeps private by
/// design. They are exposed as the reader built them, with no defensive copy, so a caller MUST NOT
/// mutate them: an instance can be handed to several consumers, and a write through one of these
/// arrays would change what every other consumer renders. NOTE: nothing caches a parsed profile. That
/// is deliberate and cheap: <c>DevelopCompositeProvider</c> memoises the resolved colour source per
/// profile identity, so a slider scrub never re-resolves, and resolution runs once at BeginDevelop,
/// once per commit, once on a `.dfp` open, plus one Select per listed profile. Each of those already
/// reads the whole file and hashes it before parsing, next to which decoding the tables is noise. The
/// no-mutation rule above is about SHARING WITHIN a compile, which is real regardless. A
/// single-illuminant profile leaves <paramref name="ColorMatrix2"/> null; the forward matrices are
/// optional in the DNG specification and absent from many profiles.
/// </remarks>
/// <param name="Illuminant1">An EXIF light-source code; Adobe uses 17 (Standard A) and 21 (D65).</param>
/// <param name="ToneCurve">Empty when the profile carries no ProfileToneCurve tag.</param>
/// <param name="ProfileName">The profile's ProfileName tag.</param>
/// <param name="UniqueCameraModel">The camera the profile is for.</param>
/// <param name="Illuminant2">The second illuminant's EXIF light-source code, 0 for a single-illuminant profile.</param>
/// <param name="ColorMatrix1">The XYZ-to-camera matrix under the first illuminant, row major.</param>
/// <param name="ColorMatrix2">The XYZ-to-camera matrix under the second illuminant; null for a single-illuminant profile.</param>
/// <param name="ForwardMatrix1">The camera-to-XYZ forward matrix under the first illuminant, when present.</param>
/// <param name="ForwardMatrix2">The camera-to-XYZ forward matrix under the second illuminant, when present.</param>
/// <param name="HueSatMap1">The HueSatMap table under the first illuminant, when present.</param>
/// <param name="HueSatMap2">The HueSatMap table under the second illuminant, when present.</param>
/// <param name="LookTable">The LookTable, when present.</param>
public sealed record DcpProfile(
    string ProfileName,
    string UniqueCameraModel,
    int Illuminant1,
    int Illuminant2,
    float[] ColorMatrix1,
    float[]? ColorMatrix2,
    float[]? ForwardMatrix1,
    float[]? ForwardMatrix2,
    ImmutableArray<PointD> ToneCurve,
    DcpColorTable? HueSatMap1 = null,
    DcpColorTable? HueSatMap2 = null,
    DcpColorTable? LookTable = null
)
{
    /// <summary>
    /// True only when both calibration illuminants resolve to a known, distinct temperature and a
    /// second colour matrix is present -- the sole condition under which <see cref="ColorMatrixAt"/>
    /// and <see cref="ForwardMatrixAt"/> interpolate at all. A profile Adobe did not calibrate this way
    /// (an unrecognised illuminant code, two codes that resolve to the same temperature, or no second
    /// matrix) is single-illuminant: every temperature takes illuminant 1's matrix unchanged.
    /// </summary>
    public bool IsDualIlluminant =>
        ColorMatrix2 is not null
        && DcpIlluminant.TemperatureFor(Illuminant1) is double t1
        && DcpIlluminant.TemperatureFor(Illuminant2) is double t2
        && t1 != t2;

    /// <summary>
    /// The colour matrix at <paramref name="temperatureK"/>: linearly interpolated between
    /// <see cref="ColorMatrix1"/> and <see cref="ColorMatrix2"/> in reciprocal temperature when
    /// <see cref="IsDualIlluminant"/>, and <see cref="ColorMatrix1"/> unchanged otherwise.
    /// </summary>
    public float[] ColorMatrixAt(double temperatureK) => InterpolatedAt(ColorMatrix1, ColorMatrix2, temperatureK);

    /// <summary>
    /// The forward matrix at <paramref name="temperatureK"/>, interpolated the same way as
    /// <see cref="ColorMatrixAt"/> and independently of it: Adobe fits the forward and colour matrices
    /// separately, so this never derives one from the other. Null when the profile carries no
    /// <see cref="ForwardMatrix1"/> at all -- the DNG specification makes the forward matrices
    /// optional, and many profiles omit them.
    /// </summary>
    public float[]? ForwardMatrixAt(double temperatureK) =>
        ForwardMatrix1 is null ? null : InterpolatedAt(ForwardMatrix1, ForwardMatrix2, temperatureK);

    /// <summary>
    /// The hue/saturation/value mapping table at <paramref name="temperatureK"/>, blended between
    /// <see cref="HueSatMap1"/> and <see cref="HueSatMap2"/> on the SAME weight and at the SAME
    /// temperature the matrices use — the specification requires the tables to interpolate "in the
    /// same way that color calibration tags are interpolated", and sharing
    /// <see cref="WeightAt"/>'s weight is how that is guaranteed rather than merely intended.
    ///
    /// <para>Null when the profile carries no table at all. A single table is returned unchanged at
    /// every temperature, which is the specification's own rule: one table "is used regardless of the
    /// selected white balance". So is a profile that is not dual-illuminant — an unrecognised
    /// illuminant code, two codes at the same temperature, or no second colour matrix — because
    /// <see cref="WeightAt"/> dereferences a nullable temperature and is only safe behind that gate.</para>
    ///
    /// <para>Allocates a blended table per call, so callers resolve it ONCE per compile and never per
    /// pixel.</para>
    /// </summary>
    public DcpColorTable? HueSatMapAt(double temperatureK)
    {
        if (HueSatMap1 is not { } first)
            return null;
        if (HueSatMap2 is not { } second || !IsDualIlluminant)
            return first;
        return DcpColorTable.Blend(first, second, WeightAt(temperatureK));
    }

    // Shared by ColorMatrixAt and ForwardMatrixAt so the two matrix pairs interpolate with the exact
    // same weight at the exact same temperature, as Adobe's renderer does, rather than through two
    // independently-drifting implementations. A single-illuminant pair (matrix2 null, or the profile
    // overall not dual-illuminant) returns matrix1 as-is -- like the constructor parameters, this MUST
    // NOT be mutated by the caller.
    private float[] InterpolatedAt(float[] matrix1, float[]? matrix2, double temperatureK)
    {
        if (matrix2 is null || !IsDualIlluminant)
        {
            return matrix1;
        }

        double weight = WeightAt(temperatureK);
        var result = new float[matrix1.Length];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = (float)((weight * matrix1[i]) + ((1.0 - weight) * matrix2[i]));
        }
        return result;
    }

    /// <summary>
    /// Adobe interpolates linearly in RECIPROCAL colour temperature, which is why a profile calibrated
    /// at 2850 K and 6500 K weights its midpoint near 3970 K rather than 4675 K. The weight runs from
    /// 1 at illuminant 1 to 0 at illuminant 2 and is clamped, so a temperature outside the pair takes
    /// the nearer matrix unchanged rather than extrapolating into coefficients Adobe never fitted.
    /// </summary>
    private double WeightAt(double temperatureK)
    {
        double t1 = DcpIlluminant.TemperatureFor(Illuminant1)!.Value;
        double t2 = DcpIlluminant.TemperatureFor(Illuminant2)!.Value;
        double r = 1.0 / temperatureK;
        double r1 = 1.0 / t1;
        double r2 = 1.0 / t2;
        return Math.Clamp((r - r2) / (r1 - r2), 0.0, 1.0);
    }
}
