using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Where a raw frame's colour comes from: the camera's own embedded matrix, or an Adobe camera
/// profile chosen for it. Two questions, one per matrix the pipeline needs -- the one that reads a
/// neutral back as a temperature, and the one that carries balanced camera pixels into XYZ.
/// </summary>
/// <remarks>
/// ⚠ <see cref="CameraToXyzAt"/> returns BALANCED camera to XYZ.
/// <c>CompiledDevelopPlan.Transform</c> multiplies the camera gains BEFORE this matrix, so the matrix
/// must not carry a white-balance diagonal of its own. The DNG SDK's rendering matrix
/// (<c>ForwardMatrix · diag(1/neutral) · cameraRGB</c>) folds one in because ITS input is unbalanced;
/// composing it that way here balances the picture twice, which is the defect v0.20 shipped and v0.21
/// had to fix. <c>ABalancedNeutral_StaysNeutral_ThroughEitherSource</c> is the guard, and
/// <c>FoldingTheDiagonalIntoTheMatrix_LandsFarFromNeutral</c> proves the guard can see the mistake.
/// </remarks>
internal abstract record CameraColorSource
{
    /// <summary>
    /// What this source is, for cache keys and for a rendered frame to say where its colour came
    /// from: the literal <c>"embedded"</c>, or the profile's content hash.
    /// </summary>
    public abstract string Identity { get; }

    /// <summary>
    /// The body these pixels were captured by. On the base rather than on each case because As-Shot
    /// renders through the file's OWN recorded multipliers whichever source is active -- a profile
    /// replaces the matrix, never the gains -- so the compiled plan needs the body regardless of which
    /// case it holds.
    /// </summary>
    /// <remarks>
    /// The <c>init</c> accessor is not a feature: each case declares <c>Camera</c> as a positional
    /// record parameter, and a record's synthesized property is <c>get; init;</c>, so an abstract
    /// member it overrides has to offer both halves.
    /// </remarks>
    public abstract RawCameraColor Camera { get; init; }

    /// <summary>
    /// XYZ to camera at <paramref name="temperatureK"/>, the matrix the neutral read inverts. Left
    /// UNADAPTED: the DNG specification's neutral calculation multiplies the colour matrix by the
    /// scene illuminant's own XYZ, not by a D50-relative one, and <c>RawColorMath.ReadingFor</c> feeds
    /// it exactly that from the Robertson locus.
    /// </summary>
    public abstract Matrix3 XyzToCameraAt(double temperatureK);

    /// <summary>
    /// Balanced camera to XYZ (D65) at <paramref name="temperatureK"/>. <paramref name="neutral"/> is
    /// the plan's gains, and only the profile-without-a-forward-matrix case reads it -- the other two
    /// already expect balanced input.
    /// </summary>
    public abstract Matrix3 CameraToXyzAt(double temperatureK, (float R, float G, float B) neutral);

    // A DcpProfile carries its matrices as nine row-major floats because interpolation reads
    // individual components, which Matrix3 keeps private. This is the one place they become a matrix.
    private protected static Matrix3 MatrixFrom(float[] m) =>
        new(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8]);
}

/// <summary>
/// The camera's own colour, as LibRaw reports it -- what every raw frame rendered before profiles
/// existed. Temperature-independent: a single embedded matrix is all the file offers.
/// </summary>
internal sealed record EmbeddedCameraColor(RawCameraColor Camera) : CameraColorSource
{
    public override string Identity => "embedded";

    public override Matrix3 XyzToCameraAt(double temperatureK) => RawColorMath.XyzToCamera(Camera);

    /// <summary>
    /// v0.21's matrix, unchanged. NOT <c>XyzToCameraAt(t).Inverse()</c>: that equals this scaled by
    /// <c>diag(pre_mul / green)</c>, which after the plan's gains scales red by about 2.83 and blue by
    /// 1.50 -- a heavy red-magenta cast. <c>TheEmbeddedSource_IsNotTheInverseOfXyzToCamera</c> names
    /// that spelling so the choice cannot be quietly reversed.
    /// </summary>
    public override Matrix3 CameraToXyzAt(
        double temperatureK,
        (float R, float G, float B) neutral
    ) => RawColorMath.CameraToXyz(Camera);
}

