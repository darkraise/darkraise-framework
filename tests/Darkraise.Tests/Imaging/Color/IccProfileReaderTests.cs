using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class IccProfileReaderTests
{
    private static ColorProfile Read(string name) => ColorProfile.Parse(IccFixtures.Bytes(name));

    [Fact]
    public void Srgb_IsAnRgbProfileWhoseCurveDecodesLikeSrgb()
    {
        var profile = Read("srgb.icc");

        Assert.Equal(ColorSpaceClass.Rgb, profile.ColorSpace);
        foreach (float encoded in new[] { 0f, 0.02f, 0.25f, 0.5f, 0.75f, 1f })
            Assert.True(Math.Abs(Srgb.Decode(encoded) - profile.Trc.Red.ToLinear(encoded)) < 0.001f);
    }

    [Theory]
    [InlineData("gamma-1.8.icc", 1.8)]
    [InlineData("gamma-2.2.icc", 2.2)]
    [InlineData("v2-gamma-2.2.icc", 2.2)]
    public void PureGamma_DecodesAsAPower(string name, double gamma)
    {
        var profile = Read(name);

        foreach (float x in new[] { 0.1f, 0.5f, 0.9f })
            Assert.True(Math.Abs(Math.Pow(x, gamma) - profile.Trc.Green.ToLinear(x)) < 0.001);
    }

    [Fact]
    public void Primaries_MatchTheBuiltInSrgbMatrix()
    {
        var profile = Read("gamma-2.2.icc");

        // sRGB primaries and white, so the adapted matrix is the built-in one to the colorants'
        // s15Fixed16 precision. Columns are recovered by applying unit vectors (Matrix3 has no
        // element accessor), with IccProfileLoadTests' tolerance.
        const float tolerance = 0.003f;
        foreach ((float r, float g, float b) in ((float, float, float)[])[(1, 0, 0), (0, 1, 0), (0, 0, 1)])
        {
            profile.RgbToXyz.Apply(r, g, b, out float ax, out float ay, out float az);
            Matrix3.SRgbToXyz.Apply(r, g, b, out float ex, out float ey, out float ez);
            Assert.True(
                Math.Abs(ax - ex) < tolerance && Math.Abs(ay - ey) < tolerance && Math.Abs(az - ez) < tolerance,
                $"primary ({r},{g},{b}) mapped to ({ax},{ay},{az}), expected about ({ex},{ey},{ez})"
            );
        }
    }

    [Fact]
    public void Gray_ReadsItsCurveAndHasNoMatrix()
    {
        var profile = Read("gray.icc");

        Assert.Equal(ColorSpaceClass.Gray, profile.ColorSpace);
        Assert.False(profile.IsMatrixShaper);
        foreach (float x in new[] { 0.1f, 0.5f, 0.9f })
            Assert.True(Math.Abs(Math.Pow(x, 2.2) - profile.GrayTrc!.ToLinear(x)) < 0.001);
        Assert.Throws<InvalidOperationException>(() => profile.RgbToXyz);
        Assert.Throws<InvalidOperationException>(() => profile.Trc);
    }

    [Theory]
    [InlineData("desc-multilang-us.icc", "Profile US")]
    [InlineData("desc-multilang-gb.icc", "Profile GB")]
    [InlineData("desc-multilang-none.icc", "Profil")]
    [InlineData("desc-empty.icc", "")]
    public void Description_PicksEnUsThenEnThenTheFirstRecord(string name, string expected) =>
        Assert.Equal(expected, Read(name).Description);

    [Fact]
    public void Id_IsAContentHash()
    {
        var a = Read("srgb.icc");
        var b = ColorProfile.Parse(IccFixtures.Bytes("srgb.icc"));
        var c = Read("gamma-2.2.icc");

        Assert.Equal(a.Id, b.Id);
        Assert.NotEqual(a.Id, c.Id);
        Assert.StartsWith("icc:", a.Id.Name);
    }

    [Theory]
    [InlineData("bad-truncated.icc")]
    [InlineData("bad-magic.icc")]
    public void AnUnreadableHeader_IsMalformed(string name) => Assert.Throws<MalformedFileException>(() => Read(name));

    [Fact]
    public void MoreTagsThanTheLimit_IsOverALimit() => Assert.Throws<LimitExceededException>(() => Read("bad-too-many-tags.icc"));

    [Fact]
    public void AnEmptyBuffer_IsMalformed() =>
        Assert.Throws<MalformedFileException>(() => ColorProfile.Parse(ReadOnlyMemory<byte>.Empty));

    [Theory]
    [InlineData("bad-colorant-past-end.icc")]
    [InlineData("bad-colorspace.icc")]
    public void AMissingColorantOrAnUnknownSpace_IsUnsupported(string name) =>
        Assert.Throws<UnsupportedFormatException>(() => Read(name));

    [Theory]
    [InlineData("bad-trc-past-end.icc")]
    [InlineData("bad-trc-zero-size.icc")]
    [InlineData("bad-curve-count.icc")]
    public void AnUnreadableRedCurve_FallsBackToSrgb(string name) => Assert.Same(SrgbToneCurve.Instance, Read(name).Trc.Red);

    // The description tag's payload, patched in place: a hostile count or record size must never
    // reach a slice, whatever it multiplies to.
    private static byte[] WithDescriptionPayload(string fixture, params (int At, uint Value)[] patches)
    {
        byte[] bytes = IccFixtures.Bytes(fixture);
        int tagCount = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(128));
        for (int i = 0; i < tagCount; i++)
        {
            int entry = 132 + (i * 12);
            if (BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(entry)) != 0x64657363)
                continue;
            int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(entry + 4));
            foreach (var (at, value) in patches)
                BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset + at), value);
            return bytes;
        }
        throw new InvalidOperationException($"{fixture} has no description tag.");
    }

    [Theory]
    [InlineData(0xFFFFFFFFu, 0xFFFFFFFFu)]
    [InlineData(0x80000000u, 0x80000000u)]
    [InlineData(0xFFFFFFFFu, 12u)]
    [InlineData(2u, 0xFFFFFFFFu)]
    public void AMultiLocalizedDescription_WhoseRecordsOverflowTheTag_FallsBackToTheDefaultName(uint count, uint recordSize)
    {
        var profile = ColorProfile.Parse(WithDescriptionPayload("desc-multilang-us.icc", (8, count), (12, recordSize)));

        Assert.Equal("Embedded ICC profile", profile.Description);
    }

    [Fact]
    public void ATextDescription_WhoseLengthOverrunsTheTag_FallsBackToTheDefaultName()
    {
        var profile = ColorProfile.Parse(WithDescriptionPayload("v2-srgb.icc", (8, 0xFFFFFFFFu)));

        Assert.Equal("Embedded ICC profile", profile.Description);
    }

    private static void AssertCurve(string name, Func<double, double> expected, double tolerance)
    {
        var curve = Read(name).Trc.Green;
        foreach (float x in new[] { 0.01f, 0.1f, 0.25f, 0.5f, 0.75f, 0.9f, 1f })
            Assert.True(
                Math.Abs(expected(x) - curve.ToLinear(x)) < tolerance,
                $"{name} at {x}: expected {expected(x)}, got {curve.ToLinear(x)}"
            );
    }

    // ICC parametric function 1: Y = (aX + b)^g, with g 2.2, a 0.95, b 0.05.
    [Fact]
    public void ParametricFunction1_DecodesAsAScaledPower() =>
        AssertCurve("para-type1.icc", x => Math.Pow((0.95 * x) + 0.05, 2.2), 0.002);

    // Function 2 adds c: Y = (aX + b)^g + c, with c 0.01.
    [Fact]
    public void ParametricFunction2_AddsItsOffset() =>
        AssertCurve("para-type2.icc", x => Math.Pow((0.95 * x) + 0.05, 2.2) + 0.01, 0.002);

    // Function 3 with sRGB's constants is the sRGB decode.
    [Fact]
    public void ParametricFunction3_WithSrgbConstants_DecodesLikeSrgb() =>
        AssertCurve("para-type3.icc", x => Srgb.Decode((float)x), 0.002);

    // Function 4 with sRGB's constants and f 0.001: the linear toe starts at 0.001 rather than 0.
    [Fact]
    public void ParametricFunction4_RaisesTheToeByItsOffset() =>
        AssertCurve("para-type4.icc", x => x >= 0.04045 ? Srgb.Decode((float)x) : (x / 12.92) + 0.001, 0.0004);

    [Fact]
    public void ATabulatedCurve_InterpolatesItsEntries() => AssertCurve("table-256.icc", x => x * x, 0.002);

    [Fact]
    public void AV2Srgb_DecodesLikeSrgb() => AssertCurve("v2-srgb.icc", x => Srgb.Decode((float)x), 0.002);

    [Fact]
    public void ANonAsciiDescription_IsFoldedToLatin1BytesAndQuestionMarks() =>
        Assert.Equal("Caf� profil ?", Read("desc-non-ascii.icc").Description);

    [Fact]
    public void AV2TextDescription_IsRead() => Assert.Equal("sRGB built-in", Read("v2-srgb.icc").Description);

    // para-type1.icc's three TRC tags share one parametricCurveType payload. Patching the green tag's
    // function to 0 and its exponent to -1.0 makes the sample at x = 0 Pow(0, -1) = +Infinity.
    private static byte[] WithGreenCurvePayload(string fixture, params (int At, uint Value)[] patches)
    {
        byte[] bytes = IccFixtures.Bytes(fixture);
        int tagCount = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(128));
        for (int i = 0; i < tagCount; i++)
        {
            int entry = 132 + (i * 12);
            if (BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(entry)) != 0x67545243) // gTRC
                continue;
            int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(entry + 4));
            foreach (var (at, value) in patches)
                BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset + at), value);
            return bytes;
        }
        throw new InvalidOperationException($"{fixture} has no green curve tag.");
    }

    [Fact]
    public void AParametricCurveWithANegativeExponent_IsAMalformedProfile()
    {
        byte[] hostile = WithGreenCurvePayload("para-type1.icc", (8, 0u), (12, 0xFFFF0000u));

        var ex = Assert.Throws<MalformedFileException>(() => ColorProfile.Parse(hostile));
        Assert.Contains("non-finite", ex.Message, StringComparison.Ordinal);
    }
}
