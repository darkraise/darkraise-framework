using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

[Corpus]
public sealed class DcpReaderTests
{
    /// <summary>
    /// THE EXTERNAL ANCHOR. LibRaw's adobe_coeff table was compiled from Adobe's own D65 ColorMatrix2
    /// values times 10000, so a correctly parsed ColorMatrix2 for this body must equal that published
    /// entry. This is the assertion that proves the parser reads real numbers rather than
    /// self-consistent ones -- the same anchor that made v0.21's matrix reconstruction provable.
    /// Source: C:\Repositories\Community\LibRaw\src\tables\colordata.cpp, "ILCE-6400".
    /// </summary>
    [Fact]
    public void ColorMatrix2_MatchesLibRawsPublishedTableForThisBody()
    {
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());

        // PRESENCE FIRST: a dual-illuminant profile really was parsed, so the comparison below is
        // about numbers that were read rather than about a default-constructed record.
        Assert.NotNull(profile.ColorMatrix2);
        Assert.Equal(9, profile.ColorMatrix2!.Length);

        // The coefficients are exact integers over 10000, so a correct parse matches to about
        // 1e-8; the tolerance is tight enough that only a genuinely correct parse clears it.
        float[] published = [0.7657f, -0.2847f, -0.0607f, -0.4083f, 1.1966f, 0.2389f, -0.0684f, 0.1418f, 0.5844f];
        for (int i = 0; i < 9; i++)
            Assert.Equal(published[i], profile.ColorMatrix2[i], 1e-6);
    }

    [Fact]
    public void AProfileCarriesItsIdentityAndIlluminants()
    {
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());

        Assert.False(string.IsNullOrWhiteSpace(profile.ProfileName));
        Assert.Contains("6400", profile.UniqueCameraModel);
        // Adobe's own profiles use Standard A (17) and D65 (21) exclusively.
        Assert.Equal(17, profile.Illuminant1);
        Assert.Equal(21, profile.Illuminant2);
    }

    [Fact]
    public void AProfilesMatricesCarryNegativeCoefficients()
    {
        // The reason Task 2 exists: read unsigned, these become values near 4 billion.
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());

        Assert.Contains(profile.ColorMatrix1, v => v < 0f);
    }

    [Fact]
    public void AWrongMagic_IsRejected()
    {
        // PRESENCE CONTROL: the real corpus profile parses, so this rejection discriminates rather
        // than reflecting a reader that rejects everything.
        Assert.NotNull(DcpReader.Read(DcpTestCorpus.SonyAdobeStandard()));

        byte[] bytes = [.. DcpTestCorpus.SonyAdobeStandard()];
        bytes[2] = 0x2A; // ordinary TIFF magic, not a DCP
        bytes[3] = 0x00;

        Assert.Throws<MalformedFileException>(() => DcpReader.Read(bytes));
    }

    [Fact]
    public void ACancelledRead_Stops()
    {
        byte[] bytes = [.. DcpTestCorpus.SonyAdobeStandard()];

        Assert.Throws<OperationCanceledException>(() => DcpReader.Read(bytes, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void ATruncatedProfile_IsRejected()
    {
        byte[] whole = [.. DcpTestCorpus.SonyAdobeStandard()];

        Assert.Throws<MalformedFileException>(() => DcpReader.Read(whole.AsSpan(0, whole.Length / 2)));
    }

    /// <summary>
    /// A four-channel body's matrix has twelve entries. Truncating it to nine would silently render
    /// through the wrong coefficients, so it is refused outright.
    /// </summary>
    [Fact]
    public void ATwelveEntryMatrix_IsRejectedRatherThanTruncated()
    {
        var bytes = DcpTestFixtures.WithMatrixEntryCount(12);

        Assert.Throws<MalformedFileException>(() => DcpReader.Read(bytes));
    }

    [Fact]
    public void UnknownTags_AreSkippedRatherThanRejected()
    {
        // Real profiles carry hue and look tables this version ignores; the corpus file has them.
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());

        // ForwardMatrix2 (0xC715) is the last tag this version reads, and the two 32 KB hue tables
        // and the look table sit between it and ColorMatrix1. Reading it back proves the walk
        // stepped over those unknown tags rather than stopping or misaligning at the first one --
        // unlike ColorMatrix1, whose absence Read already refuses outright.
        Assert.NotNull(profile.ForwardMatrix2);
        Assert.Equal(9, profile.ForwardMatrix2!.Length);
        Assert.Contains(profile.ForwardMatrix2, v => v > 0f);
    }

    /// <summary>
    /// Adobe Standard profiles for this body carry no ProfileToneCurve tag, so an absent curve must
    /// read back as an empty array rather than as a null the colour code would have to guard.
    /// </summary>
    [Fact]
    public void AProfileWithoutAToneCurve_CarriesAnEmptyOne()
    {
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());

        ImmutableArray<PointD> curve = profile.ToneCurve;
        Assert.True(curve.IsEmpty);
    }

    /// <summary>
    /// THE POSITIVE CONTROL for the synthetic fixture family. Without it, a mistake in the hand-laid
    /// byte layout would make every malformed variant throw for the wrong reason while the whole
    /// suite still went green -- and the twelve-entry rule would be proving nothing.
    /// </summary>
    [Fact]
    public void ASyntheticWellFormedProfile_Parses()
    {
        var profile = DcpReader.Read(DcpTestFixtures.WellFormedMinimal());

        Assert.Equal(DcpTestFixtures.MinimalMatrix(), profile.ColorMatrix1);
        Assert.Contains(profile.ColorMatrix1, v => v < 0f);
        Assert.True(profile.ToneCurve.IsEmpty);
    }

    /// <summary>
    /// The presence half of the tone-curve pair. No real profile in the corpus carries a
    /// ProfileToneCurve tag, so this synthetic one is what exercises the FLOAT decode at all.
    /// </summary>
    [Fact]
    public void AToneCurve_IsReadAsPoints()
    {
        const int Points = 5;

        var profile = DcpReader.Read(DcpTestFixtures.WithToneCurve(Points));

        Assert.Equal(Points, profile.ToneCurve.Length);
        for (int i = 0; i < Points; i++)
        {
            var (x, y) = DcpTestFixtures.ToneCurvePoint(i, Points);
            Assert.Equal(x, profile.ToneCurve[i].X, 1e-6);
            Assert.Equal(y, profile.ToneCurve[i].Y, 1e-6);
        }
    }

    [Fact]
    public void AToneCurveWithAnOddFloatCount_IsRejected()
    {
        // PRESENCE CONTROL: the even-count curve above parses, so this rejection discriminates.
        byte[] bytes = DcpTestFixtures.WithToneCurve(4);
        Assert.Equal(4, DcpReader.Read(bytes).ToneCurve.Length);

        // The tag's declared float count sits at the entry's bytes 4..8; 7 floats cannot be pairs.
        bytes[10 + 12 + 4] = 7;

        var ex = Assert.Throws<MalformedFileException>(() => DcpReader.Read(bytes));
        Assert.Contains("tone-curve", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A degenerate X sequence is the quiet one. The spline downstream divides by the gaps between
    /// neighbouring X values, so a duplicate or descending X yields a full-length table of NaN rather
    /// than an exception, and Math.Clamp propagates NaN instead of catching it -- that table would
    /// then be read for every pixel. The profile is a user-supplied file, so it is refused here.
    /// </summary>
    [Theory]
    [InlineData(0.0f, 0.5f, 0.5f)] // duplicate
    [InlineData(0.0f, 0.6f, 0.4f)] // descending
    [InlineData(0.0f, 0.5f, float.NaN)] // non-finite
    [InlineData(0.0f, 0.5f, float.PositiveInfinity)]
    public void AToneCurveWithDegenerateXValues_IsRejected(float x0, float x1, float x2)
    {
        // PRESENCE CONTROL: the same three-point layout with increasing X parses, so each rejection
        // below discriminates on the X sequence rather than on the fixture's shape.
        Assert.Equal(3, DcpReader.Read(DcpTestFixtures.WithToneCurvePoints((0f, 0f), (0.5f, 0.6f), (1f, 1f))).ToneCurve.Length);

        var ex = Assert.Throws<MalformedFileException>(() =>
            DcpReader.Read(DcpTestFixtures.WithToneCurvePoints((x0, 0f), (x1, 0.6f), (x2, 1f)))
        );
        Assert.Contains("tone-curve", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>A non-finite Y is the same class: it reaches the spline's arithmetic and comes back
    /// out as a NaN table, so it is refused alongside a bad X.</summary>
    [Fact]
    public void AToneCurveWithANonFiniteY_IsRejected()
    {
        var ex = Assert.Throws<MalformedFileException>(() =>
            DcpReader.Read(DcpTestFixtures.WithToneCurvePoints((0f, 0f), (0.5f, float.NaN), (1f, 1f)))
        );
        Assert.Contains("tone-curve", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheShippedProfile_CarriesBothHueSatMapsAndALookTable()
    {
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());

        Assert.NotNull(profile.HueSatMap1);
        Assert.NotNull(profile.HueSatMap2);
        Assert.NotNull(profile.LookTable);

        Assert.Equal(90, profile.HueSatMap1!.HueDivisions);
        Assert.Equal(30, profile.HueSatMap1.SaturationDivisions);
        Assert.Equal(1, profile.HueSatMap1.ValueDivisions);
        Assert.Equal(8100, profile.HueSatMap1.Entries.Length);

        Assert.Equal(36, profile.LookTable!.HueDivisions);
        Assert.Equal(8, profile.LookTable.SaturationDivisions);
        Assert.Equal(16, profile.LookTable.ValueDivisions);
        Assert.Equal(13824, profile.LookTable.Entries.Length);

        // Neither encoding tag is present, so both default to linear.
        Assert.Equal(DcpTableEncoding.Linear, profile.HueSatMap1.Encoding);
        Assert.Equal(DcpTableEncoding.Linear, profile.LookTable.Encoding);

        // Every shipped table satisfies the specification's zero-saturation rule.
        Assert.True(profile.HueSatMap1.ZeroSaturationIsIdentity);
        Assert.True(profile.HueSatMap2!.ZeroSaturationIsIdentity);
        Assert.True(profile.LookTable.ZeroSaturationIsIdentity);
    }

    // Decoded independently from the file's own bytes rather than compared against this reader, so
    // this pins the tag's storage details rather than the reader's self-consistency: that a value
    // over four bytes resolves through the offset field rather than inline, that the floats are
    // little-endian, and that the reader copies the tag's nested-loop order verbatim rather than
    // reshaping it. Whether that storage order matches the stride order DcpColorTable indexes with is
    // a different property, covered by
    // DcpColorTableTests.AThreeDimensionalTable_HueAndSaturationStridesAreNotTransposed.
    [Theory]
    [InlineData(3, 17, 5)]
    [InlineData(11, 2, 6)]
    [InlineData(15, 6, 1)]
    public void TheLookTableEntries_MatchTheFilesOwnBytes(int v, int h, int s)
    {
        byte[] bytes = DcpTestCorpus.SonyAdobeStandard();
        var profile = DcpReader.Read(bytes);
        var table = profile.LookTable!;

        (int valueAt, _) = DcpTestCorpus.TagValueOffset(bytes, 0xC726);
        int index = ((((v * table.HueDivisions) + h) * table.SaturationDivisions) + s) * 3;
        for (int c = 0; c < 3; c++)
        {
            float expected = BitConverter.ToSingle(bytes, valueAt + ((index + c) * 4));
            Assert.Equal(expected, table.Entries[index + c]);
        }
    }

    // Pins the claim in DcpReader.cs that dims and data may arrive in either order: this fixture
    // writes the data tag first, which no other fixture and no corpus file does.
    [Fact]
    public void ADataTagBeforeItsDimsTag_StillReadsCorrectly()
    {
        var profile = DcpReader.Read(DcpTestFixtures.WithHueSatMapDataBeforeDims());
        Assert.NotNull(profile.HueSatMap1);
        Assert.Equal(4, profile.HueSatMap1!.HueDivisions);
        Assert.Equal(2, profile.HueSatMap1.SaturationDivisions);
        Assert.Equal(1, profile.HueSatMap1.ValueDivisions);
    }

    [Fact]
    public void AProfileWithNoTables_ReadsThemAsNull()
    {
        var profile = DcpReader.Read(DcpTestFixtures.WellFormedMinimal());
        Assert.Null(profile.HueSatMap1);
        Assert.Null(profile.HueSatMap2);
        Assert.Null(profile.LookTable);
    }

    // The specification: "If only one Hue/Saturation/Value table is included, then it is used
    // regardless of the selected white balance."
    [Fact]
    public void ASingleHueSatMap_IsLegal()
    {
        var profile = DcpReader.Read(DcpTestFixtures.WithSingleHueSatMap());
        Assert.NotNull(profile.HueSatMap1);
        Assert.Null(profile.HueSatMap2);
    }

    [Fact]
    public void AProfileCarryingAThirdHueSatMap_ReadsAsATwoTableProfile()
    {
        var profile = DcpReader.Read(DcpTestFixtures.WithThirdHueSatMap());
        Assert.NotNull(profile.HueSatMap1);
        Assert.NotNull(profile.HueSatMap2);

        // Entries[6] is cell 2's hue shift (v=0, h=1, s=0): 1.0 from data2's own TableData(4, 2, 1).
        // Data3's TableData(2, 4, 1) puts -2.0 there instead, so a reader that mistakenly routed
        // 0xCD39 into hueSatMapData2 would fail this rather than merely leaving it non-null.
        Assert.Equal(1f, profile.HueSatMap2!.Entries[6]);
    }

    [Fact]
    public void AnSrgbEncodingTag_IsCarriedOntoTheTable()
    {
        var profile = DcpReader.Read(DcpTestFixtures.WithLookTableEncoding(1));
        Assert.Equal(DcpTableEncoding.Srgb, profile.LookTable!.Encoding);
    }

    // Each map must come from ITS OWN tag. Nothing else in this suite can see a swap: the two
    // shipped tables have identical dimensions, so every shape assertion passes either way. Map 1 is
    // the illuminant-1 calibration and map 2 the illuminant-2 one, so crossing them applies the
    // tungsten calibration in daylight.
    [Fact]
    public void EachHueSatMap_ComesFromItsOwnTag()
    {
        byte[] bytes = DcpTestCorpus.SonyAdobeStandard();
        var profile = DcpReader.Read(bytes);

        (int at1, uint count1) = DcpTestCorpus.TagValueOffset(bytes, 0xC6FA);
        (int at2, uint count2) = DcpTestCorpus.TagValueOffset(bytes, 0xC6FB);
        Assert.Equal(count1, count2);

        // A float the two tags disagree on. Without one, the two assertions below could not fail.
        int differing = -1;
        for (int i = 0; i < count1 && differing < 0; i++)
        {
            if (BitConverter.ToSingle(bytes, at1 + (i * 4)) != BitConverter.ToSingle(bytes, at2 + (i * 4)))
            {
                differing = i;
            }
        }
        Assert.True(differing >= 0, "the two shipped hue/sat maps are byte-identical, so no test can tell them apart");

        Assert.Equal(BitConverter.ToSingle(bytes, at1 + (differing * 4)), profile.HueSatMap1!.Entries[differing]);
        Assert.Equal(BitConverter.ToSingle(bytes, at2 + (differing * 4)), profile.HueSatMap2!.Entries[differing]);
    }

    // Same shape as EachHueSatMap_ComesFromItsOwnTag, applied to the two forward matrices: decoded
    // independently from the file's own bytes rather than compared against this reader, at a
    // component the two tags' SRATIONAL pairs actually disagree on, so the assertions below could
    // not pass by accident. Without a discriminating component, a crossed 0xC714/0xC715 pair -- which
    // DcpProfile.ForwardMatrixAt would then interpolate backwards at every temperature -- would be
    // invisible to this test, the same way it is invisible to the rest of the suite today.
    [Fact]
    public void EachForwardMatrix_ComesFromItsOwnTag()
    {
        byte[] bytes = DcpTestCorpus.SonyAdobeStandard();
        var profile = DcpReader.Read(bytes);

        (int at1, uint count1) = DcpTestCorpus.TagValueOffset(bytes, 0xC714);
        (int at2, uint count2) = DcpTestCorpus.TagValueOffset(bytes, 0xC715);
        Assert.Equal(count1, count2);

        int differing = -1;
        for (int i = 0; i < count1 && differing < 0; i++)
        {
            if (DecodeSrational(bytes, at1, i) != DecodeSrational(bytes, at2, i))
            {
                differing = i;
            }
        }
        Assert.True(differing >= 0, "the two shipped forward matrices are identical, so no test can tell them apart");

        Assert.Equal(DecodeSrational(bytes, at1, differing), profile.ForwardMatrix1![differing]);
        Assert.Equal(DecodeSrational(bytes, at2, differing), profile.ForwardMatrix2![differing]);
    }

    // A SRATIONAL entry is numerator then denominator, both signed 32-bit little-endian, eight bytes
    // per component -- the same decode ReadMatrix performs, done here independently of the reader.
    private static float DecodeSrational(byte[] bytes, int at, int index)
    {
        int numerator = BitConverter.ToInt32(bytes, at + (index * 8));
        int denominator = BitConverter.ToInt32(bytes, at + (index * 8) + 4);
        return (float)((double)numerator / denominator);
    }

    /// <summary>
    /// Both tables, each with its own encoding tag at a DIFFERENT value. A fixture that sets only one
    /// encoding cannot see a reader that crosses 0xC7A3 and 0xC7A4.
    /// </summary>
    [Fact]
    public void EachEncodingTag_LandsOnItsOwnTable()
    {
        var profile = DcpReader.Read(DcpTestFixtures.WithSplitTableEncodings());
        Assert.Equal(DcpTableEncoding.Srgb, profile.HueSatMap1!.Encoding);
        // Map 2 shares HueSatMapEncoding with map 1 -- the specification defines one encoding tag for
        // the whole HueSatMap, not one per illuminant -- so this also catches the argument for map 2's
        // BuildTable call being wired to the wrong local (e.g. LookTableEncoding's).
        Assert.Equal(DcpTableEncoding.Srgb, profile.HueSatMap2!.Encoding);
        Assert.Equal(DcpTableEncoding.Linear, profile.LookTable!.Encoding);
    }

    [Theory]
    [MemberData(nameof(MalformedTableProfiles))]
    public void AMalformedTable_IsRefused(string expectedFragment, byte[] bytes)
    {
        var thrown = Assert.Throws<MalformedFileException>(() => DcpReader.Read(bytes));

        // The fragment, not merely the exception type: three of these rows differ ONLY in which
        // guard refuses them, and two of them are also refused -- for the wrong reason, by the
        // count check -- when their guard is deleted.
        Assert.Contains(expectedFragment, thrown.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, byte[]> MalformedTableProfiles() =>
        new()
        {
            { "require 24", DcpTestFixtures.WithHueSatMapCountMismatch() },
            { "declares dimensions (4, 1, 1)", DcpTestFixtures.WithHueSatMapDims(4, 1, 1) },
            { "declares dimensions (0, 2, 1)", DcpTestFixtures.WithHueSatMapDims(0, 2, 1) },
            { "declares dimensions (4, 2, 0)", DcpTestFixtures.WithHueSatMapDims(4, 2, 0) },
            { "with no dimensions", DcpTestFixtures.WithHueSatMapDataButNoDims() },
            { "with no data", DcpTestFixtures.WithHueSatMapDimsButNoData() },
            { "with no ProfileHueSatMapData1", DcpTestFixtures.WithHueSatMapTwoOnly() },
            { "declares encoding 7", DcpTestFixtures.WithLookTableEncoding(7) },
            { "not FLOAT", DcpTestFixtures.WithHueSatMapWrongType() },
            { "cell bound", DcpTestFixtures.WithOversizedHueSatMapDims() },
            { "non-finite number at entry 7", DcpTestFixtures.WithHueSatMapNumber(7, float.NaN) },
            { "non-finite number at entry 0", DcpTestFixtures.WithHueSatMapNumber(0, float.NegativeInfinity) },
            { "not LONG", DcpTestFixtures.WithHueSatMapDimsWrongType() },
            { "entries, not 3", DcpTestFixtures.WithHueSatMapDimsWrongCount() },
            { "defines one LONG", DcpTestFixtures.WithLookTableEncodingWrongType() },
            // Same fragment as "with no data" above, deliberately: this dims triple sits one cell
            // under the ceiling, so ReadDims accepts it and BuildTable refuses it for lack of data --
            // the identical generic message, since that message never names the dims values. A
            // tightened MaxTableCells refuses it in ReadDims instead, with the "cell bound" message,
            // which is what makes this row able to fail.
            { "with no data", DcpTestFixtures.WithHueSatMapDimsAtTheCeiling() },
        };
}
