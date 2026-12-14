using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

// One fact per tag type the ICC reader reads, each on bytes built by hand.
public sealed class IccTagTypeTests
{
    // sRGB's curve as parametricCurveType parameters g, a, b, c, d, with e and f for the types that have them.
    private const double G = 2.4;
    private const double A = 1 / 1.055;
    private const double B = 0.055 / 1.055;
    private const double C = 1 / 12.92;
    private const double D = 0.04045;
    private const double E = 0.25;
    private const double F = 0.125;

    private static IccCurve Curve(byte[] tag) => IccTags.ReadCurve(tag, new IccTableBudget(tag.Length))!;

    [Fact]
    public void CurveType_with_no_entry_is_the_identity()
    {
        IccCurve curve = Curve(IccProfileBuilder.CurveTag());

        foreach (double x in new[] { 0.0, 0.25, 0.5, 1.0 })
            Assert.Equal(x, curve.Evaluate(x));
    }

    [Fact]
    public void CurveType_with_one_entry_is_a_gamma()
    {
        IccCurve curve = Curve(IccProfileBuilder.GammaCurveTag(2.2));

        Assert.Equal(Math.Pow(0.5, 563 / 256.0), curve.Evaluate(0.5), 1e-12);
        Assert.Equal(Math.Pow(0.5, 2.2), curve.Evaluate(0.5), 1e-3);
        Assert.Equal(0.0, curve.Evaluate(0.0));
        Assert.Equal(1.0, curve.Evaluate(1.0));
    }

    [Fact]
    public void CurveType_with_more_entries_is_a_table()
    {
        IccCurve curve = Curve(IccProfileBuilder.CurveTag(0, 32768, 65535));

        Assert.Equal(0.25, curve.Evaluate(0.25), 1e-4);
        Assert.Equal(32768 / 65535.0, curve.Evaluate(0.5), 1e-4);
        Assert.Equal(0.0, curve.Evaluate(-1.0));
        Assert.Equal(1.0, curve.Evaluate(2.0));
        Assert.Equal(0.0, curve.Evaluate(double.NaN));
    }

    [Fact]
    public void CurveType_that_overruns_its_tag_is_unreadable()
    {
        byte[] tag = IccProfileBuilder.CurveTag(0, 65535);
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(8), 0xFFFFFFFF);

        Assert.Null(IccTags.ReadCurve(tag, new IccTableBudget(tag.Length)));
        Assert.Null(IccTags.ReadCurve(tag.AsSpan(0, 10), new IccTableBudget(tag.Length)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ParametricCurveType_follows_its_formula(int function)
    {
        double[] parameters = function switch
        {
            0 => [G],
            1 => [G, A, B],
            2 => [G, A, B, C],
            3 => [G, A, B, C, D],
            _ => [G, A, B, C, D, E, F],
        };
        IccCurve curve = Curve(IccProfileBuilder.ParametricCurveTag(function, parameters));

        const double High = 0.5;
        const double Low = 0.02;
        double power = Math.Pow((A * High) + B, G);
        (double high, double low) = function switch
        {
            0 => (Math.Pow(High, G), Math.Pow(Low, G)),
            1 => (power, Math.Pow((A * Low) + B, G)),
            2 => (power + C, Math.Pow((A * Low) + B, G) + C),
            3 => (power, C * Low),
            _ => (power + E, (C * Low) + F),
        };
        Assert.Equal(high, curve.Evaluate(High), 1e-4);
        Assert.Equal(low, curve.Evaluate(Low), 1e-4);
    }

    [Fact]
    public void ParametricCurveType_of_an_unknown_function_or_too_short_is_unreadable()
    {
        byte[] unknown = IccProfileBuilder.ParametricCurveTag(5, G, A, B, C, D, E, F);
        byte[] cut = IccProfileBuilder.ParametricCurveTag(4, G, A, B);

        Assert.Null(IccTags.ReadCurve(unknown, new IccTableBudget(unknown.Length)));
        Assert.Null(IccTags.ReadCurve(cut, new IccTableBudget(cut.Length)));
    }

    [Fact]
    public void XyzType_decodes_s15Fixed16()
    {
        byte[] tag = new byte[20];
        Encoding.ASCII.GetBytes("XYZ ", tag);
        for (int i = 0; i < 3; i++)
            BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(8 + (i * 4)), 0x00010000);

        Assert.Equal((1.0, 1.0, 1.0), IccTags.ReadXyz(tag));
        Assert.Equal((0.5, -1.0, 0.25), IccTags.ReadXyz(IccProfileBuilder.XyzTag(0.5, -1.0, 0.25)));
        Assert.Null(IccTags.ReadXyz(tag.AsSpan(0, 19)));
        Assert.Null(IccTags.ReadXyz(IccProfileBuilder.CurveTag(0, 0, 0, 0, 0, 0)));
    }

    [Fact]
    public void S15Fixed16ArrayType_decodes_its_values()
    {
        byte[] tag = new byte[8 + (9 * 4)];
        Encoding.ASCII.GetBytes("sf32", tag);
        for (int i = 0; i < 9; i++)
            BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(8 + (i * 4)), 0x00010000);

        Assert.Equal(Enumerable.Repeat(1.0, 9), IccTags.ReadS15Fixed16Array(tag, 9));
        Assert.Null(IccTags.ReadS15Fixed16Array(tag.AsSpan(0, 40), 9));
        Assert.Null(IccTags.ReadS15Fixed16Array(IccProfileBuilder.XyzTag(1, 1, 1), 3));
    }

