using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// Hand-computed expectations for <see cref="DcpTableOracle"/>. Every literal below was worked out
/// with a calculator from the DNG 1.6 specification text (Chapter 6, "Applying the
/// Hue/Saturation/Value Mapping Table") before the oracle existed, so the oracle is checked against
/// arithmetic rather than against itself.
/// </summary>
public sealed class DcpTableOracleTests
{
    private const ushort HueSatMapDimsTag = 50937;
    private const ushort HueSatMapData1Tag = 50938;
    private const ushort HueSatMapData2Tag = 50939;
    private const ushort LookTableDimsTag = 50981;
    private const ushort LookTableDataTag = 50982;

    /// <summary>
    /// The synthetic 2x2x1 table used by cases A, B and C, in the specification's nested loop order
    /// (value outer, hue middle, saturation inner), each entry (hueShift, satScale, valScale).
    /// </summary>
    private static readonly float[] SyntheticTable =
    [
        0.0f,
        1.0f,
        1.0f, // v=0, h=0, s=0
        30.0f,
        2.0f,
        1.0f, // v=0, h=0, s=1
        0.0f,
        1.0f,
        1.0f, // v=0, h=1, s=0
        -30.0f,
        0.5f,
        1.0f, // v=0, h=1, s=1
    ];

    /// <summary>
    /// Case A. Input RGB (1, 0, 0) is pure red: HSV hue 0 degrees, saturation 1, value 1.
    /// HueDivisions 2 places the samples at 0 and 180 degrees, so the hue coordinate is
    /// 0 / 180 = 0.0 -- exactly hue index 0. SaturationDivisions 2 maps saturation to
    /// 1.0 * (2 - 1) = 1.0, exactly saturation index 1. ValueDivisions 1 is degenerate.
    /// The sampled entry is (v=0, h=0, s=1) = (+30, 2.0, 1.0).
    /// Hue     0 + 30 = 30 degrees.
    /// Sat     1.0 * 2.0 = 2.0, clipped to 1.0.
    /// Value   1.0 * 1.0 = 1.0.
    /// HSV(30, 1, 1) -> C = v*s = 1; h' = 30/60 = 0.5; X = C*(1 - |h' mod 2 - 1|) = 1*(1-0.5) = 0.5;
    /// m = v - C = 0. h' in [0,1) gives (C, X, 0) = (1.0, 0.5, 0.0).
    /// </summary>
    [Fact]
    public void Apply_SamplesTheHueZeroSaturationOneEntryExactly()
    {
        byte[] profile = BuildProfile(
            new Dictionary<ushort, uint[]> { [HueSatMapDimsTag] = [2, 2, 1] },
            new Dictionary<ushort, float[]> { [HueSatMapData1Tag] = SyntheticTable }
        );

        float r = 1.0f;
        float g = 0.0f;
        float b = 0.0f;
        DcpTableOracle.Apply(
            profile,
            HueSatMapDimsTag,
            HueSatMapData1Tag,
            1.0,
            secondDataTag: 0,
            ref r,
            ref g,
            ref b
        );

        Assert.Equal(1.0f, r, 5);
        Assert.Equal(0.5f, g, 5);
        Assert.Equal(0.0f, b, 5);
    }

