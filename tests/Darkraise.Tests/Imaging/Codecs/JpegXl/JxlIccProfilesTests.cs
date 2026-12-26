using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// JxlIccProfiles against the profiles libjxl 0.11.2's djxl wrote for the synthetic corpus rows, one per enumerated
// encoding; each encoding is the row's as jxlinfo prints it.
public sealed class JxlIccProfilesTests
{
    [Theory]
    [InlineData("srgb", "synth-enc-srgb-lossless")]
    [InlineData("display-p3", "synth-enc-display-p3-lossless")]
    [InlineData("rec2020", "synth-enc-rec2020-lossless")]
    [InlineData("custom", "synth-enc-custom-lossless")]
    [InlineData("linear", "synth-enc-linear-lossless")]
    [InlineData("gamma", "synth-enc-gamma-lossless")]
    [InlineData("dci", "synth-enc-dci-lossless")]
    [InlineData("709", "synth-enc-709-lossless")]
    [InlineData("pq", "synth-enc-pq-lossless")]
    [InlineData("hlg", "synth-enc-hlg-lossless")]
    [InlineData("gray", "synth-mc-gray8")]
    public void Profile_equals_djxl(string encodingName, string caseId)
    {
        JxlColorEncoding encoding = Encoding(encodingName);
        byte[] expected = File.ReadAllBytes(
            VerificationAssets.Path(Path.Combine("conformance", "jpeg-xl", "cases", caseId, "reference.icc"))
        );

        byte[]? actual = JxlIccProfiles.Create(encoding);

        Assert.NotNull(actual);
        Assert.True(JxlProfileComparison.WrittenByLibjxl0112(expected));
        Assert.Null(JxlProfileComparison.Compare(actual, expected));
        if (encoding.Transfer is not (JxlTransfer.Pq or JxlTransfer.Hlg))
            Assert.Equal(expected, actual);
        Assert.Equal(DescriptionTag(expected), JxlIccProfiles.Description(encoding));
    }

    [Fact]
    public void No_profile_where_libjxl_writes_none()
    {
        JxlColorEncoding srgb = JxlColorEncoding.Srgb;

        Assert.Null(JxlIccProfiles.Create(srgb with { WantIcc = true }));
        Assert.Null(JxlIccProfiles.Create(srgb with { ColorSpace = JxlColorSpace.Xyb }));
        Assert.Null(JxlIccProfiles.Create(srgb with { ColorSpace = JxlColorSpace.Unknown }));
        Assert.Null(JxlIccProfiles.Create(srgb with { Transfer = JxlTransfer.Unknown }));
        Assert.Null(JxlIccProfiles.Create(srgb with { WhitePoint = JxlWhitePoint.Custom, White = new(300_000, 0) }));
    }

    // Custom primaries leave PQ to a 64-entry curv TRC and an XYZ connection space, with no cicp tag.
    [Fact]
    public void Custom_pq_has_a_table_curve()
    {
        JxlColorEncoding encoding = Encoding("custom") with { Transfer = JxlTransfer.Pq };

        byte[]? icc = JxlIccProfiles.Create(encoding);

        Assert.NotNull(icc);
        Assert.Equal("XYZ "u8.ToArray(), icc.AsSpan(20, 4).ToArray());
        int count = (int)BinaryPrimitives.ReadUInt32BigEndian(icc.AsSpan(128));
        var signatures = Enumerable
            .Range(0, count)
            .Select(i => System.Text.Encoding.ASCII.GetString(icc, 132 + (12 * i), 4))
            .ToArray();
        string[] expectedSignatures = ["desc", "cprt", "wtpt", "chad", "rXYZ", "gXYZ", "bXYZ", "rTRC", "gTRC", "bTRC"];
        Assert.Equal(expectedSignatures, signatures);
        int trc = (int)BinaryPrimitives.ReadUInt32BigEndian(icc.AsSpan(132 + (12 * 7) + 4));
        Assert.Equal("curv"u8.ToArray(), icc.AsSpan(trc, 4).ToArray());
        Assert.Equal(64u, BinaryPrimitives.ReadUInt32BigEndian(icc.AsSpan(trc + 8)));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(icc.AsSpan(trc + 12)));
        Assert.Equal(65535, BinaryPrimitives.ReadUInt16BigEndian(icc.AsSpan(trc + 12 + (63 * 2))));
    }

    [Theory]
    [InlineData(2.2, "2.2")]
    [InlineData(0.3127, "0.3127")]
    [InlineData(1e-05, "1e-05")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.4545455, "0.454545")]
    [InlineData(12345.25, "12345.2")]
    [InlineData(999999.5, "1e+06")]
    [InlineData(100000.0, "100000")]
    [InlineData(-0.5, "-0.5")]
    [InlineData(0.0, "0")]
    public void Numbers_print_as_c_percent_g(double value, string expected) =>
        Assert.Equal(expected, JxlIccProfiles.FormatG(value));

    private static JxlColorEncoding Encoding(string name)
    {
        JxlColorEncoding srgb = JxlColorEncoding.Srgb;
        return name switch
        {
            "srgb" => srgb,
            "display-p3" => srgb with { Primaries = JxlPrimaries.P3 },
            "rec2020" => srgb with { Primaries = JxlPrimaries.Bt2100, Transfer = JxlTransfer.Bt709 },
            "custom" => srgb with
            {
                WhitePoint = JxlWhitePoint.Custom,
                White = new(320_000, 330_000),
                Primaries = JxlPrimaries.Custom,
                Red = new(700_000, 300_000),
                Green = new(200_000, 750_000),
                Blue = new(140_000, 50_000),
                RenderingIntent = JxlRenderingIntent.Perceptual,
            },
            "linear" => srgb with { Transfer = JxlTransfer.Linear },
            "gamma" => srgb with { Transfer = JxlTransfer.Gamma, Gamma = 4_545_500 },
            "dci" => srgb with { WhitePoint = JxlWhitePoint.Dci, Primaries = JxlPrimaries.P3, Transfer = JxlTransfer.Dci },
            "709" => srgb with { Transfer = JxlTransfer.Bt709 },
            "pq" => srgb with { Primaries = JxlPrimaries.Bt2100, Transfer = JxlTransfer.Pq },
            "hlg" => srgb with { Primaries = JxlPrimaries.Bt2100, Transfer = JxlTransfer.Hlg },
            "gray" => srgb with { ColorSpace = JxlColorSpace.Gray },
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
    }

    // The text of the profile's desc tag, an mluc with one record.
    private static string DescriptionTag(byte[] icc)
    {
        int count = (int)BinaryPrimitives.ReadUInt32BigEndian(icc.AsSpan(128));
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> entry = icc.AsSpan(132 + (12 * i), 12);
            if (!entry[..4].SequenceEqual("desc"u8))
                continue;
            int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(icc.AsSpan(offset + 20));
            int start = (int)BinaryPrimitives.ReadUInt32BigEndian(icc.AsSpan(offset + 24));
            return System.Text.Encoding.BigEndianUnicode.GetString(icc, offset + start, length);
        }
        throw new InvalidDataException("no desc tag");
    }
}