    [Fact]
    public void TextDescriptionType_gives_the_description() =>
        Assert.Equal("a v2 name", IccTags.ReadDescription(IccProfileBuilder.TextDescriptionTag("a v2 name")));

    [Fact]
    public void MultiLocalizedUnicodeType_gives_the_description()
    {
        Assert.Equal("a v4 name", IccTags.ReadDescription(IccProfileBuilder.MultiLocalizedTag("a v4 name")));
        Assert.Equal("ein Name", IccTags.ReadDescription(IccProfileBuilder.MultiLocalizedTag("ein Name", "de", "DE")));
        Assert.Null(IccTags.ReadDescription(IccProfileBuilder.XyzTag(1, 1, 1)));
    }

    [Fact]
    public void Lut8Type_gives_its_grid_and_channels()
    {
        byte[] tag = IccProfileBuilder.Lut8Tag(4, 3, 5, v => [v[0], v[1], v[3]]);

        IccLut lut = Read(tag, 4, 3, deviceToPcs: true);

        Assert.Equal((4, 3), (lut.InputChannels, lut.OutputChannels));
        Assert.Equal(new[] { 5, 5, 5, 5 }, GridOf(lut));
        Assert.False(lut.IsLut16);
        AssertMaps(lut, [0.0f, 1.0f, 0.3f, 0.5f], [0.0f, 1.0f, 0.5f], 0.003f);
    }

    [Fact]
    public void Lut16Type_gives_its_grid_and_channels()
    {
        byte[] tag = IccProfileBuilder.Lut16Tag(3, 4, 7, v => [v[2], v[1], v[0], 0.5], curveEntries: 33);

        IccLut lut = Read(tag, 3, 4, deviceToPcs: false);

        Assert.Equal((3, 4), (lut.InputChannels, lut.OutputChannels));
        Assert.Equal(new[] { 7, 7, 7 }, GridOf(lut));
        Assert.True(lut.IsLut16);
        AssertMaps(lut, [0.1f, 0.4f, 0.9f], [0.9f, 0.4f, 0.1f, 0.5f], 0.0001f);
    }

    [Fact]
    public void LutAToBType_gives_its_grid_and_channels()
    {
        byte[] tag = IccProfileBuilder.LutAToBTag(4, 3, 6, v => [v[3], v[2], v[1]]);

        IccLut lut = Read(tag, 4, 3, deviceToPcs: true);

        Assert.Equal((4, 3), (lut.InputChannels, lut.OutputChannels));
        Assert.Equal(new[] { 6, 6, 6, 6 }, GridOf(lut));
        Assert.False(lut.IsLut16);
        AssertMaps(lut, [0.2f, 0.4f, 0.6f, 0.8f], [0.8f, 0.6f, 0.4f], 0.0001f);
        Assert.Null(IccTags.ReadLut(tag, 4, 3, deviceToPcs: false, new IccTableBudget(tag.Length)));
    }