    /// <summary>
    /// Case B. Input RGB (0, 1, 1) is cyan: HSV hue 180 degrees, saturation 1, value 1.
    /// The hue coordinate is 180 / 180 = 1.0, exactly hue index 1; saturation index 1 as in case A.
    /// The sampled entry is (v=0, h=1, s=1) = (-30, 0.5, 1.0).
    /// Hue     180 - 30 = 150 degrees.
    /// Sat     1.0 * 0.5 = 0.5 (below 1.0, so the clip in Chapter 6 step 6 does nothing).
    /// Value   1.0 * 1.0 = 1.0.
    /// HSV(150, 0.5, 1) -> C = v*s = 0.5; h' = 150/60 = 2.5; X = C*(1 - |2.5 mod 2 - 1|)
    /// = 0.5*(1 - 0.5) = 0.25; m = v - C = 0.5. h' in [2,3) gives (0, C, X) + m
    /// = (0.5, 1.0, 0.75).
    ///
    /// NOTE: the task brief predicted (0.0, 1.0, 0.5) for this case, which is HSV(150, 1.0, 1.0)
    /// -- it omits the 0.5 saturation scale factor that its own table entry carries. Chapter 6
    /// step 6 ("The saturation coordinate is modified by multiplying by the saturation scale
    /// factor, and then clipping to no more than 1.0", dng16 line 4217) applies the factor
    /// unconditionally, so the correct answer is the one computed above.
    /// </summary>
    [Fact]
    public void Apply_SamplesTheHueOneSaturationOneEntryExactly()
    {
        byte[] profile = BuildProfile(
            new Dictionary<ushort, uint[]> { [HueSatMapDimsTag] = [2, 2, 1] },
            new Dictionary<ushort, float[]> { [HueSatMapData1Tag] = SyntheticTable }
        );

        float r = 0.0f;
        float g = 1.0f;
        float b = 1.0f;
        DcpTableOracle.Apply(
            profile,
            HueSatMapDimsTag,
            HueSatMapData1Tag,
            1.0,
            secondDataTag: 0,
            ref r,
            ref g,
            ref b
        );

        Assert.Equal(0.5f, r, 5);
        Assert.Equal(1.0f, g, 5);
        Assert.Equal(0.75f, b, 5);
    }

    /// <summary>
    /// Case C, THE HUE WRAP. Input RGB (0.5, 0, 1): max = 1 (blue), min = 0, so value 1,
    /// saturation 1, and hue = 60 * (4 + (R - G) / C) = 60 * (4 + 0.5) = 270 degrees.
    /// The hue coordinate is 270 / 180 = 1.5: index 1 with fraction 0.5, and the upper neighbour
    /// wraps back to index 0 (Chapter 6 step 4, "Hue is indexed using wrap-around math",
    /// dng16 line 4213).
    /// hueShift = lerp(-30, +30, 0.5) = 0.0.
    /// satScale = lerp(0.5, 2.0, 0.5) = 1.25.
    /// Sat 1.0 * 1.25 = 1.25, clipped to 1.0. Value 1.0. Hue 270 + 0 = 270.
    /// HSV(270, 1, 1) is the input again, so the output is unchanged: (0.5, 0.0, 1.0).
    /// A table indexed WITHOUT wrap would clamp to division 1, take hueShift -30 and satScale 0.5,
    /// and return a different colour -- that is what this case exists to catch.
    /// </summary>
    [Fact]
    public void Apply_WrapsTheHueDimensionRatherThanClampingIt()
    {
        byte[] profile = BuildProfile(
            new Dictionary<ushort, uint[]> { [HueSatMapDimsTag] = [2, 2, 1] },
            new Dictionary<ushort, float[]> { [HueSatMapData1Tag] = SyntheticTable }
        );

        float r = 0.5f;
        float g = 0.0f;
        float b = 1.0f;
        DcpTableOracle.Apply(
            profile,
            HueSatMapDimsTag,
            HueSatMapData1Tag,
            1.0,
            secondDataTag: 0,
            ref r,
            ref g,
            ref b
        );

        Assert.Equal(0.5f, r, 5);
        Assert.Equal(0.0f, g, 5);
        Assert.Equal(1.0f, b, 5);
    }

    /// <summary>
    /// Two-table blend. Table two is table one with every hue shift negated, blended at weight 0.5,
    /// so every blended hue shift is zero and every blended scale factor is unchanged. Case A's
    /// input then keeps hue 0 while still picking up the (clipped) saturation scale, so the output
    /// is pure red again. This pins the blend direction: weight 1.0 means table one alone, so the
    /// blend is w*T1 + (1-w)*T2.
    /// </summary>
    [Fact]
    public void Apply_BlendsTwoTablesEntrywiseAtTheGivenWeight()
    {
        float[] negatedHue = (float[])SyntheticTable.Clone();
        for (int i = 0; i < negatedHue.Length; i += 3)
        {
            negatedHue[i] = -negatedHue[i];
        }

        byte[] profile = BuildProfile(
            new Dictionary<ushort, uint[]> { [HueSatMapDimsTag] = [2, 2, 1] },
            new Dictionary<ushort, float[]>
            {
                [HueSatMapData1Tag] = SyntheticTable,
                [HueSatMapData2Tag] = negatedHue,
            }
        );

        float r = 1.0f;
        float g = 0.0f;
        float b = 0.0f;
        DcpTableOracle.Apply(
            profile,
            HueSatMapDimsTag,
            HueSatMapData1Tag,
            0.5,
            HueSatMapData2Tag,
            ref r,
            ref g,
            ref b
        );

        Assert.Equal(1.0f, r, 5);
        Assert.Equal(0.0f, g, 5);
        Assert.Equal(0.0f, b, 5);
    }

