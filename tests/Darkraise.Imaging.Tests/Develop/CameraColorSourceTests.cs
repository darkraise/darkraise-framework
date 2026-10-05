using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CameraColorSourceTests
{
    /// <summary>
    /// THE DOUBLE-WHITE-BALANCE GUARD, and the most important assertion in this version. A neutral
    /// camera pixel, balanced by the plan's gains and then carried through the source's matrix, must
    /// land on a neutral in XYZ. Folding the white-balance diagonal into the matrix -- the SDK's
    /// FM.D.cam form, correct for unbalanced input and wrong here -- balances twice and throws the
    /// result far off neutral.
    ///
    /// <para>The balanced neutral is (1, 1, 1), not the gains: the gains are what neutralise a raw
    /// neutral, so a raw neutral times its gains is unity by definition. Feeding the gains in instead
    /// would test a strongly coloured pixel and no correct implementation could satisfy the bounds
    /// below (this camera's gains land y at 0.178).</para>
    /// </summary>
    [Fact]
    public void ABalancedNeutral_StaysNeutral_ThroughEitherSource()
    {
        var camera = RawColorMathTests.SonyCamera();
        var embedded = new EmbeddedCameraColor(camera);
        var profile = new ProfileCameraColor(
            camera,
            DcpReader.Read(DcpTestCorpus.SonyAdobeStandard()),
            "h"
        );
        var gains = RawColorMath.AsShotGains(camera);
        var (kelvin, _) = RawColorMath.ReadingFor(camera);

        foreach (CameraColorSource source in new CameraColorSource[] { embedded, profile })
        {
            // A camera-space neutral, balanced the way the plan balances it.
            source
                .CameraToXyzAt(kelvin, gains)
                .Apply(1f, 1f, 1f, out float x, out float y, out float z);

            // Chromaticity of a neutral is the illuminant's, so x and z relative to y are bounded.
            double sum = x + y + z;
            Assert.InRange(x / sum, 0.25, 0.40);
            Assert.InRange(y / sum, 0.28, 0.40);
        }
    }

    /// <summary>
    /// The same guard for the third case: a profile that carries NO forward matrix, which takes the
    /// inverse-colour-matrix path and is the only one of the three that reads the neutral at all.
    /// The brief's own guard cannot reach it -- the corpus profile has forward matrices -- so without
    /// this the diagonal could be inverted and nothing would notice.
    /// </summary>
    [Fact]
    public void ABalancedNeutral_StaysNeutral_ThroughAProfileWithNoForwardMatrix()
    {
        var camera = RawColorMathTests.SonyCamera();
        var full = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());
        var stripped = full with { ForwardMatrix1 = null, ForwardMatrix2 = null };
        var gains = RawColorMath.AsShotGains(camera);
        var (kelvin, _) = RawColorMath.ReadingFor(camera);

        // Presence before absence: without this the strip could be a no-op on a profile that never
        // had forward matrices, and the case below would silently be the same one tested above.
        Assert.NotNull(full.ForwardMatrixAt(kelvin));
        Assert.Null(stripped.ForwardMatrixAt(kelvin));
        new ProfileCameraColor(camera, stripped, "h")
            .CameraToXyzAt(kelvin, gains)
            .Apply(1f, 1f, 1f, out float x, out float y, out float z);

        double sum = x + y + z;
        Assert.InRange(x / sum, 0.25, 0.40);
        Assert.InRange(y / sum, 0.28, 0.40);
    }

    /// <summary>
    /// SENSITIVITY CONTROL for the guard above, modelling the actual mistake: folding the diagonal into
    /// the matrix. Without this the guard could pass on a tolerance wide enough to admit the bug.
    ///
    /// <para>The distance is measured over BOTH chromaticity coordinates. Double-balancing this camera
    /// moves x by only 0.0125 -- inside any tolerance the guard could reasonably use -- while it moves
    /// y by 0.151. An x-only control would report the guard blind when it is not.</para>
    /// </summary>
    [Fact]
    public void FoldingTheDiagonalIntoTheMatrix_LandsFarFromNeutral()
    {
        var camera = RawColorMathTests.SonyCamera();
        var gains = RawColorMath.AsShotGains(camera);
        var (kelvin, _) = RawColorMath.ReadingFor(camera);
        var correct = new EmbeddedCameraColor(camera).CameraToXyzAt(kelvin, gains);
        var doubled = correct.Multiply(new Matrix3(gains.R, 0, 0, 0, gains.G, 0, 0, 0, gains.B));

        correct.Apply(1f, 1f, 1f, out float x1, out float y1, out float z1);
        doubled.Apply(1f, 1f, 1f, out float x2, out float y2, out float z2);

        double s1 = x1 + y1 + z1;
        double s2 = x2 + y2 + z2;
        double moved = Math.Sqrt(
            Math.Pow((x1 / s1) - (x2 / s2), 2) + Math.Pow((y1 / s1) - (y2 / s2), 2)
        );
        Assert.True(
            moved > 0.05,
            $"double-balancing moved chromaticity only {moved:F4}; the guard cannot see it"
        );
    }

    [Fact]
    public void TheEmbeddedSource_IsExactlyV021sMatrix()
    {
        var camera = RawColorMathTests.SonyCamera();

        var viaSource = new EmbeddedCameraColor(camera).CameraToXyzAt(5000, (1f, 1f, 1f));
        var direct = RawColorMath.CameraToXyz(camera);

        AssertMatricesClose(direct, viaSource, 1e-6f);
    }

    /// <summary>
    /// The embedded source must NOT be inverse(XyzToCamera): that equals CameraToXyz scaled by
    /// pre_mul/green, which after the plan's own gains scales red by about 2.8 and blue by 1.5 -- a
    /// heavy red-magenta cast. The assertion above pins the right matrix; this names the wrong one, so
    /// the file records which of the two plausible spellings was chosen and why.
    /// </summary>
    [Fact]
    public void TheEmbeddedSource_IsNotTheInverseOfXyzToCamera()
    {
        var camera = RawColorMathTests.SonyCamera();

        var viaSource = new EmbeddedCameraColor(camera).CameraToXyzAt(5000, (1f, 1f, 1f));

        AssertMatricesApart(RawColorMath.XyzToCamera(camera).Inverse(), viaSource, 1e-3f);
    }

    [Fact]
    public void AProfilesMatrix_DiffersFromTheEmbeddedOne()
    {
        // PRESENCE CONTROL for every "the profile applied" assertion downstream: if these were equal,
        // selecting a profile could do nothing and every such test would still pass.
        var camera = RawColorMathTests.SonyCamera();
        var profile = new ProfileCameraColor(
            camera,
            DcpReader.Read(DcpTestCorpus.SonyAdobeStandard()),
            "h"
        );

        var a = new EmbeddedCameraColor(camera).CameraToXyzAt(5000, (1f, 1f, 1f));
        var b = profile.CameraToXyzAt(5000, (1f, 1f, 1f));

        AssertMatricesApart(a, b, 1e-3f);
    }

    /// <summary>
    /// The D50 adaptation is not optional: the ForwardMatrix yields XYZ D50 while this pipeline is
    /// D65-referenced. Omitting it moves a D50 white's Z by about 0.26 -- a strong yellow cast on
    /// every neutral.
    /// </summary>
    [Fact]
    public void OmittingTheD50Adaptation_MovesNeutralsVisibly()
    {
        var camera = RawColorMathTests.SonyCamera();
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());
        var adapted = new ProfileCameraColor(camera, profile, "h").CameraToXyzAt(
            6500,
            (1f, 1f, 1f)
        );
        var unadapted = MatrixFrom(profile.ForwardMatrixAt(6500)!); // no BradfordD50ToD65

        adapted.Apply(1f, 1f, 1f, out _, out _, out float z1);
        unadapted.Apply(1f, 1f, 1f, out _, out _, out float z2);

        Assert.True(
            Math.Abs(z1 - z2) > 0.05f,
            $"adaptation changed Z by only {Math.Abs(z1 - z2):F4}; it is probably not being applied"
        );
    }

    /// <summary>
    /// A dual-illuminant profile's matrix must actually depend on the temperature it is asked for,
    /// which is the whole point of Task 4 reaching this far. Equal matrices here would mean the
    /// source evaluated the profile at some fixed temperature of its own.
    /// </summary>
    [Fact]
    public void AProfilesMatrix_MovesWithTemperature()
    {
        var camera = RawColorMathTests.SonyCamera();
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());
        Assert.True(profile.IsDualIlluminant);
        var source = new ProfileCameraColor(camera, profile, "h");

        AssertMatricesApart(
            source.CameraToXyzAt(2850, (1f, 1f, 1f)),
            source.CameraToXyzAt(6500, (1f, 1f, 1f)),
            1e-3f
        );
        AssertMatricesApart(source.XyzToCameraAt(2850), source.XyzToCameraAt(6500), 1e-3f);
    }

    /// <summary>
    /// A profile's XYZ-to-camera matrix is the interpolated colour matrix and NOTHING ELSE -- in
    /// particular no chromatic adaptation, because the DNG neutral calculation multiplies the colour
    /// matrix by the scene illuminant's own XYZ rather than a D50-relative one, and that is exactly
    /// what RawColorMath.ReadingFor feeds it from the Robertson locus.
    ///
    /// <para>Component-wise, not "the two differ": a spuriously adapted matrix still moves with
    /// temperature and still differs from the embedded one, so every other assertion in this file
    /// survives it. That silence is the same shape as the defect this whole type exists to prevent.
    /// </para>
    /// </summary>
    [Fact]
    public void AProfilesXyzToCamera_IsTheColourMatrixUnadapted()
    {
        var camera = RawColorMathTests.SonyCamera();
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());
        var source = new ProfileCameraColor(camera, profile, "h");

        foreach (double kelvin in new[] { 2850.0, 5000.0, 6500.0 })
        {
            AssertMatricesClose(
                MatrixFrom(profile.ColorMatrixAt(kelvin)),
                source.XyzToCameraAt(kelvin),
                1e-6f
            );
        }
    }

    [Fact]
    public void EachSource_NamesItself()
    {
        var camera = RawColorMathTests.SonyCamera();
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());

        Assert.Equal("embedded", new EmbeddedCameraColor(camera).Identity);
        Assert.Equal("abc123", new ProfileCameraColor(camera, profile, "abc123").Identity);
    }

    /// <summary>
    /// The embedded source has no profile to interpolate, so its XYZ-to-camera matrix is the one
    /// v0.21 already derived and does not move with temperature.
    /// </summary>
    [Fact]
    public void TheEmbeddedSourcesXyzToCamera_IsV021sAndTemperatureIndependent()
    {
        var camera = RawColorMathTests.SonyCamera();
        var source = new EmbeddedCameraColor(camera);

        AssertMatricesClose(RawColorMath.XyzToCamera(camera), source.XyzToCameraAt(2850), 1e-6f);
        AssertMatricesClose(source.XyzToCameraAt(2850), source.XyzToCameraAt(9000), 1e-6f);
    }

    /// <summary>
    /// The guard's bands say "somewhere near a neutral"; this says WHICH neutral. Both are needed:
    /// the bands are wide enough to admit a D50 white (0.3457, 0.3585) and a twice-adapted one, so
    /// omitting the Bradford adaptation and applying it twice both survive them and only this fails.
    ///
    /// <para>The two sources here are the ones whose definition pins the answer: the embedded matrix
    /// is D65-referenced by construction, and a forward matrix maps its reference neutral to the D50
    /// white this then adapts. The third case, a profile with no forward matrix, is deliberately
    /// absent -- it lands at a measured (0.3391, 0.3703), which is 0.049 from D65 and only 0.03 inside
    /// the guard's own 0.40 ceiling on y. That offset is not something this code chooses: it is where
    /// the camera's as-shot gains, the profile's own camera neutral and the fixed D50 adaptation
    /// disagree (see CameraToXyzAt's own warning on that branch). The wide-band guard covers it.</para>
    /// </summary>
    [Fact]
    public void EverySourcesBalancedNeutral_LandsOnD65White()
    {
        const double whiteX = 0.3127;
        const double whiteY = 0.3290;
        var camera = RawColorMathTests.SonyCamera();
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());
        var gains = RawColorMath.AsShotGains(camera);
        var (kelvin, _) = RawColorMath.ReadingFor(camera);
        CameraColorSource[] sources =
        [
            new EmbeddedCameraColor(camera),
            new ProfileCameraColor(camera, profile, "h"),
        ];

        foreach (var source in sources)
        {
            source
                .CameraToXyzAt(kelvin, gains)
                .Apply(1f, 1f, 1f, out float x, out float y, out float z);
            double sum = x + y + z;
            Assert.Equal(whiteX, x / sum, 0.005);
            Assert.Equal(whiteY, y / sum, 0.005);
        }
    }

    private static Matrix3 MatrixFrom(float[] m) =>
        new(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8]);

    // Matrix3 keeps all nine components private and exposes no accessor, so both helpers compare the
    // only thing a matrix will say about itself: what it does to the three basis vectors.
    private static void AssertMatricesClose(in Matrix3 expected, in Matrix3 actual, float tolerance)
    {
        foreach (var (x, y, z) in Basis())
        {
            expected.Apply(x, y, z, out float ex, out float ey, out float ez);
            actual.Apply(x, y, z, out float ax, out float ay, out float az);
            Assert.Equal(ex, ax, tolerance);
            Assert.Equal(ey, ay, tolerance);
            Assert.Equal(ez, az, tolerance);
        }
    }

    private static void AssertMatricesApart(in Matrix3 a, in Matrix3 b, float minimum)
    {
        float largest = 0f;
        foreach (var (x, y, z) in Basis())
        {
            a.Apply(x, y, z, out float ax, out float ay, out float az);
            b.Apply(x, y, z, out float bx, out float by, out float bz);
            largest = Math.Max(
                largest,
                Math.Max(Math.Abs(ax - bx), Math.Max(Math.Abs(ay - by), Math.Abs(az - bz)))
            );
        }
        Assert.True(
            largest > minimum,
            $"the two matrices agree to {largest:F6}; they were expected to differ"
        );
    }

    private static (float X, float Y, float Z)[] Basis() =>
        [(1f, 0f, 0f), (0f, 1f, 0f), (0f, 0f, 1f)];
}