    [Fact]
    public void LutBToAType_gives_its_grid_and_channels()
    {
        byte[] tag = IccProfileBuilder.LutBToATag(3, 4, 9, v => [v[0], v[1], v[2], 1 - v[0]]);

        IccLut lut = Read(tag, 3, 4, deviceToPcs: false);

        Assert.Equal((3, 4), (lut.InputChannels, lut.OutputChannels));
        Assert.Equal(new[] { 9, 9, 9 }, GridOf(lut));
        AssertMaps(lut, [0.25f, 0.5f, 0.75f], [0.25f, 0.5f, 0.75f, 0.75f], 0.0001f);
        Assert.Null(IccTags.ReadLut(tag, 3, 4, deviceToPcs: true, new IccTableBudget(tag.Length)));

        // Curves alone, as an identity Lab or XYZ profile holds them.
        byte[] curves = IccProfileBuilder.LutBToATag(3, 3, 0, null);
        IccLut identity = Read(curves, 3, 3, deviceToPcs: false);
        Assert.Empty(identity.Stages().OfType<IccGrid>());
        AssertMaps(identity, [0.25f, 0.5f, 0.75f], [0.25f, 0.5f, 0.75f], 0f);
    }

    [Fact]
    public void LutAToBType_applies_its_matrix_and_its_parametric_curves()
    {
        // B curves, the matrix and M curves of a three-channel table without a grid: M squares each channel, the
        // matrix halves it and adds a quarter, B is the identity.
        byte[] square = IccProfileBuilder.ParametricCurveTag(0, 2.0);
        byte[] identity = IccProfileBuilder.CurveTag();
        int curvesB = 32;
        int matrix = curvesB + (3 * identity.Length);
        int curvesM = matrix + 48;
        var tag = new byte[curvesM + (3 * square.Length)];
        Encoding.ASCII.GetBytes("mAB ", tag);
        tag[8] = 3;
        tag[9] = 3;
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(12), (uint)curvesB);
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(16), (uint)matrix);
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(20), (uint)curvesM);
        for (int i = 0; i < 3; i++)
        {
            identity.CopyTo(tag, curvesB + (i * identity.Length));
            square.CopyTo(tag, curvesM + (i * square.Length));
            BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(matrix + (i * 16)), 0x00008000);
            BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(matrix + 36 + (i * 4)), 0x00004000);
        }

        IccLut lut = Read(tag, 3, 3, deviceToPcs: true);

        AssertMaps(lut, [0.5f, 1.0f, 0.2f], [0.375f, 0.75f, 0.27f], 0.00001f);
    }

    [Fact]
    public void A_table_curve_is_bounded_at_every_input()
    {
        // (x - 0.5)^-8 from 0.5 up: zero or finite at each of the 8,193 points a curve is checked at, and past the
        // largest float just beside one of them, at the 16-bit value 32768.
        byte[] hostile = IccProfileBuilder.ParametricCurveTag(1, -8.0, 1.0, -0.5);
        byte[] identity = IccProfileBuilder.CurveTag();
        var tag = new byte[32 + hostile.Length + (2 * identity.Length)];
        IccProfileBuilder.LutAToBTag(3, 3, 0, null).AsSpan(0, 32).CopyTo(tag);
        hostile.CopyTo(tag, 32);
        identity.CopyTo(tag, 32 + hostile.Length);
        identity.CopyTo(tag, 32 + hostile.Length + identity.Length);
        Assert.True(double.IsInfinity((float)Curve(hostile).Evaluate(32768 / 65535f)));

        IccLut lut = Read(tag, 3, 3, deviceToPcs: true);

        var output = new float[3];
        foreach (float x in new[] { 32768 / 65535f, 0.5f, 0.75f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            lut.Interpolate([x, x, x], output);
            Assert.All(output, value => Assert.True(float.IsFinite(value), $"{value} at {x}"));
        }
        lut.Interpolate([32768 / 65535f, 0.25f, 0.25f], output);
        Assert.Equal(new[] { 1e22f, 0.25f, 0.25f }, output);
    }

    [Fact]
    public void A_table_that_does_not_fit_or_disagrees_on_channels_is_malformed()
    {
        byte[] lut16 = IccProfileBuilder.Lut16Tag(3, 3, 2, v => v);
        byte[] lut8 = IccProfileBuilder.Lut8Tag(3, 3, 2, v => v);
        byte[] lutAToB = IccProfileBuilder.LutAToBTag(3, 3, 2, v => v);

        Assert.Throws<MalformedFileException>(() => Read(lut16, 4, 3, deviceToPcs: true));
        Assert.Throws<MalformedFileException>(() => Read(lut8, 3, 4, deviceToPcs: false));
        Assert.Throws<MalformedFileException>(() => Read(lutAToB, 4, 3, deviceToPcs: true));
        Assert.Throws<MalformedFileException>(() => Read(lut16[..^1], 3, 3, deviceToPcs: true));
        Assert.Throws<MalformedFileException>(() => Read(lut8[..^1], 3, 3, deviceToPcs: true));
        Assert.Throws<MalformedFileException>(() => Read(lutAToB[..^1], 3, 3, deviceToPcs: true));
        Assert.Throws<MalformedFileException>(() => Read(lut16[..40], 3, 3, deviceToPcs: true));
        Assert.Throws<MalformedFileException>(() => Read(lutAToB[..20], 3, 3, deviceToPcs: true));

        // One grid point, a sample width that is neither one nor two bytes, a matrix past the end.
        byte[] onePoint = IccProfileBuilder.LutAToBTag(3, 3, 2, v => v);
        onePoint[32 + 36] = 1;
        Assert.Throws<MalformedFileException>(() => Read(onePoint, 3, 3, deviceToPcs: true));
        byte[] width = IccProfileBuilder.LutAToBTag(3, 3, 2, v => v);
        width[32 + 36 + 16] = 3;
        Assert.Throws<MalformedFileException>(() => Read(width, 3, 3, deviceToPcs: true));
        byte[] matrix = IccProfileBuilder.LutAToBTag(3, 3, 2, v => v);
        BinaryPrimitives.WriteUInt32BigEndian(matrix.AsSpan(16), (uint)(matrix.Length - 47));
        Assert.Throws<MalformedFileException>(() => Read(matrix, 3, 3, deviceToPcs: true));

        // A four-channel table whose stages cannot chain: curves for four inputs and nothing that makes three of them.
        byte[] unchained = IccProfileBuilder.LutAToBTag(4, 3, 2, v => [v[0], v[1], v[2]]);
        BinaryPrimitives.WriteUInt32BigEndian(unchained.AsSpan(24), 0);
        Assert.Throws<MalformedFileException>(() => Read(unchained, 4, 3, deviceToPcs: true));

        // More table than the budget of four bytes per profile byte allows.
        byte[] big = IccProfileBuilder.Lut8Tag(3, 3, 9, v => v);
        Assert.Throws<MalformedFileException>(() =>
            IccTags.ReadLut(big, 3, 3, deviceToPcs: true, new IccTableBudget(big.Length / 2))
        );
    }

    private static IccLut Read(byte[] tag, int inputs, int outputs, bool deviceToPcs) =>
        IccTags.ReadLut(tag, inputs, outputs, deviceToPcs, new IccTableBudget(tag.Length))
        ?? throw new InvalidOperationException("The tag is not a table type for that side.");

    private static int[] GridOf(IccLut lut) => lut.Stages().OfType<IccGrid>().Single().Points.ToArray();

    private static void AssertMaps(IccLut lut, float[] input, float[] expected, float tolerance)
    {
        var output = new float[expected.Length];
        lut.Interpolate(input, output);
        for (int i = 0; i < expected.Length; i++)
            Assert.True(
                Math.Abs(output[i] - expected[i]) <= tolerance,
                $"channel {i}: {output[i]} where {expected[i]} was expected"
            );
    }
}