    /// <summary>
    /// THE SATURATION DENOMINATOR. The specification never states how saturation maps onto division
    /// indices; the oracle chose sat * (SaturationDivisions - 1). Cases A to C cannot detect a wrong
    /// choice, because at saturation exactly 0.0 or 1.0 with SaturationDivisions 2 the rival formula
    /// sat * SaturationDivisions selects the same entry after clamping. Only a FRACTIONAL saturation
    /// separates them, which is what this case supplies.
    ///
    /// Table: HueDivisions 1 (so the hue axis is constant and cannot contribute),
    /// SaturationDivisions 3, ValueDivisions 1. Entries in nested order (v, h, s):
    ///   s=0 (  0, 1.0, 1.0)   -- the zero-saturation entry, value scale 1.0 as the tag requires
    ///   s=1 ( 60, 1.0, 1.0)
    ///   s=2 (  0, 1.0, 1.0)
    ///
    /// Input RGB (1, 0.5, 0.5): max 1, min 0.5, chroma 0.5, so hue 0 degrees, saturation 0.5,
    /// value 1.
    ///   CHOSEN formula: satCoord = 0.5 * (3 - 1) = 1.0, exactly index 1, hue shift +60.
    ///   RIVAL  formula: satCoord = 0.5 * 3       = 1.5, index 1 fraction 0.5, hue shift
    ///                   lerp(60, 0, 0.5) = +30.
    /// Under the chosen formula: hue 0 + 60 = 60, saturation 0.5 * 1.0 = 0.5, value 1.
    /// HSV(60, 0.5, 1) -> C = 0.5; h' = 1.0; X = 0.5*(1 - |1 mod 2 - 1|) = 0.5; m = 0.5;
    /// h' in [1,2) gives (X, C, 0) + m = (1.0, 1.0, 0.5).
    /// Under the rival formula the answer would be HSV(30, 0.5, 1) = (1.0, 0.75, 0.5), which differs
    /// in green -- so this assertion pins the denominator.
    /// </summary>
    [Fact]
    public void Apply_IndexesSaturationAgainstDivisionsMinusOne()
    {
        float[] table = [0.0f, 1.0f, 1.0f, 60.0f, 1.0f, 1.0f, 0.0f, 1.0f, 1.0f];
        byte[] profile = BuildProfile(
            new Dictionary<ushort, uint[]> { [HueSatMapDimsTag] = [1, 3, 1] },
            new Dictionary<ushort, float[]> { [HueSatMapData1Tag] = table }
        );

        float r = 1.0f;
        float g = 0.5f;
        float b = 0.5f;
        DcpTableOracle.Apply(
            profile,
            HueSatMapDimsTag,
            HueSatMapData1Tag,
            1.0,
            secondDataTag: 0,
            ref r,
            ref g,
            ref b
        );

        Assert.Equal(1.0f, r, 5);
        Assert.Equal(1.0f, g, 5);
        Assert.Equal(0.5f, b, 5);
    }

