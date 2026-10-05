using System.Collections.Immutable;
using System.IO;
using System.Text;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// Camera profiles for the engine tests. Every profile here is synthetic, built procedurally so its
/// shape is auditable from this file alone -- with one deliberate exception,
/// <see cref="CameraStandardToneCurve"/>, which is transcribed from Adobe's own data because its whole
/// value is being a shape nobody chose.
/// The malformed ones produce the committed `assets/verification/corpus/malformed/*.dcp` regression
/// assets (see <c>RegenerateFixtures_Manual</c>), and <see cref="DcpMalformedCorpusTests"/> proves
/// the committed bytes still match them. They are built from a minimal synthetic profile rather than
/// from the 120 KB corpus file so the malformed corpus, which is plain git rather than LFS, stays
/// small. <see cref="WellFormedMinimal"/> is the positive control: it must parse, or the malformed
/// variants below would be rejected for a layout mistake rather than for the fault each names.
/// </summary>
internal static class DcpTestFixtures
{
    private const ushort DcpMagic = 0x4352;
    private const ushort TagUniqueCameraModel = 0xC614;
    private const ushort TagColorMatrix1 = 0xC621;
    private const ushort TagProfileName = 0xC6F8;
    private const ushort TypeAscii = 2;
    private const ushort TagProfileToneCurve = 0xC6FC;
    private const ushort TypeSrational = 10;
    private const ushort TypeFloat = 11;

    private const ushort TagProfileHueSatMapDims = 0xC6F9;
    private const ushort TagProfileHueSatMapData1 = 0xC6FA;
    private const ushort TagProfileHueSatMapData2 = 0xC6FB;

    // 52537 decimal. Verified against the DNG 1.6 specification, not guessed: it is NOT adjacent to
    // the other four table tags, which is exactly the kind of assumption that reads plausibly and is
    // wrong.
    private const ushort TagProfileHueSatMapData3 = 0xCD39;
    private const ushort TagProfileLookTableDims = 0xC725;
    private const ushort TagProfileLookTableData = 0xC726;
    private const ushort TagProfileHueSatMapEncoding = 0xC7A3;
    private const ushort TagProfileLookTableEncoding = 0xC7A4;
    private const ushort TypeShort = 3;
    private const ushort TypeLong = 4;

    /// <summary>
    /// A minimal profile carrying one ColorMatrix1 tag of <paramref name="entries"/> SRATIONAL
    /// values. Nine is well formed; twelve is a four-channel body's matrix, which this version
    /// refuses rather than truncating.
    /// </summary>
    internal static byte[] WithMatrixEntryCount(int entries) =>
        Build((TagColorMatrix1, TypeSrational, (uint)entries, Srationals(entries)));

    /// <summary>A well-formed minimal profile: the positive control, and the base the variants corrupt.</summary>
    internal static byte[] WellFormedMinimal() => WithMatrixEntryCount(9);

