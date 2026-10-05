using System;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

/// <summary>
/// The correctness gate for the camera-profile colour tables. The chain goldens are self-basis and
/// the on-glass check is presence-only, so a table that is wrong but deterministic passes both. This
/// compares the engine against an implementation of DNG chapter 6 written independently, from the
/// specification text alone, by a different author who never read the engine's table code
/// (<see cref="DcpTableOracle"/>).
///
/// <para>Twenty-two working-space sample points, not twenty: the plan's original twenty leave exactly
/// one point with all three interpolation fractions (<c>hf</c>, <c>sf</c>, <c>vf</c>) simultaneously
/// interior to the shipped <c>LookTable</c>'s 36 x 8 x 16 grid -- <c>(0.02, 0.4, 0.9)</c> -- and its
/// value fraction lands at exactly one half, where trilinear interpolation weights the two value
/// slices equally and a transposed value axis would cancel and stay invisible. The twenty-first point
/// below, <c>(0.08, 0.17, 0.32)</c>, is all-interior AND asymmetric on every axis
/// (<c>hf = 0.75, sf = 0.25, vf = 0.80</c>, measured independently below), so it is the one point in
/// this set that can actually catch a mistake in the trilinear blend's cross terms.</para>
///
/// <para>The twenty-second point, <c>(0.28, 0.07, 0.08)</c>, closes a gap the first twenty-one points
/// leave open: none of those points' hues land in either table's TOPMOST hue division -- the one
/// interval where the upper trilinear neighbour wraps back to entry 0 rather than being <c>h0 + 1</c>
/// -- so a clamp substituted for the wrap (<see cref="DcpColorTable"/>'s own <c>Sample</c> comment:
/// "would flatten every colour in that last interval onto the final entry") passed this gate
/// undetected. This point's hue, 357.1429 deg, sits inside that topmost interval on both tables.</para>
///
/// <para>Every <see cref="DcpTableOracle.Apply"/> call below passes <c>clipValueAtOne: false</c>. The
/// oracle implements DNG chapter 6 step 7 literally and clips the scaled value to 1.0 by default;
/// <see cref="DcpColorTable.Apply"/> deliberately does not (decision D53, see that method's own
/// comment) because it runs ahead of exposure, where linear ProPhoto values legitimately exceed 1.0
/// and clipping there would destroy the highlight headroom the exposure slider exists to recover.
/// <see cref="DcpColorTable"/> is the SAME type for both the <c>HueSatMap</c> and the <c>LookTable</c>
/// (its own doc: "ONE type serves both"), so the unclipped value scale applies to both tables here,
/// regardless of which side of exposure each runs on in the real pipeline.</para>
/// </summary>
public sealed class DevelopTableOracleTests
{
    // The corpus profile is 120 KB; read and parse it once for the whole class rather than once per
    // theory case, which would otherwise mean 42 reads and re-parses per test method.
    private static readonly byte[] ProfileBytes = DcpTestCorpus.SonyAdobeStandard();
    private static readonly DcpProfile Profile = DcpReader.Read(ProfileBytes);

    // The temperature is an INPUT this gate feeds to both arms, not the thing under test, so
    // obtaining it once through the real pipeline and reusing it everywhere is fine.
    private static readonly double AsShotTemperatureK = OracleSupport.MeasureAsShotTemperatureK();

    // The blend weight, by contrast, IS under test on the HueSatMap arm: it is derived independently
    // in OracleSupport.WeightAt, without calling DcpProfile or DcpIlluminant, so this gate does not
    // compare the engine's own weighting against itself.
    private static readonly double Weight = OracleSupport.WeightAt(
        ProfileBytes,
        AsShotTemperatureK
    );

    // Resolved once, matching CompiledDevelopPlan's own reason for hoisting this (its comment: "the
    // HueSatMap blend allocates about 32 KB for a real Adobe profile, which is nothing per compile and
    // ruinous per sample").
    private static readonly DcpColorTable EngineHueSatMap = Profile.HueSatMapAt(
        AsShotTemperatureK
    )!;

