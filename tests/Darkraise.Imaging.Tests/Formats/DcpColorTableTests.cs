using Darkraise.Imaging.Formats.Dcp;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class DcpColorTableTests
{
    // Entries are stored value-outer, hue-middle, saturation-inner (DNG 1.6, ProfileHueSatMapData1).
    private static DcpColorTable Table(
        int hue,
        int sat,
        int value,
        float[] entries,
        DcpTableEncoding encoding = DcpTableEncoding.Linear
    ) => new(hue, sat, value, encoding, entries);

    // Hue divisions 2 (samples at 0 and 180 degrees), saturation divisions 2, value divisions 1.
    private static DcpColorTable TwoByTwo() =>
        Table(
            2,
            2,
            1,
            [
                0f,
                1f,
                1f, // h0 s0
                30f,
                2f,
                1f, // h0 s1
                0f,
                1f,
                1f, // h1 s0
                -30f,
                0.5f,
                1f, // h1 s1
            ]
        );

    [Fact]
    public void ASampleOnAHueDivision_TakesThatEntryExactly()
    {
        float r = 1f,
            g = 0f,
            b = 0f;
        TwoByTwo().Apply(ref r, ref g, ref b);
        Assert.Equal(1f, r, 4);
        Assert.Equal(0.5f, g, 4);
        Assert.Equal(0f, b, 4);
    }

    // 270 degrees sits halfway between hue division 1 and the WRAP back to division 0, so the hue
    // shift interpolates between -30 and +30 to zero and the saturation scale between 0.5 and 2.0 to
    // 1.25, which clamps a fully saturated pixel back to 1.0. Without wrap-around the sample would
    // clamp to division 1 and shift by -30, which is a different colour.
    [Fact]
    public void HueIndexesWithWrapAround()
    {
        float r = 0.5f,
            g = 0f,
            b = 1f;
        TwoByTwo().Apply(ref r, ref g, ref b);
        Assert.Equal(0.5f, r, 4);
        Assert.Equal(0f, g, 4);
        Assert.Equal(1f, b, 4);
    }

    // Spec D56: the CONTINUOUS coordinate is clamped before it is scaled to a cell, so a saturation
    // past the last fitted entry repeats that entry rather than extrapolating through it. Clamping
    // the integer cell alone would extrapolate along the last interval and invent a scale Adobe
    // never fitted.
    //
    // The result is chosen to stay BELOW 1 on every channel, so Apply's own saturation clamp cannot
    // absorb the difference between the correct and the extrapolated answer -- a table whose correct
    // and buggy satScale both survive that outer clamp (e.g. both landing >= the raw saturation's
    // reciprocal) would make this test blind to exactly the bug it exists to catch.
    [Fact]
    public void ASaturationAboveOne_ClampsRatherThanExtrapolating()
    {
        var table = Table(1, 3, 1, [0f, 1f, 1f, 0f, 1f, 1f, 0f, 0.5f, 1f]);
        float r = 1f,
            g = -0.5f,
            b = -0.5f; // saturation (1 - -0.5) / 1 == 1.5, half again past the table's extent
        table.Apply(ref r, ref g, ref b);
        // Clamped: saturation coordinate clamps to 1, cell (s1, s2) fraction 1 -> satScale 0.5,
        // S = 1.5 * 0.5 = 0.75 -> (1, 0.25, 0.25).
        Assert.Equal(1f, r, 4);
        Assert.Equal(0.25f, g, 4);
        Assert.Equal(0.25f, b, 4);
    }

    // Spec D55.
    //
    // This case cannot discriminate the guard on its own: an EXACT zero pixel is already handled by
    // HsvMath.RgbToHsv's own zero-max guard (h=0, s=0) and, separately, by this table's
    // ZeroSaturationIsIdentity fast path (its only zero-saturation entry carries a value scale of 1),
    // so the pixel is provably unchanged whether or not Apply's own guard fires. It is kept because it
    // documents the spec's intent; AGuardedNonPositiveMaximum_IsLeftAloneEvenWhenTheFastPathDoesNotApply
    // below is what actually exercises the guard.
    [Fact]
    public void ANonPositiveMaximum_IsLeftAlone()
    {
        var table = Table(1, 2, 1, [0f, 1f, 1f, 180f, 3f, 5f]);
        float r = 0f,
            g = 0f,
            b = 0f;
        table.Apply(ref r, ref g, ref b);
        Assert.Equal(0f, r);
        Assert.Equal(0f, g);
        Assert.Equal(0f, b);
        Assert.False(float.IsNaN(r));
    }

    // The discriminating case: a NEGATIVE (not merely zero) maximum, and a table whose
    // ZeroSaturationIsIdentity is FALSE, so the zero-saturation fast path cannot mask the guard's
    // absence. Without the guard, RgbToHsv still reports s == 0 (its own internal guard), but the
    // pipeline falls through to Sample and scales v -- a negative value survives multiplication by a
    // non-1 value scale and comes out changed, which is exactly what D55 forbids.
    [Fact]
    public void AGuardedNonPositiveMaximum_IsLeftAloneEvenWhenTheFastPathDoesNotApply()
    {
        var table = Table(1, 2, 1, [0f, 1f, 1.1f, 0f, 1f, 1f]);
        float r = -0.2f,
            g = -0.4f,
            b = -0.6f;
        table.Apply(ref r, ref g, ref b);
        Assert.Equal(-0.2f, r, 4);
        Assert.Equal(-0.4f, g, 4);
        Assert.Equal(-0.6f, b, 4);
    }

    // Spec D53: the value scale is applied with no ceiling, so headroom above 1.0 survives.
    [Fact]
    public void TheValueScale_IsAppliedWithoutAClip()
    {
        var table = Table(1, 2, 1, [0f, 1f, 1f, 0f, 1f, 2f]);
        float r = 0.75f,
            g = 0f,
            b = 0f;
        table.Apply(ref r, ref g, ref b);
        Assert.Equal(1.5f, r, 4);
    }

    // The saturation scale, by contrast, IS clipped at 1.0 -- the specification says so directly.
    [Fact]
    public void TheSaturationScale_IsClippedAtOne()
    {
        var table = Table(1, 2, 1, [0f, 1f, 1f, 0f, 4f, 1f]);
        float r = 1f,
            g = 0.5f,
            b = 0.5f; // saturation 0.5
        table.Apply(ref r, ref g, ref b);
        Assert.Equal(1f, r, 4);
        Assert.Equal(0f, g, 4);
        Assert.Equal(0f, b, 4);
    }

    [Fact]
    public void ZeroSaturationIsIdentity_IsTrueOnlyWhenEveryZeroSaturationValueScaleIsOne()
    {
        Assert.True(TwoByTwo().ZeroSaturationIsIdentity);
        var lifted = Table(1, 2, 1, [0f, 1f, 1.1f, 0f, 1f, 1f]);
        Assert.False(lifted.ZeroSaturationIsIdentity);
    }

    // The fast path is justified by satScale * 0 == 0 and valScale == 1, NEVER by "the hue shift is
    // zero there" -- the shipped Adobe tables carry non-zero hue shifts at zero saturation.
    [Fact]
    public void AnExactGrey_IsUntouchedWhenTheZeroSaturationValueScaleIsOne()
    {
        var table = Table(1, 2, 1, [123f, 1f, 1f, 0f, 1f, 1f]);
        float r = 0.4f,
            g = 0.4f,
            b = 0.4f;
        table.Apply(ref r, ref g, ref b);
        Assert.Equal(0.4f, r, 5);
        Assert.Equal(0.4f, g, 5);
        Assert.Equal(0.4f, b, 5);
    }

    // The neuter: when the flag is false the grey must actually move, or the flag is untested.
    [Fact]
    public void AnExactGrey_MovesWhenTheZeroSaturationValueScaleIsNotOne()
    {
        var table = Table(1, 2, 1, [0f, 1f, 1.1f, 0f, 1f, 1f]);
        float r = 0.4f,
            g = 0.4f,
            b = 0.4f;
        table.Apply(ref r, ref g, ref b);
        Assert.Equal(0.44f, r, 4);
        Assert.Equal(0.44f, g, 4);
        Assert.Equal(0.44f, b, 4);
    }

    // A three-dimensional table, which the shipped LookTable (36 x 8 x 16) is -- so trilinear is the
    // primary path here, not the specification's "common 2.5D case". The index is asymmetric in all
    // three dimensions, which is the only shape that catches a transposed nested loop.
    [Fact]
    public void AThreeDimensionalTable_SamplesTheValueAxis()
    {
        // hue 1, saturation 2, value 3. Entries differ only by value index.
        var entries = new float[1 * 2 * 3 * 3];
        for (int v = 0; v < 3; v++)
        {
            for (int s = 0; s < 2; s++)
            {
                int i = (((v * 1) + 0) * 2 + s) * 3;
                entries[i] = 0f;
                entries[i + 1] = 1f;
                entries[i + 2] = 1f + (0.5f * v);
            }
        }
        var table = Table(1, 2, 3, entries);
        float r = 0.5f,
            g = 0f,
            b = 0f; // value 0.5 -> value coordinate 1.0 -> the middle slice, scale 1.5
        table.Apply(ref r, ref g, ref b);
        Assert.Equal(0.75f, r, 4);
    }

    // The dedicated transposition catch: EVERY other table in this file has HueDivisions == 1 (so the
    // hue index is always 0 and multiplying by HueDivisions is a no-op) or HueDivisions ==
    // SaturationDivisions (so swapping the two strides in Entry's index arithmetic is numerically
    // invisible). Hue 2 x saturation 3, unequal and both above 1, is the only shape that can catch
    // Entry reading from the wrong stride.
    [Fact]
    public void AThreeDimensionalTable_HueAndSaturationStridesAreNotTransposed()
    {
        // Every entry is (0, 1, 1) except (v=0, h=1, s=2), which carries a distinct hue shift of 60.
        float[] entries =
        [
            0f,
            1f,
            1f, // h0 s0
            0f,
            1f,
            1f, // h0 s1
            0f,
            1f,
            1f, // h0 s2
            0f,
            1f,
            1f, // h1 s0
            0f,
            1f,
            1f, // h1 s1
            60f,
            1f,
            1f, // h1 s2 -- the only entry that differs
        ];
        var table = Table(2, 3, 1, entries);
        float r = 0f,
            g = 1f,
            b = 1f; // cyan: hue 180, saturation 1, value 1
        table.Apply(ref r, ref g, ref b);
        // Hue coordinate 1.0 lands on h index 1 (fraction 0); saturation coordinate 2.0 gives i0=1,
        // i1=2, fraction 1, so the sample takes (h=1, s=2) purely. Hue shift 60 -> 240 degrees, at
        // full saturation and value 1, is pure blue. Under a transposed index this entry is read from
        // the wrong offset -- (h=1, s=1), hue shift 0 -- landing back on cyan, unmissable against blue.
        Assert.Equal(0f, r, 4);
        Assert.Equal(0f, g, 4);
        Assert.Equal(1f, b, 4);
    }

    // D57. No corpus profile carries an encoding tag, so without a synthetic fixture the sRGB branch
    // ships exercised by no render at all. Under sRGB encoding the value scale applies to the ENCODED
    // value and the result is decoded back. A scale of 1 must still be a round trip; a scale above 1
    // must land ABOVE what the same scale would give linearly, because the sRGB curve is concave --
    // scaling 0.25 by 1.2 in the encoded domain decodes to 0.3730, against 0.3000 done linearly.
    // That direction is the whole reason the encoded path is worth distinguishing, and asserting it
    // backwards would fail against correct code.
    [Fact]
    public void AnSrgbEncodedTable_AppliesTheValueScaleInTheEncodedDomain()
    {
        var identity = Table(
            1,
            2,
            2,
            [0f, 1f, 1f, 0f, 1f, 1f, 0f, 1f, 1f, 0f, 1f, 1f],
            DcpTableEncoding.Srgb
        );
        float r = 0.25f,
            g = 0.1f,
            b = 0.05f;
        identity.Apply(ref r, ref g, ref b);
        Assert.Equal(0.25f, r, 4);

        var lifted = Table(
            1,
            2,
            2,
            [0f, 1f, 1.2f, 0f, 1f, 1.2f, 0f, 1f, 1.2f, 0f, 1f, 1.2f],
            DcpTableEncoding.Srgb
        );
        float lr = 0.25f,
            lg = 0.1f,
            lb = 0.05f;
        lifted.Apply(ref lr, ref lg, ref lb);
        Assert.True(lr > 0.25f, "the value scale must lift the pixel");
        Assert.True(
            lr > 0.25f * 1.2f,
            $"a scale applied in the sRGB-encoded domain must land ABOVE the linear result "
                + $"(0.3730 against 0.3000 for this input); got {lr}"
        );
        Assert.Equal(0.3730f, lr, 3);
    }

    // The specification says the encoding tags are "not applicable to a 2.5D table (i.e., where the
    // Value dimension is 1)", which is why Apply gates the encoded path on ValueDivisions > 1 as well
    // as the Encoding tag. A one-division value axis is degenerate for INDEXING regardless of encoding
    // (Split short-circuits to a single cell either way), but the guard also matters for APPLYING the
    // scale: without it, an Srgb-tagged table would still encode/decode the value even though the axis
    // carries no sampled information, producing a different number than the linear application.
    [Fact]
    public void AnSrgbEncodedTable_WithADegenerateValueAxis_IgnoresTheEncoding()
    {
        var table = Table(1, 2, 1, [0f, 1f, 1f, 0f, 1f, 2f], DcpTableEncoding.Srgb);
        float r = 0.25f,
            g = 0f,
            b = 0f;
        table.Apply(ref r, ref g, ref b);
        // Encoding ignored because ValueDivisions == 1: 0.25 * 2 = 0.5 in the linear domain. Wrongly
        // applying the encoding would encode 0.25 to about 0.5371, scale to 1.0742, and decode to
        // about 1.177 instead.
        Assert.Equal(0.5f, r, 4);
        Assert.Equal(0f, g, 4);
        Assert.Equal(0f, b, 4);
    }

    [Fact]
    public void Blend_InterpolatesEntrywiseAtTheGivenWeight()
    {
        var a = Table(1, 2, 1, [0f, 1f, 1f, 10f, 2f, 3f]);
        var b = Table(1, 2, 1, [0f, 1f, 1f, 20f, 4f, 5f]);
        var blended = DcpColorTable.Blend(a, b, 0.25);
        Assert.Equal(17.5f, blended.Entries[3], 4);
        Assert.Equal(3.5f, blended.Entries[4], 4);
        Assert.Equal(4.5f, blended.Entries[5], 4);
        Assert.Equal(1, blended.HueDivisions);
        Assert.Equal(2, blended.SaturationDivisions);
        Assert.Equal(1, blended.ValueDivisions);
        Assert.Equal(DcpTableEncoding.Linear, blended.Encoding);
    }

    // Blend's own doc comment says nothing about Encoding, and nothing in this file asserted it
    // before this test: a wrong Blend could hard-code either encoding and every other test here
    // would still pass. Srgb-encoded inputs are what discriminates from a hard-coded Linear default
    // -- the value 0 an uninitialised or forgotten Encoding parameter would silently take.
    [Fact]
    public void Blend_KeepsTheFirstTablesEncoding()
    {
        var a = Table(1, 2, 1, [0f, 1f, 1f, 10f, 2f, 3f], DcpTableEncoding.Srgb);
        var b = Table(1, 2, 1, [0f, 1f, 1f, 20f, 4f, 5f], DcpTableEncoding.Srgb);
        Assert.Equal(DcpTableEncoding.Srgb, DcpColorTable.Blend(a, b, 0.25).Encoding);
    }

    // ZeroSaturationIsIdentity is DERIVED from the entries, and a blend produces new entries, so the
    // flag must be read from the blended table rather than inherited from either input. Table a
    // satisfies the convention and table b does not: at weight 0.5 the blended zero-saturation value
    // scale is 1.5, so a blend that carried a's flag would take Apply's fast path on an exact grey
    // that a 1.5x scale should have lifted. The reverse arm -- all of a's entries under b's flag --
    // is what makes the test fail against a blend that carried b's flag instead.
    [Fact]
    public void Blend_DerivesZeroSaturationIsIdentity_FromTheBlendedEntries()
    {
        var a = Table(1, 2, 1, [0f, 1f, 1f, 10f, 2f, 3f]);
        var b = Table(1, 2, 1, [0f, 1f, 2f, 20f, 4f, 5f]);

        Assert.False(DcpColorTable.Blend(a, b, 0.5).ZeroSaturationIsIdentity);
        Assert.True(DcpColorTable.Blend(b, a, 0.0).ZeroSaturationIsIdentity);
    }
}
