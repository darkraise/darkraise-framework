using System.Collections.Immutable;
using System.Linq;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class DcpInterpolationTests
{
    [Fact]
    public void KnownIlluminantCodes_MapToTheirTemperatures()
    {
        Assert.Equal(2850.0, DcpIlluminant.TemperatureFor(17)!.Value, 1.0);
        Assert.Equal(6500.0, DcpIlluminant.TemperatureFor(21)!.Value, 1.0);
        Assert.Equal(5000.0, DcpIlluminant.TemperatureFor(23)!.Value, 1.0);
    }

    [Fact]
    public void UnknownIlluminantCodes_MapToNothing()
    {
        // PRESENCE FIRST: a known code does map, so these nulls discriminate.
        Assert.NotNull(DcpIlluminant.TemperatureFor(17));

        Assert.Null(DcpIlluminant.TemperatureFor(0));
        Assert.Null(DcpIlluminant.TemperatureFor(255));
    }

    /// <summary>
    /// At each calibration illuminant the interpolation must return that illuminant's own matrix
    /// exactly -- the endpoints are where a wrong weight direction shows up unmistakably.
    /// </summary>
    [Fact]
    public void AtEachIlluminant_TheMatrixIsThatIlluminantsOwn()
    {
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());

        var atA = profile.ColorMatrixAt(2850);
        var atD65 = profile.ColorMatrixAt(6500);

        for (int i = 0; i < 9; i++)
        {
            Assert.Equal(profile.ColorMatrix1[i], atA[i], 1e-6);
            Assert.Equal(profile.ColorMatrix2![i], atD65[i], 1e-6);
        }
    }

    /// <summary>
    /// PRESENCE CONTROL for the endpoints above: the two illuminants' matrices genuinely differ, so
    /// the endpoint assertions are not both satisfied by one matrix returned regardless.
    /// </summary>
    [Fact]
    public void TheTwoIlluminantsMatricesDiffer()
    {
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());

        Assert.True(
            profile
                .ColorMatrix1.Zip(profile.ColorMatrix2!)
                .Any(p => Math.Abs(p.First - p.Second) > 0.01f),
            "the corpus profile's two illuminant matrices are identical, so no interpolation test can discriminate"
        );
    }

    [Fact]
    public void BetweenIlluminants_TheWeightIsLinearInReciprocalTemperature()
    {
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());
        // Halfway in reciprocal temperature between 2850 K and 6500 K.
        double half = 1.0 / (((1.0 / 2850.0) + (1.0 / 6500.0)) / 2.0);

        var mid = profile.ColorMatrixAt(half);

        for (int i = 0; i < 9; i++)
            Assert.Equal((profile.ColorMatrix1[i] + profile.ColorMatrix2![i]) / 2f, mid[i], 1e-4);
    }

    [Fact]
    public void BeyondTheIlluminants_TheWeightClamps()
    {
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());

        var below = profile.ColorMatrixAt(1500);
        var above = profile.ColorMatrixAt(40000);

        for (int i = 0; i < 9; i++)
        {
            Assert.Equal(profile.ColorMatrix1[i], below[i], 1e-6);
            Assert.Equal(profile.ColorMatrix2![i], above[i], 1e-6);
        }
    }

    [Fact]
    public void ASingleIlluminantProfile_TakesMatrixOneWithNoInterpolation()
    {
        var single = DcpTestFixtures.SingleIlluminant();

        Assert.False(single.IsDualIlluminant);
        var cold = single.ColorMatrixAt(2000);
        var warm = single.ColorMatrixAt(20000);
        Assert.Equal(cold, warm);
    }

    /// <summary>
    /// IsDualIlluminant's OTHER false branch: two different, individually recognised illuminant codes
    /// that happen to resolve to the same temperature. Distinct from
    /// ASingleIlluminantProfile_TakesMatrixOneWithNoInterpolation, whose Illuminant2 (0) maps to no
    /// temperature at all -- that fixture's null-temperature short-circuit would pass even if
    /// "&amp;&amp; t1 != t2" were deleted from IsDualIlluminant entirely, so it cannot exercise this
    /// branch.
    /// </summary>
    [Fact]
    public void TwoDifferentCodesAtTheSameTemperature_TakeMatrixOneWithNoInterpolation()
    {
        var profile = DcpTestFixtures.SameTemperatureDifferentCodes();

        // PRESENCE CONTROL: the two codes really are different, and both really do resolve to the
        // same temperature -- otherwise a later change to the illuminant table could silently turn
        // this into an ordinary dual-illuminant fixture while this test kept passing.
        Assert.NotEqual(profile.Illuminant1, profile.Illuminant2);
        double? t1 = DcpIlluminant.TemperatureFor(profile.Illuminant1);
        double? t2 = DcpIlluminant.TemperatureFor(profile.Illuminant2);
        Assert.NotNull(t1);
        Assert.NotNull(t2);
        Assert.Equal(t1, t2);

        Assert.False(profile.IsDualIlluminant);

        foreach (double temperatureK in new[] { 2000.0, 5500.0, 20000.0 })
        {
            var atTemperature = profile.ColorMatrixAt(temperatureK);
            for (int i = 0; i < 9; i++)
                Assert.Equal(profile.ColorMatrix1[i], atTemperature[i], 1e-6);
        }
    }

    // A dual-illuminant profile blends its two hue/sat maps at exactly the weight its MATRICES use,
    // so the tables and the matrices can never interpolate at two different temperatures. The
    // specification says the tables interpolate "in the same way that color calibration tags are
    // interpolated" and this is what that means concretely.
    //
    // The reciprocal midpoint is not decoration: weighting linearly in temperature rather than in
    // reciprocal temperature is the single most plausible wrong implementation here, and at this
    // exact midpoint the two laws disagree (0.5 vs. 0.69519, giving an entry of 15.0 vs. 13.0481) --
    // this is the test that tells them apart. It only works paired with
    // HueSatMapAt_AtIlluminantOne_IsTableOne below: the midpoint's weight is exactly one half, so at
    // this temperature alone `weight` and `1 - weight` are indistinguishable, and that asymmetric
    // check is what the pairing covers.
    [Fact]
    public void HueSatMapAt_BlendsAtTheSameWeightAsTheMatrices()
    {
        var profile = DualIlluminantWithTables();

        // Illuminant 1 is code 17 and illuminant 2 is code 21. DcpIlluminant maps those to 2850 K and
        // 6500 K -- Adobe's rounded figures, not the CIE 2856/6504 -- and WeightAt reads that table,
        // so the midpoint below has to be built from the same two numbers or the weight is not one
        // half.
        double midpoint = 2.0 / ((1.0 / 2850.0) + (1.0 / 6500.0)); // 3962.57 K
        var blended = profile.HueSatMapAt(midpoint)!;

        // Table 1's second entry carries hue shift 10, table 2's carries 20.
        Assert.Equal(15f, blended.Entries[3], 3);

        // The blend must not write through the source table: DcpProfile shares one parsed profile
        // across consumers, and HueSatMapAt is the first caller that could break that.
        Assert.Equal(10f, profile.HueSatMap1!.Entries[3], 3);
    }

    // A third sample, deliberately NOT the symmetric midpoint: weight and 1-weight coincide only at
    // the reciprocal midpoint tested above, so a wrong interpolation curve that happens to be right
    // at both endpoints and at that one symmetric point -- a smoothstep, for instance -- would still
    // pass every other test in this class. This is what catches that.
    [Fact]
    public void HueSatMapAt_AtAnAsymmetricTemperature_MatchesTheReciprocalWeight()
    {
        var profile = DualIlluminantWithTables();

        // weight 0.347032 at 4500 K.
        Assert.Equal(16.530f, profile.HueSatMapAt(4500)!.Entries[3], 3);
    }

    [Fact]
    public void HueSatMapAt_AtIlluminantOne_IsTableOne()
    {
        var profile = DualIlluminantWithTables();
        var at = profile.HueSatMapAt(2850)!;
        Assert.Equal(10f, at.Entries[3], 3);
    }

    // The specification: one table "is used regardless of the selected white balance".
    [Fact]
    public void ASingleHueSatMap_IsUsedAtEveryTemperature()
    {
        var profile = SingleIlluminantWithOneTable();
        Assert.Same(profile.HueSatMap1, profile.HueSatMapAt(2856));
        Assert.Same(profile.HueSatMap1, profile.HueSatMapAt(9000));
    }

    // WeightAt dereferences TemperatureFor(...)!.Value and is safe only behind the IsDualIlluminant
    // gate. A profile whose illuminant codes are unrecognised must take table 1 unchanged rather
    // than throwing.
    [Fact]
    public void AnUnrecognisedIlluminantPair_TakesTableOneUnchanged()
    {
        var profile = UnrecognisedIlluminantsWithTables();
        Assert.Same(profile.HueSatMap1, profile.HueSatMapAt(5000));
    }

    [Fact]
    public void AProfileWithNoHueSatMap_ReturnsNull()
    {
        var profile = SingleIlluminantWithNoTables();
        Assert.Null(profile.HueSatMapAt(5000));
    }

    // IsDualIlluminant has three conditions and AnUnrecognisedIlluminantPair_TakesTableOneUnchanged
    // above pins only one of them, the null-temperature check -- it throws on the *!.Value*
    // dereference regardless of whether the other two conditions are even evaluated. This pins the
    // ColorMatrix2-is-null condition: two tables, two recognised and DISTINCT illuminant codes, but
    // no second colour matrix. Blending the tables here would desynchronise them from a colour matrix
    // that is not interpolating at all, which is exactly what this task exists to prevent.
    [Fact]
    public void TwoTablesButOneColourMatrix_TakeTableOneUnchanged()
    {
        var profile = SingleIlluminantWithOneTable() with
        {
            Illuminant2 = 21,
            HueSatMap2 = new DcpColorTable(
                1,
                2,
                1,
                DcpTableEncoding.Linear,
                [0f, 1f, 1f, 20f, 1f, 1f]
            ),
        };
        Assert.False(profile.IsDualIlluminant); // ColorMatrix2 is null; the codes are both recognised.
        Assert.Same(profile.HueSatMap1, profile.HueSatMapAt(5000));
    }

    // Pins the third condition, t1 != t2. Two different, individually recognised illuminant codes
    // that resolve to the SAME temperature make WeightAt's (r - r2) / (r1 - r2) a 0/0 division --
    // Math.Clamp propagates the resulting NaN rather than catching it, so a broken gate here would
    // not merely render the wrong colour, it would poison every entry of the blended table with NaN.
    [Fact]
    public void TwoCodesAtTheSameTemperature_TakeTableOneUnchanged()
    {
        var profile = DcpTestFixtures.SameTemperatureDifferentCodes() with
        {
            HueSatMap1 = new DcpColorTable(
                1,
                2,
                1,
                DcpTableEncoding.Linear,
                [0f, 1f, 1f, 10f, 1f, 1f]
            ),
            HueSatMap2 = new DcpColorTable(
                1,
                2,
                1,
                DcpTableEncoding.Linear,
                [0f, 1f, 1f, 20f, 1f, 1f]
            ),
        };
        Assert.Same(profile.HueSatMap1, profile.HueSatMapAt(5500));
    }

    /// <summary>
    /// Dual-illuminant on all three of <see cref="DcpProfile.IsDualIlluminant"/>'s conditions: a
    /// non-null <c>ColorMatrix2</c> plus illuminant codes 17 (Standard A) and 21 (D65), which
    /// <c>DcpIlluminant</c> resolves to two different, known temperatures. Omitting the second matrix
    /// would make the profile single-illuminant and send <c>HueSatMapAt</c> down the table-1-unchanged
    /// path instead of blending, which is a loud failure that points at the wrong code.
    /// </summary>
    private static DcpProfile DualIlluminantWithTables()
    {
        var table1 = new DcpColorTable(1, 2, 1, DcpTableEncoding.Linear, [0f, 1f, 1f, 10f, 1f, 1f]);
        var table2 = new DcpColorTable(1, 2, 1, DcpTableEncoding.Linear, [0f, 1f, 1f, 20f, 1f, 1f]);
        return new DcpProfile(
            ProfileName: "Dual-Illuminant Test Profile",
            UniqueCameraModel: "Test Camera",
            Illuminant1: 17, // Standard A
            Illuminant2: 21, // D65
            ColorMatrix1: DcpTestFixtures.MinimalMatrix(),
            ColorMatrix2: DcpTestFixtures.MinimalMatrix(),
            ForwardMatrix1: null,
            ForwardMatrix2: null,
            ToneCurve: ImmutableArray<PointD>.Empty,
            HueSatMap1: table1,
            HueSatMap2: table2
        );
    }

    /// <summary>
    /// Single-illuminant (Illuminant2 is code 0, Unknown, so <c>ColorMatrix2</c> stays null and
    /// <see cref="DcpProfile.IsDualIlluminant"/> is false) carrying exactly one hue/sat map.
    /// </summary>
    private static DcpProfile SingleIlluminantWithOneTable()
    {
        var table1 = new DcpColorTable(1, 2, 1, DcpTableEncoding.Linear, [0f, 1f, 1f, 10f, 1f, 1f]);
        return new DcpProfile(
            ProfileName: "Single-Illuminant One-Table Test Profile",
            UniqueCameraModel: "Test Camera",
            Illuminant1: 17,
            Illuminant2: 0,
            ColorMatrix1: DcpTestFixtures.MinimalMatrix(),
            ColorMatrix2: null,
            ForwardMatrix1: null,
            ForwardMatrix2: null,
            ToneCurve: ImmutableArray<PointD>.Empty,
            HueSatMap1: table1
        );
    }

    /// <summary>
    /// Illuminant codes 0 (Unknown) and 255 (Other), which <c>DcpIlluminant.TemperatureFor</c> maps
    /// to null -- codes the table genuinely does not list, per <c>DcpIlluminant.cs</c>, rather than a
    /// code picked without checking. Carries BOTH tables and a non-null <c>ColorMatrix2</c> so the
    /// null-temperature guard is what stops <c>HueSatMapAt</c> from blending, not the mere absence of
    /// a second table.
    /// </summary>
    private static DcpProfile UnrecognisedIlluminantsWithTables()
    {
        var table1 = new DcpColorTable(1, 2, 1, DcpTableEncoding.Linear, [0f, 1f, 1f, 10f, 1f, 1f]);
        var table2 = new DcpColorTable(1, 2, 1, DcpTableEncoding.Linear, [0f, 1f, 1f, 20f, 1f, 1f]);
        return new DcpProfile(
            ProfileName: "Unrecognised-Illuminant Test Profile",
            UniqueCameraModel: "Test Camera",
            Illuminant1: 0, // Unknown -- TemperatureFor returns null
            Illuminant2: 255, // Other -- TemperatureFor returns null
            ColorMatrix1: DcpTestFixtures.MinimalMatrix(),
            ColorMatrix2: DcpTestFixtures.MinimalMatrix(),
            ForwardMatrix1: null,
            ForwardMatrix2: null,
            ToneCurve: ImmutableArray<PointD>.Empty,
            HueSatMap1: table1,
            HueSatMap2: table2
        );
    }

    /// <summary>A profile carrying no hue/sat map at all -- <c>HueSatMap1</c> stays at its default null.</summary>
    private static DcpProfile SingleIlluminantWithNoTables() =>
        new(
            ProfileName: "No-Table Test Profile",
            UniqueCameraModel: "Test Camera",
            Illuminant1: 17,
            Illuminant2: 0,
            ColorMatrix1: DcpTestFixtures.MinimalMatrix(),
            ColorMatrix2: null,
            ForwardMatrix1: null,
            ForwardMatrix2: null,
            ToneCurve: ImmutableArray<PointD>.Empty
        );
}