    // Twenty-two working-space sample points spanning neutral, near-neutral, mid-saturation and
    // saturated, the highlight headroom D53 preserves, the twenty-first point (all three
    // interpolation fractions interior and asymmetric at once) and the twenty-second (the topmost hue
    // division, where the wrap-around branch is the only thing that can be exercised). See the class
    // comment for why the twenty-first and twenty-second points are required.
    public static TheoryData<float, float, float> SamplePoints() =>
        new()
        {
            { 0.5f, 0.5f, 0.5f },
            { 0.05f, 0.05f, 0.05f },
            { 0.9f, 0.9f, 0.9f },
            { 0.5005f, 0.5f, 0.4995f },
            { 0.5f, 0.4996f, 0.5f },
            { 0.6f, 0.5f, 0.4f },
            { 0.4f, 0.5f, 0.6f },
            { 0.8f, 0.4f, 0.2f },
            { 0.2f, 0.8f, 0.4f },
            { 0.4f, 0.2f, 0.8f },
            { 1f, 0f, 0f },
            { 0f, 1f, 0f },
            { 0f, 0f, 1f },
            { 1f, 1f, 0f },
            { 0f, 1f, 1f },
            { 1f, 0f, 1f },
            { 1.4f, 1.2f, 1.1f },
            { 2.5f, 0.3f, 0.1f },
            { 0.02f, 0.4f, 0.9f },
            { 0.75f, 0.75f, 0.1f },
            // Measured (script, not the engine): hue 217.5 deg, saturation 0.75, value 0.32. Against
            // the shipped LookTable's 36 x 8 x 16: hueCoord = 217.5*36/360 = 21.75 -> hf = 0.75;
            // satCoord = 0.75*(8-1) = 5.25 -> sf = 0.25; valCoord = 0.32*(16-1) = 4.8 -> vf = 0.80.
            // All three interior, none equal, none a boundary -- the only point in this set with that
            // property. See the class comment.
            { 0.08f, 0.17f, 0.32f },
            // Hue 357.14 degrees, inside the TOPMOST hue division of both tables -- the only
            // interval where h1 wraps back to entry 0 rather than being h0 + 1. Every other point
            // here leaves that branch unexercised, so a clamp substituted for the wrap would flatten
            // saturated reds onto the last entry with nothing to catch it. Measured (script, not the
            // engine) against the LookTable's 36 x 8 x 16: h0 = 35, h1 = 0 (wrap), hf = 0.7143,
            // sf = 0.2500, vf = 0.2000 -- all three interior and asymmetric. Against the HueSatMap's
            // 90 x 30 x 1: h0 = 89, h1 = 0 (wrap), hf = 0.2857, sf = 0.7500 (vf is structurally 0,
            // ValueDivisions == 1).
            { 0.28f, 0.07f, 0.08f },
        };

    [Theory]
    [MemberData(nameof(SamplePoints))]
    public void TheHueSatMap_MatchesTheIndependentOracle(float r, float g, float b)
    {
        float er = r,
            eg = g,
            eb = b;
        DcpTableOracle.Apply(
            ProfileBytes,
            0xC6F9,
            0xC6FA,
            Weight,
            0xC6FB,
            ref er,
            ref eg,
            ref eb,
            clipValueAtOne: false // D53: see the class doc comment.
        );

        float ar = r,
            ag = g,
            ab = b;
        EngineHueSatMap.Apply(ref ar, ref ag, ref ab);

        Assert.Equal(er, ar, 4);
        Assert.Equal(eg, ag, 4);
        Assert.Equal(eb, ab, 4);
    }

    [Theory]
    [MemberData(nameof(SamplePoints))]
    public void TheLookTable_MatchesTheIndependentOracle(float r, float g, float b)
    {
        float er = r,
            eg = g,
            eb = b;
        DcpTableOracle.Apply(
            ProfileBytes,
            0xC725,
            0xC726,
            1.0,
            secondDataTag: 0,
            ref er,
            ref eg,
            ref eb,
            clipValueAtOne: false // D53: see the class doc comment.
        );

        float ar = r,
            ag = g,
            ab = b;
        Profile.LookTable!.Apply(ref ar, ref ag, ref ab);

        Assert.Equal(er, ar, 4);
        Assert.Equal(eg, ag, 4);
        Assert.Equal(eb, ab, 4);
    }
}