/// <summary>
/// An Adobe camera profile's colour, interpolated at the temperature asked for.
/// <paramref name="Camera"/> is kept because the profile replaces the camera's colour, not its
/// pixels, and a consumer that has the source still needs the body it belongs to.
/// </summary>
internal sealed record ProfileCameraColor(
    RawCameraColor Camera,
    DcpProfile Profile,
    string ContentHash
) : CameraColorSource
{
    public override string Identity => ContentHash;

    public override Matrix3 XyzToCameraAt(double temperatureK) =>
        MatrixFrom(Profile.ColorMatrixAt(temperatureK));

    /// <summary>
    /// Two paths, both landing on XYZ D65.
    ///
    /// <para>A profile WITH a forward matrix uses it alone: the DNG specification defines it as
    /// white-balanced camera to XYZ D50, which is already what this method must return, so no
    /// diagonal joins it. A profile WITHOUT one inverts the colour matrix instead, and there the
    /// diagonal UNDOES the plan's gains -- the specification's inverse-matrix path expects unbalanced
    /// camera values, so a balanced pixel must be divided back down before it enters.</para>
    ///
    /// <para>⚠ The D50 adaptation is not optional and its absence is silent: both paths produce XYZ
    /// D50 while <c>Matrix3.ProPhotoToXyz</c> makes this pipeline D65-referenced, and skipping the
    /// adaptation puts a strong yellow cast on every neutral (applying it twice turns them blue).</para>
    /// </summary>
    public override Matrix3 CameraToXyzAt(double temperatureK, (float R, float G, float B) neutral)
    {
        if (Profile.ForwardMatrixAt(temperatureK) is { } forward)
        {
            return Matrix3.BradfordD50ToD65.Multiply(MatrixFrom(forward));
        }

        // ⚠ LIMIT, and this branch is NOT general. Composing a FIXED D50-to-D65 adaptation after
        // inverse(ColorMatrix) maps a balanced neutral to the adapted SCENE white, which equals D65
        // only when the scene white is itself D50. A warmer capture lands progressively further off:
        // this camera's as-shot white already lands at (0.3391, 0.3703) rather than D65's
        // (0.3127, 0.3290), and a Standard-A capture lands near (0.4194, 0.3943) -- outside the band
        // ABalancedNeutral_StaysNeutral_ThroughAProfileWithNoForwardMatrix itself allows. The correct
        // general form is the DNG SDK's: build a white map from the RECOVERED scene white to the
        // connection space's white rather than assuming a fixed pair. Every Adobe profile carries
        // forward matrices, so nothing this version can open reaches here; that is why the fixed
        // adaptation was specified and why it stands, not evidence that it is right for all inputs.
        var unbalance = new Matrix3(
            1f / neutral.R,
            0,
            0,
            0,
            1f / neutral.G,
            0,
            0,
            0,
            1f / neutral.B
        );
        return Matrix3
            .BradfordD50ToD65.Multiply(MatrixFrom(Profile.ColorMatrixAt(temperatureK)).Inverse())
            .Multiply(unbalance);
    }
}

internal static class DevelopColorSource
{
    /// <summary>
    /// The colour a set of develop parameters actually renders through, and the ONE definition of it:
    /// the panel's reading, the preview provider's plan and the commit all ask here, so a document
    /// cannot be displayed at one illuminant and baked at another.
    ///
    /// <para>An identity that does not resolve falls back to the camera's own matrix rather than
    /// failing. That is the missing-profile case -- a document developed on a machine that has the
    /// profile, opened on one that does not -- and the picture must still open. The caller that reads
    /// a file raises <c>ImportWarningKind.CameraProfileMissing</c> so the fallback is not silent.</para>
    /// </summary>
    internal static CameraColorSource? For(
        RawCameraColor? camera,
        DevelopParameters parameters,
        ICameraProfileResolver? profiles
    )
    {
        if (camera is not { } body)
            return null;
        if (
            parameters.CameraProfileId is { Length: > 0 } id
            && profiles?.Resolve(id, parameters.CameraProfileBytes, body.Make, body.Model)
                is { } chosen
        )
            return new ProfileCameraColor(body, chosen.Profile, id);
        return new EmbeddedCameraColor(body);
    }

    /// <summary>The same question asked of a develop source: only a raw file has a camera to ask
    /// about, and a rendered capture has no camera colour at all.</summary>
    internal static CameraColorSource? For(
        DevelopSource source,
        DevelopParameters parameters,
        ICameraProfileResolver? profiles
    ) => For((source as RawFileSource)?.Camera, parameters, profiles);
}