    /// <summary>
    /// A well-formed profile carrying the two ASCII tags the profile store indexes on, so a test can
    /// name a body and a profile that the one corpus file cannot: a second profile for the SAME body,
    /// or a profile for a different one.
    /// </summary>
    internal static byte[] WithNames(string profileName, string uniqueCameraModel) =>
        Build(
            (
                TagUniqueCameraModel,
                TypeAscii,
                (uint)(uniqueCameraModel.Length + 1),
                NulTerminated(uniqueCameraModel)
            ),
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileName, TypeAscii, (uint)(profileName.Length + 1), NulTerminated(profileName))
        );

    private static byte[] NulTerminated(string text)
    {
        var value = new byte[text.Length + 1];
        Encoding.ASCII.GetBytes(text, value);
        return value;
    }

    /// <summary>The nine coefficients <see cref="WellFormedMinimal"/> encodes, in order.</summary>
    internal static float[] MinimalMatrix()
    {
        var expected = new float[9];
        for (int i = 0; i < expected.Length; i++)
            expected[i] = (i - 4) / 10_000f;
        return expected;
    }

    /// <summary>
    /// A well-formed profile whose ProfileToneCurve carries <paramref name="points"/> x,y pairs of
    /// FLOAT. The corpus profile has no such tag, so this is the only presence case for that path.
    /// </summary>
    internal static byte[] WithToneCurve(int points) =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileToneCurve, TypeFloat, (uint)(points * 2), ToneCurveFloats(points))
        );

    /// <summary>
    /// A well-formed profile whose ProfileToneCurve carries exactly <paramref name="points"/>, so a
    /// test can lay out a degenerate curve -- duplicate, descending or non-finite X -- that
    /// <see cref="WithToneCurve"/>'s even ramp cannot express. Built in memory rather than committed
    /// to the malformed corpus, matching how the odd-float-count guard is covered.
    /// </summary>
    internal static byte[] WithToneCurvePoints(params (float X, float Y)[] points)
    {
        var value = new byte[points.Length * 8];
        for (int i = 0; i < points.Length; i++)
        {
            Write32(value, i * 8, unchecked((uint)BitConverter.SingleToInt32Bits(points[i].X)));
            Write32(
                value,
                (i * 8) + 4,
                unchecked((uint)BitConverter.SingleToInt32Bits(points[i].Y))
            );
        }
        return Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileToneCurve, TypeFloat, (uint)(points.Length * 2), value)
        );
    }

    /// <summary>
    /// A REAL <c>ProfileToneCurve</c>: the 128 points Adobe ships in
    /// <c>Sony ILCE-6400 Camera Standard.dcp</c>, transcribed to six decimal places from that profile's
    /// own <c>0xC6FC</c> tag. Every other fixture on this type is synthetic on purpose; this one is
    /// not, and the reason is a defect it exists to keep from coming back.
    ///
    /// <para>v0.22 first rendered a profile's curve as though it REPLACED the document's display
    /// encode, because spec §3.4 said to, and every unit test agreed -- the fixture those tests used
    /// was itself shaped like a display encode, so substituting one for the other looked right. No real
    /// curve has that shape. This one runs near the identity through its toe -- y(0.021368) = 0.024668,
    /// where an sRGB encode is already at 0.157480 -- and that gap is exactly what makes the two
    /// placements distinguishable by a rendered pixel. A hand-drawn fixture cannot be relied on to keep
    /// that property; Adobe's own data can.</para>
    ///
    /// <para>Ordered pairs, x then y, both in the unit interval. The x knots are NOT evenly spaced --
    /// Adobe packs them into the shadows -- which is another shape a procedural fixture would have got
    /// wrong.</para>
    /// </summary>
    internal static ImmutableArray<PointD> CameraStandardToneCurve()
    {
        var points = ImmutableArray.CreateBuilder<PointD>(CameraStandardCurve.Length / 2);
        for (int i = 0; i < CameraStandardCurve.Length; i += 2)
            points.Add(new PointD(CameraStandardCurve[i], CameraStandardCurve[i + 1]));
        return points.MoveToImmutable();
    }

    private static readonly double[] CameraStandardCurve =
    [
        0,
        0,
        0.000609,
        0.000178,
        0.001219,
        0.000312,
        0.001828,
        0.000444,
        0.002438,
        0.000822,
        0.003047,
        0.001185,
        0.003693,
        0.001787,
        0.004412,
        0.002829,
        0.005208,
        0.003221,
        0.006081,
        0.003777,
        0.007034,
        0.00459,
        0.00807,
        0.005583,
        0.009189,
        0.006753,
        0.010393,
        0.007831,
        0.011685,
        0.009421,
        0.013067,
        0.011328,
        0.014539,
        0.013219,
        0.016104,
        0.015848,
        0.017762,
        0.0183,
        0.019516,
        0.021497,
        0.021368,
        0.024668,
        0.023318,
        0.028698,
        0.025368,
        0.032756,
        0.027519,
        0.037201,
        0.029773,
        0.041203,
        0.032132,
        0.047211,
        0.034596,
        0.052622,
        0.037167,
        0.058407,
        0.039846,
        0.065384,
        0.042634,
        0.073022,
        0.045533,
        0.080785,
        0.048544,
        0.08987,
        0.051668,
        0.099743,
        0.054906,
        0.110174,
        0.058259,
        0.121518,
        0.061729,
        0.133397,
        0.065317,
        0.14533,
        0.069023,
        0.157226,
        0.07285,
        0.170003,
        0.076797,
        0.181779,
        0.080866,
        0.194793,
        0.085059,
        0.206898,
        0.089375,
        0.218824,
        0.093817,
        0.231917,
        0.098385,
        0.246086,
        0.10308,
        0.260034,
        0.107903,
        0.274319,
        0.112855,
        0.287914,
        0.117937,
        0.304705,
        0.123151,
        0.319565,
        0.128496,
        0.336707,
        0.133975,
        0.352918,
        0.139587,
        0.368578,
        0.145334,
        0.385144,
        0.151217,
        0.400328,
        0.157236,
        0.416726,
        0.163393,
        0.432632,
        0.169689,
        0.448541,
        0.176123,
        0.464776,
        0.182698,
        0.480582,
        0.189414,
        0.49467,
        0.196271,
        0.512004,
        0.203271,
        0.525148,
        0.210415,
        0.540684,
        0.217703,
        0.554499,
        0.225137,
        0.567525,
        0.232716,
        0.581094,
        0.240442,
        0.593647,
        0.248315,
        0.606701,
        0.256337,
        0.619849,
        0.264509,
        0.630916,
        0.27283,
        0.64522,
        0.281302,
        0.659138,
        0.289925,
        0.670513,
        0.298701,
        0.683325,
        0.307629,
        0.698152,
        0.316712,
        0.710995,
        0.325949,
        0.722266,
        0.335341,
        0.734794,
        0.344889,
        0.747116,
        0.354594,
        0.756052,
        0.364457,
        0.764255,
        0.374477,
        0.77469,
        0.384657,
        0.78436,
        0.394996,
        0.793024,
        0.405495,
        0.802108,
        0.416156,
        0.811084,
        0.426978,
        0.820904,
        0.437963,
        0.829699,
        0.449111,
        0.837604,
        0.460422,
        0.846245,
        0.471898,
        0.854025,
        0.483539,
        0.858529,
        0.495346,
        0.866124,
        0.50732,
        0.871124,
        0.51946,
        0.876167,
        0.531769,
        0.880268,
        0.544245,
        0.885739,
        0.556892,
        0.889891,
        0.569707,
        0.894018,
        0.582693,
        0.897776,
        0.595851,
        0.901916,
        0.60918,
        0.906049,
        0.622681,
        0.910652,
        0.636355,
        0.914084,
        0.650203,
        0.918072,
        0.664225,
        0.921597,
        0.678422,
        0.924644,
        0.692794,
        0.928905,
        0.707342,
        0.93136,
        0.722067,
        0.936149,
        0.736969,
        0.938327,
        0.75205,
        0.94344,
        0.767308,
        0.947096,
        0.782746,
        0.950089,
        0.798363,
        0.953961,
        0.814161,
        0.957188,
        0.83014,
        0.960599,
        0.8463,
        0.964118,
        0.862642,
        0.966926,
        0.879166,
        0.971705,
        0.895874,
        0.974394,
        0.912766,
        0.97951,
        0.929842,
        0.982238,
        0.947102,
        0.987764,
        0.964549,
        0.992147,
        0.982181,
        0.996556,
        1,
        1,
    ];

    /// <summary>The curve <see cref="WithToneCurve"/> encodes: an evenly spaced, gently lifted ramp.</summary>
    internal static (float X, float Y) ToneCurvePoint(int index, int points)
    {
        float x = index / (float)(points - 1);
        return (x, x * x);
    }

    /// <summary>
    /// A single-illuminant profile: no <c>ColorMatrix2</c>, so <see cref="DcpProfile.IsDualIlluminant"/>
    /// is false and every temperature takes <see cref="DcpProfile.ColorMatrix1"/> unchanged. Built as a
    /// <see cref="DcpProfile"/> record directly rather than through <c>DcpReader.Read</c> -- there is no
    /// TIFF layout to lay out here, only the shape the reader would have produced.
    /// </summary>
    internal static DcpProfile SingleIlluminant() =>
        new(
            ProfileName: "Single-Illuminant Test Profile",
            UniqueCameraModel: "Test Camera",
            Illuminant1: 17,
            Illuminant2: 0,
            ColorMatrix1: MinimalMatrix(),
            ColorMatrix2: null,
            ForwardMatrix1: null,
            ForwardMatrix2: null,
            ToneCurve: ImmutableArray<PointD>.Empty
        );

    /// <summary>
    /// <see cref="DcpProfile.IsDualIlluminant"/>'s OTHER false branch: two different, individually
    /// recognised illuminant codes (1, Daylight; 20, D55) that both resolve to 5500 K, rather than
    /// <see cref="SingleIlluminant"/>'s unmapped-code case. <c>ColorMatrix1</c> and <c>ColorMatrix2</c>
    /// deliberately differ, so a broken same-temperature guard that let interpolation run would return
    /// something other than <c>ColorMatrix1</c> and a test would catch it.
    /// </summary>
    internal static DcpProfile SameTemperatureDifferentCodes()
    {
        float[] matrix1 = MinimalMatrix();
        var matrix2 = new float[matrix1.Length];
        for (int i = 0; i < matrix1.Length; i++)
            matrix2[i] = matrix1[i] + 1f;

        return new(
            ProfileName: "Same-Temperature Test Profile",
            UniqueCameraModel: "Test Camera",
            Illuminant1: 1, // Daylight
            Illuminant2: 20, // D55
            ColorMatrix1: matrix1,
            ColorMatrix2: matrix2,
            ForwardMatrix1: null,
            ForwardMatrix2: null,
            ToneCurve: ImmutableArray<PointD>.Empty
        );
    }

    /// <summary>Ordinary TIFF magic (42) in place of a camera profile's 0x4352.</summary>
    internal static byte[] WithOrdinaryTiffMagic()
    {
        byte[] bytes = WellFormedMinimal();
        Write16(bytes, 2, 42);
        return bytes;
    }

    /// <summary>The same profile cut at its halfway byte: an interrupted copy.</summary>
    internal static byte[] Truncated()
    {
        byte[] whole = WellFormedMinimal();
        return whole[..(whole.Length / 2)];
    }

    /// <summary>Three LONGs, the layout every dims tag uses.</summary>
    private static byte[] Dims(int hue, int saturation, int value)
    {
        var bytes = new byte[12];
        BitConverter.TryWriteBytes(bytes.AsSpan(0), hue);
        BitConverter.TryWriteBytes(bytes.AsSpan(4), saturation);
        BitConverter.TryWriteBytes(bytes.AsSpan(8), value);
        return bytes;
    }

    /// <summary>
    /// A table body of <paramref name="hue"/> * <paramref name="saturation"/> * <paramref name="value"/>
    /// entries, each (hueShift, satScale, valScale). Every zero-saturation entry gets a value scale of
    /// exactly 1.0, so the fixture satisfies the specification's own rule unless a test deliberately
    /// builds one that does not.
    /// </summary>
    private static byte[] TableData(int hue, int saturation, int value)
    {
        var bytes = new byte[hue * saturation * value * 3 * 4];
        int at = 0;
        for (int v = 0; v < value; v++)
        {
            for (int h = 0; h < hue; h++)
            {
                for (int s = 0; s < saturation; s++)
                {
                    BitConverter.TryWriteBytes(bytes.AsSpan(at), (float)(h - s));
                    BitConverter.TryWriteBytes(bytes.AsSpan(at + 4), 1f + (0.01f * s));
                    BitConverter.TryWriteBytes(
                        bytes.AsSpan(at + 8),
                        s == 0 ? 1f : 1f + (0.02f * v)
                    );
                    at += 12;
                }
            }
        }
        return bytes;
    }

    private static uint Floats(int hue, int saturation, int value) =>
        (uint)(hue * saturation * value * 3);

    internal static byte[] WithSingleHueSatMap() =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapDims, TypeLong, 3u, Dims(4, 2, 1)),
            (TagProfileHueSatMapData1, TypeFloat, Floats(4, 2, 1), TableData(4, 2, 1))
        );

    // Data3 is built from DIFFERENT (hue, saturation) arguments than data1/data2 -- still 24 floats,
    // but different bytes. The two shapes are identical through cell 1 and first divergent at cell 2
    // (float index 6), which is why the corresponding test's assertion sits at Entries[6] and not at
    // Entries[0] or Entries[3] -- TableData's first TWO cells are always (0, 1, 1) and (-1, 1.01, 1)
    // regardless of dims, so anything checked before index 6 cannot distinguish which payload landed
    // where. Byte-identical payloads would let a reader that mistakenly routed 0xCD39 into
    // hueSatMapData1 or hueSatMapData2 pass unnoticed.
    internal static byte[] WithThirdHueSatMap() =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapDims, TypeLong, 3u, Dims(4, 2, 1)),
            (TagProfileHueSatMapData1, TypeFloat, Floats(4, 2, 1), TableData(4, 2, 1)),
            (TagProfileHueSatMapData2, TypeFloat, Floats(4, 2, 1), TableData(4, 2, 1)),
            (TagProfileHueSatMapData3, TypeFloat, Floats(4, 2, 1), TableData(2, 4, 1))
        );

    /// <summary>
    /// The data tag written BEFORE its dims tag -- reversed from every other fixture and the corpus,
    /// and from what a conforming TIFF's ascending tag order would produce (0xC6FA sorts above
    /// 0xC6F9). The reader does not enforce ascending IFD order and assembles tables after the whole
    /// loop rather than inside the switch, so this layout must still read correctly.
    /// </summary>
    internal static byte[] WithHueSatMapDataBeforeDims() =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapData1, TypeFloat, Floats(4, 2, 1), TableData(4, 2, 1)),
            (TagProfileHueSatMapDims, TypeLong, 3u, Dims(4, 2, 1))
        );

    internal static byte[] WithHueSatMapDims(int hue, int saturation, int value) =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapDims, TypeLong, 3u, Dims(hue, saturation, value)),
            (
                TagProfileHueSatMapData1,
                TypeFloat,
                Floats(Math.Max(hue, 1), Math.Max(saturation, 1), Math.Max(value, 1)),
                TableData(Math.Max(hue, 1), Math.Max(saturation, 1), Math.Max(value, 1))
            )
        );

    internal static byte[] WithHueSatMapCountMismatch() =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapDims, TypeLong, 3u, Dims(4, 2, 1)),
            (TagProfileHueSatMapData1, TypeFloat, Floats(4, 2, 2), TableData(4, 2, 2))
        );

    internal static byte[] WithHueSatMapDataButNoDims() =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapData1, TypeFloat, Floats(4, 2, 1), TableData(4, 2, 1))
        );

    internal static byte[] WithHueSatMapDimsButNoData() =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapDims, TypeLong, 3u, Dims(4, 2, 1))
        );

    internal static byte[] WithHueSatMapTwoOnly() =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapDims, TypeLong, 3u, Dims(4, 2, 1)),
            (TagProfileHueSatMapData2, TypeFloat, Floats(4, 2, 1), TableData(4, 2, 1))
        );

    internal static byte[] WithHueSatMapWrongType() =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapDims, TypeLong, 3u, Dims(4, 2, 1)),
            (TagProfileHueSatMapData1, TypeLong, Floats(4, 2, 1), TableData(4, 2, 1))
        );

    /// <summary>A LookTable with a stated encoding. Value 7 is out of range and must be refused.</summary>
    internal static byte[] WithLookTableEncoding(int encoding)
    {
        var value = new byte[4];
        BitConverter.TryWriteBytes(value.AsSpan(), encoding);
        return Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileLookTableDims, TypeLong, 3u, Dims(4, 2, 2)),
            (TagProfileLookTableData, TypeFloat, Floats(4, 2, 2), TableData(4, 2, 2)),
            (TagProfileLookTableEncoding, TypeLong, 1u, value)
        );
    }

    /// <summary>
    /// Both tables, each with its own encoding tag at a DIFFERENT value. A fixture that sets only
    /// one encoding cannot see a reader that crosses 0xC7A3 and 0xC7A4. Carries a
    /// ProfileHueSatMapData2 too, so HueSatMapEncoding's value can be checked against map 2 as well
    /// as map 1 -- otherwise the encoding argument passed to map 2's BuildTable call could be wrong
    /// and no test would notice, since no other fixture carries both an encoding tag and a data2 tag.
    /// </summary>
    internal static byte[] WithSplitTableEncodings()
    {
        var srgb = new byte[4];
        BitConverter.TryWriteBytes(srgb.AsSpan(), 1);
        return Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapDims, TypeLong, 3u, Dims(4, 2, 1)),
            (TagProfileHueSatMapData1, TypeFloat, Floats(4, 2, 1), TableData(4, 2, 1)),
            (TagProfileHueSatMapData2, TypeFloat, Floats(4, 2, 1), TableData(4, 2, 1)),
            (TagProfileLookTableDims, TypeLong, 3u, Dims(4, 2, 2)),
            (TagProfileLookTableData, TypeFloat, Floats(4, 2, 2), TableData(4, 2, 2)),
            (TagProfileHueSatMapEncoding, TypeLong, 1u, srgb),
            (TagProfileLookTableEncoding, TypeLong, 1u, new byte[4])
        );
    }

    /// <summary>
    /// Dimensions whose product wraps the unchecked 64-bit multiplication in BuildTable back to a
    /// small number -- exactly zero here, which matches the empty data tag below. Built directly
    /// rather than through WithHueSatMapDims, which would try to allocate a table of this size.
    /// </summary>
    internal static byte[] WithOversizedHueSatMapDims() =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapDims, TypeLong, 3u, Dims(4194304, 4194304, 4194304)),
            (TagProfileHueSatMapData1, TypeFloat, 0u, [])
        );

    internal static byte[] WithHueSatMapDimsWrongType() =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapDims, TypeShort, 3u, Dims(4, 2, 1)),
            (TagProfileHueSatMapData1, TypeFloat, Floats(4, 2, 1), TableData(4, 2, 1))
        );

    internal static byte[] WithHueSatMapDimsWrongCount() =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapDims, TypeLong, 2u, Dims(4, 2, 1)),
            (TagProfileHueSatMapData1, TypeFloat, Floats(4, 2, 1), TableData(4, 2, 1))
        );

    /// <summary>
    /// Dimensions exactly ONE CELL UNDER the ceiling MaxTableCells bounds ReadDims to: 699050 * 2 * 1
    /// = 1,398,100. ReadDims must accept this -- it is what the ceiling promises -- so BuildTable is
    /// what refuses it, for lack of a data tag, with the same generic message
    /// WithHueSatMapDimsButNoData produces. A ceiling set tighter than the true bound rejects this
    /// dims triple in ReadDims instead, with a different message, so this row is what proves the
    /// bound is not accidentally tighter than it claims to be. Allocates nothing large: Dims() writes
    /// three ints into a 12-byte array regardless of their value.
    /// </summary>
    internal static byte[] WithHueSatMapDimsAtTheCeiling() =>
        Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileHueSatMapDims, TypeLong, 3u, Dims(699050, 2, 1))
        );

    internal static byte[] WithLookTableEncodingWrongType()
    {
        var value = new byte[4];
        BitConverter.TryWriteBytes(value.AsSpan(), 1);
        return Build(
            (TagColorMatrix1, TypeSrational, 9u, Srationals(9)),
            (TagProfileLookTableDims, TypeLong, 3u, Dims(4, 2, 2)),
            (TagProfileLookTableData, TypeFloat, Floats(4, 2, 2), TableData(4, 2, 2)),
            (TagProfileLookTableEncoding, TypeShort, 1u, value)
        );
    }

    internal static string MalformedDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
        {
            dir = dir.Parent;
        }
        return Path.Combine(dir!.FullName, "assets/verification/corpus/malformed");
    }

    // Deliberately NOT a test: no [Fact], so nothing regenerates the committed corpus as a side
    // effect of running the suite. To rewrite the fixtures after changing a builder above, add a
    // temporary [Fact], run this one method, diff the result, then remove the [Fact].
    private static void RegenerateFixtures_Manual()
    {
        string dir = MalformedDir();
        File.WriteAllBytes(Path.Combine(dir, "dcp-wrong-magic.dcp"), WithOrdinaryTiffMagic());
        File.WriteAllBytes(Path.Combine(dir, "dcp-truncated.dcp"), Truncated());
        File.WriteAllBytes(
            Path.Combine(dir, "dcp-twelve-entry-matrix.dcp"),
            WithMatrixEntryCount(12)
        );
        File.WriteAllBytes(
            Path.Combine(dir, "dcp-table-count-mismatch.dcp"),
            WithHueSatMapCountMismatch()
        );
        File.WriteAllBytes(
            Path.Combine(dir, "dcp-table-saturation-one.dcp"),
            WithHueSatMapDims(4, 1, 1)
        );
        File.WriteAllBytes(
            Path.Combine(dir, "dcp-table-data-without-dims.dcp"),
            WithHueSatMapDataButNoDims()
        );
        File.WriteAllBytes(Path.Combine(dir, "dcp-huesatmap-two-only.dcp"), WithHueSatMapTwoOnly());
    }

    // Lays out a TIFF container holding one IFD. A value of four bytes or fewer is written INLINE,
    // into the entry's own last four bytes, matching how DcpReader computes valueAt (size <= 4 reads
    // from the entry itself); a longer value is written to the value area past the entries instead.
    private static byte[] Build(
        params (ushort Tag, ushort Type, uint Count, byte[] Value)[] entries
    )
    {
        int valueArea = 10 + (entries.Length * 12) + 4; // header, entry count, entries, next-IFD
        int total = valueArea;
        foreach (var e in entries)
        {
            if (e.Value.Length > 4)
                total += e.Value.Length;
        }

        var bytes = new byte[total];
        "II"u8.CopyTo(bytes);
        Write16(bytes, 2, DcpMagic);
        Write32(bytes, 4, 8); // IFD0 sits immediately after the header
        Write16(bytes, 8, (ushort)entries.Length);

        int at = valueArea;
        for (int i = 0; i < entries.Length; i++)
        {
            int entryAt = 10 + (i * 12);
            Write16(bytes, entryAt, entries[i].Tag);
            Write16(bytes, entryAt + 2, entries[i].Type);
            Write32(bytes, entryAt + 4, entries[i].Count);
            if (entries[i].Value.Length <= 4)
            {
                entries[i].Value.CopyTo(bytes, entryAt + 8);
            }
            else
            {
                Write32(bytes, entryAt + 8, (uint)at);
                entries[i].Value.CopyTo(bytes, at);
                at += entries[i].Value.Length;
            }
        }
        Write32(bytes, 10 + (entries.Length * 12), 0); // no next IFD
        return bytes;
    }

    private static byte[] Srationals(int entries)
    {
        var value = new byte[entries * 8];
        for (int i = 0; i < entries; i++)
        {
            // Numerators straddle zero, so a fixture read through unsigned accessors would show the
            // near-4-billion values that motivate SafeBinaryReader's signed reads.
            Write32(value, i * 8, unchecked((uint)(i - 4)));
            Write32(value, (i * 8) + 4, 10_000);
        }
        return value;
    }

    private static byte[] ToneCurveFloats(int points)
    {
        var value = new byte[points * 8];
        for (int i = 0; i < points; i++)
        {
            var (x, y) = ToneCurvePoint(i, points);
            Write32(value, i * 8, (uint)BitConverter.SingleToInt32Bits(x));
            Write32(value, (i * 8) + 4, (uint)BitConverter.SingleToInt32Bits(y));
        }
        return value;
    }

    private static void Write16(byte[] bytes, int at, ushort value)
    {
        bytes[at] = (byte)value;
        bytes[at + 1] = (byte)(value >> 8);
    }

    private static void Write32(byte[] bytes, int at, uint value)
    {
        bytes[at] = (byte)value;
        bytes[at + 1] = (byte)(value >> 8);
        bytes[at + 2] = (byte)(value >> 16);
        bytes[at + 3] = (byte)(value >> 24);
    }
}