/// <summary>
/// Small helpers for <see cref="DevelopTableOracleTests"/>, file-scoped so they cannot be reached
/// from -- or mistaken for -- anything else in the test assembly.
/// </summary>
file static class OracleSupport
{
    // DNG 1.6 tag 50778 (0xC65A): "CalibrationIlluminant1 ... Tag 50778 (C65A.H) ... Type SHORT ...
    // Count 1".
    private const ushort TagCalibrationIlluminant1 = 0xC65A;

    // DNG 1.6 tag 50779 (0xC65B): "CalibrationIlluminant2 ... Tag 50779 (C65B.H) ... Type SHORT ...
    // Count 1".
    private const ushort TagCalibrationIlluminant2 = 0xC65B;

    /// <summary>
    /// The AsShot temperature the pipeline resolves for the ARW corpus file against the corpus DCP
    /// profile: the same path <c>CompiledDevelopPlan.Compile</c> takes for a profiled raw source at
    /// AsShot white balance -- <c>RawColorMath.ReadingFor</c>'s fixed-point iteration over the file's
    /// own recorded camera multipliers (<c>CamMul</c>), read back through the corpus profile's own
    /// matrices. This is a MEASUREMENT of the real ARW+DCP pair (obtained by running exactly this
    /// code), not a value chosen to make the gate pass, and it is computed once for the whole test
    /// class rather than per sample point.
    /// </summary>
    internal static double MeasureAsShotTemperatureK()
    {
        RawCameraColor camera = RawTestCorpus.Camera;
        DcpProfile profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());
        var source = new ProfileCameraColor(camera, profile, "develop-table-oracle-gate");
        var plan = CompiledDevelopPlan.Compile(
            new DevelopParameters(), // WhiteBalance defaults to AsShot.
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: source
        );
        return plan.CameraNeutral!.Value.TemperatureK;
    }

    /// <summary>
    /// Reproduces <c>DcpProfile.WeightAt</c>'s reciprocal-temperature blend weight independently: the
    /// illuminant codes are read straight out of the profile's own
    /// <c>CalibrationIlluminant1</c>/<c>CalibrationIlluminant2</c> tags here, not through
    /// <c>DcpReader</c>, and mapped to temperatures by <see cref="TemperatureForIlluminant"/>, written
    /// independently of <c>DcpIlluminant</c> rather than by calling it. If this weight disagrees with
    /// <c>DcpProfile.WeightAt</c>'s, that is a finding to report, not a number to adjust.
    /// </summary>
    internal static double WeightAt(byte[] profileBytes, double temperatureK)
    {
        int illuminant1 = ReadIlluminantCode(profileBytes, TagCalibrationIlluminant1);
        int illuminant2 = ReadIlluminantCode(profileBytes, TagCalibrationIlluminant2);
        double t1 = TemperatureForIlluminant(illuminant1);
        double t2 = TemperatureForIlluminant(illuminant2);

        // DNG 1.6 Chapter 6, "Applying the Hue/Saturation/Value Mapping Table": "DNG 1.2.0.0 and
        // later requires a specific interpolation algorithm: linear interpolation using inverse
        // correlated color temperature."
        double r = 1.0 / temperatureK;
        double r1 = 1.0 / t1;
        double r2 = 1.0 / t2;
        return Math.Clamp((r - r2) / (r1 - r2), 0.0, 1.0);
    }

    private static int ReadIlluminantCode(byte[] profileBytes, ushort tag)
    {
        (int valueAt, uint count) = DcpTestCorpus.TagValueOffset(profileBytes, tag);
        if (count != 1)
        {
            throw new InvalidOperationException(
                $"Tag 0x{tag:X4} carries {count} values; a CalibrationIlluminant tag is SHORT count 1."
            );
        }
        // Little-endian SHORT: the corpus profile's byte-order mark is "II" (DcpTableOracleTests'
        // own BuildProfile helper and DcpTestCorpus.TagValueOffset both assume the same).
        return profileBytes[valueAt] | (profileBytes[valueAt + 1] << 8);
    }

    /// <summary>
    /// EXIF LightSource codes to correlated colour temperature in kelvin, duplicated here rather than
    /// calling <c>DcpIlluminant.cs</c> so this gate's weighting arm does not go through the engine's
    /// own illuminant table. The two codes the corpus profile actually carries -- 17 (Standard A) at
    /// 2850 K and 21 (D65) at 6500 K -- are textbook values, verifiable directly against the EXIF
    /// LightSource enumeration rather than against <c>DcpIlluminant.cs</c>'s own pooling choices; the
    /// remaining entries below are their immediate, similarly unambiguous neighbours. Anything else
    /// throws rather than guessing.
    /// </summary>
    private static double TemperatureForIlluminant(int code) =>
        code switch
        {
            17 or 3 => 2850.0, // Standard A; Tungsten -- the same physical illuminant.
            21 or 19 or 10 => 6500.0, // D65; Standard C; Cloudy.
            23 => 5000.0, // D50.
            20 or 1 or 9 or 4 or 18 => 5500.0, // D55; Daylight; Fine weather; Flash; Standard B.
            22 or 11 => 7500.0, // D75; Shade.
            _ => throw new InvalidOperationException(
                $"Illuminant code {code} is not in this oracle's independent temperature map; the "
                    + "corpus profile is expected to carry only codes 17 and 21."
            ),
        };
}