    /// <summary>
    /// THE VALUE AXIS. Cases A to C all use ValueDivisions 1, the degenerate case, so the trilinear
    /// blend along value never runs. Here ValueDivisions is 2 and the input value falls exactly
    /// halfway between the two divisions.
    ///
    /// Table: HueDivisions 1, SaturationDivisions 2, ValueDivisions 2. Nested order puts value in
    /// the outer loop, so the four entries are (v=0,s=0), (v=0,s=1), (v=1,s=0), (v=1,s=1):
    ///   v=0,s=0 (  0, 1.0, 1.0)
    ///   v=0,s=1 (  0, 1.0, 1.0)
    ///   v=1,s=0 (  0, 1.0, 1.0)
    ///   v=1,s=1 ( 90, 1.0, 1.0)
    ///
    /// Input RGB (0.5, 0, 0): hue 0, saturation 1, value 0.5.
    /// valCoord = 0.5 * (2 - 1) = 0.5, so value index 0 with fraction 0.5 -- strictly between the
    /// divisions. Saturation index 1 exactly. The hue shift is lerp(0, 90, 0.5) = 45.
    /// Hue 0 + 45 = 45; saturation 1 * 1.0 = 1; value 0.5 * 1.0 = 0.5.
    /// HSV(45, 1, 0.5) -> C = v*s = 0.5; h' = 0.75; X = 0.5*(1 - |0.75 - 1|) = 0.375; m = 0;
    /// h' in [0,1) gives (C, X, 0) = (0.5, 0.375, 0.0).
    /// Pinning value to either division alone would give a hue shift of 0 or 90 and a visibly
    /// different colour.
    /// </summary>
    [Fact]
    public void Apply_InterpolatesAlongTheValueAxis()
    {
        float[] table = [0.0f, 1.0f, 1.0f, 0.0f, 1.0f, 1.0f, 0.0f, 1.0f, 1.0f, 90.0f, 1.0f, 1.0f];
        byte[] profile = BuildProfile(
            new Dictionary<ushort, uint[]> { [HueSatMapDimsTag] = [1, 2, 2] },
            new Dictionary<ushort, float[]> { [HueSatMapData1Tag] = table }
        );

        float r = 0.5f;
        float g = 0.0f;
        float b = 0.0f;
        DcpTableOracle.Apply(
            profile,
            HueSatMapDimsTag,
            HueSatMapData1Tag,
            1.0,
            secondDataTag: 0,
            ref r,
            ref g,
            ref b
        );

        Assert.Equal(0.5f, r, 5);
        Assert.Equal(0.375f, g, 5);
        Assert.Equal(0.0f, b, 5);
    }

    /// <summary>
    /// THE REAL 3D LOOKTABLE. The shipped Sony profile's ProfileLookTable is (36, 8, 16) -- the
    /// genuinely three-dimensional table the engine will apply for real. The expectation below was
    /// computed independently, by a short Python reimplementation of Chapter 6 steps 2 to 8 reading
    /// the profile's raw bytes, not by this oracle.
    ///
    /// Input RGB (0.22, 0.34, 0.71): max is blue, so hue = 60*(4 + (R - G)/C) = 225.3061213 degrees,
    /// saturation 0.6901408, value 0.71. The indices are fractional in all three dimensions:
    ///   hue        225.3061213 * 36 / 360 = 22.530612  -> index 22, fraction 0.530612
    ///   saturation 0.6901408   * (8 - 1)  =  4.830986  -> index  4, fraction 0.830986
    ///   value      0.71        * (16 - 1) = 10.650000  -> index 10, fraction 0.650000
    /// The trilinear blend of the eight surrounding entries gives hue shift -8.7960077, saturation
    /// scale 1.0 and value scale 1.0 (Adobe's look table only bends hue here). Value index 10 alone
    /// would give -8.3652981 and index 11 alone -9.0279285, so the value axis is doing real work.
    /// Hue 225.3061213 - 8.7960077 = 216.5101136; saturation and value unchanged.
    /// HSV(216.5101136, 0.6901408, 0.71) -> (0.22, 0.4118341, 0.71).
    /// </summary>
    [Fact]
    public void Apply_MatchesAnIndependentComputationOnTheShippedLookTable()
    {
        byte[] profile = DcpTestCorpus.SonyAdobeStandard();

        float r = 0.22f;
        float g = 0.34f;
        float b = 0.71f;
        DcpTableOracle.Apply(
            profile,
            LookTableDimsTag,
            LookTableDataTag,
            1.0,
            secondDataTag: 0,
            ref r,
            ref g,
            ref b
        );

        Assert.Equal(0.22f, r, 4);
        Assert.Equal(0.4118341f, g, 4);
        Assert.Equal(0.71f, b, 4);
    }

    /// <summary>
    /// The clipValueAtOne switch. With a value scale of 2.0 and an achromatic input of 0.8, the
    /// scaled value is 1.6. The default (true) is Chapter 6 step 7 taken literally and clips it to
    /// 1.0; false leaves 1.6 so the engine's deliberate departure (decision D53) can be gated.
    /// Grey input means saturation 0 and hue 0, so the output is grey at the resulting value.
    /// </summary>
    [Fact]
    public void Apply_ClipsTheValueAtOneOnlyWhenAsked()
    {
        float[] table = [0.0f, 1.0f, 2.0f, 0.0f, 1.0f, 2.0f];
        byte[] profile = BuildProfile(
            new Dictionary<ushort, uint[]> { [HueSatMapDimsTag] = [1, 2, 1] },
            new Dictionary<ushort, float[]> { [HueSatMapData1Tag] = table }
        );

        float r = 0.8f;
        float g = 0.8f;
        float b = 0.8f;
        DcpTableOracle.Apply(
            profile,
            HueSatMapDimsTag,
            HueSatMapData1Tag,
            1.0,
            secondDataTag: 0,
            ref r,
            ref g,
            ref b
        );
        Assert.Equal(1.0f, r, 5);
        Assert.Equal(1.0f, g, 5);
        Assert.Equal(1.0f, b, 5);

        r = 0.8f;
        g = 0.8f;
        b = 0.8f;
        DcpTableOracle.Apply(
            profile,
            HueSatMapDimsTag,
            HueSatMapData1Tag,
            1.0,
            secondDataTag: 0,
            ref r,
            ref g,
            ref b,
            clipValueAtOne: false
        );
        Assert.Equal(1.6f, r, 5);
        Assert.Equal(1.6f, g, 5);
        Assert.Equal(1.6f, b, 5);
    }

    /// <summary>
    /// The shipped-profile smoke case: the oracle's own IFD parser reaches the real Adobe Standard
    /// profile's dimension tags without help from the engine's reader.
    /// </summary>
    [Fact]
    public void Dims_ReadsTheShippedSonyProfilesTableDimensions()
    {
        byte[] profile = DcpTestCorpus.SonyAdobeStandard();

        Assert.Equal((90, 30, 1), DcpTableOracle.Dims(profile, HueSatMapDimsTag));
        Assert.Equal((36, 8, 16), DcpTableOracle.Dims(profile, LookTableDimsTag));
        Assert.Equal(90 * 30 * 1 * 3, DcpTableOracle.Data(profile, HueSatMapData1Tag).Length);
        Assert.Equal(36 * 8 * 16 * 3, DcpTableOracle.Data(profile, LookTableDataTag).Length);
    }

    /// <summary>
    /// Builds a minimal little-endian TIFF/DCP byte array holding the given LONG and FLOAT tags in
    /// IFD 0. Entries must be written in ascending tag order, which is why both dictionaries are
    /// merged and sorted below.
    /// </summary>
    private static byte[] BuildProfile(
        Dictionary<ushort, uint[]> longTags,
        Dictionary<ushort, float[]> floatTags
    )
    {
        var entries = new List<(ushort Tag, ushort Type, uint Count, byte[] Payload)>();
        foreach (var (tag, values) in longTags)
        {
            byte[] payload = new byte[values.Length * 4];
            for (int i = 0; i < values.Length; i++)
            {
                BitConverter.GetBytes(values[i]).CopyTo(payload, i * 4);
            }
            entries.Add((tag, 4, (uint)values.Length, payload));
        }
        foreach (var (tag, values) in floatTags)
        {
            byte[] payload = new byte[values.Length * 4];
            for (int i = 0; i < values.Length; i++)
            {
                BitConverter.GetBytes(values[i]).CopyTo(payload, i * 4);
            }
            entries.Add((tag, 11, (uint)values.Length, payload));
        }
        entries.Sort((x, y) => x.Tag.CompareTo(y.Tag));

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)'I');
        writer.Write((byte)'I');
        writer.Write((ushort)0x4352); // The DCP magic number, in the TIFF version field.
        writer.Write(8u);

        uint heapOffset = (uint)(8 + 2 + (entries.Count * 12) + 4);
        var heap = new MemoryStream();
        writer.Write((ushort)entries.Count);
        foreach (var entry in entries)
        {
            writer.Write(entry.Tag);
            writer.Write(entry.Type);
            writer.Write(entry.Count);
            if (entry.Payload.Length <= 4)
            {
                byte[] inline = new byte[4];
                entry.Payload.CopyTo(inline, 0);
                writer.Write(inline);
            }
            else
            {
                writer.Write(heapOffset + (uint)heap.Length);
                heap.Write(entry.Payload, 0, entry.Payload.Length);
            }
        }
        writer.Write(0u);
        writer.Write(heap.ToArray());
        writer.Flush();
        return stream.ToArray();
    }
}
