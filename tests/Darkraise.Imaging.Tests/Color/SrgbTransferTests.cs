using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class SrgbTransferTests
{
    // One 16-bit least-significant bit. The develop tolerances tightened in 3bb3a1b are stated in
    // these units, so the table has to be invisible at this scale or it is not a drop-in.
    private const double Lsb16 = 1.0 / 65535.0;

    [Fact]
    public void Decode_TracksTheExactCurve_WithinOneLsb()
    {
        double worst = 0;
        for (int c = 0; c <= 65535; c++)
        {
            float e = c / 65535f;
            worst = System.Math.Max(
                worst,
                System.Math.Abs(SrgbTransfer.Decode(e) - Srgb.Decode(e))
            );
        }
        Assert.True(worst <= Lsb16, $"decode table worst error {worst:E3} exceeds one 16-bit LSB");
    }

    [Fact]
    public void Encode_TracksTheExactCurve_WithinOneLsb()
    {
        double worst = 0;
        for (int c = 0; c <= 65535; c++)
        {
            float l = c / 65535f;
            worst = System.Math.Max(
                worst,
                System.Math.Abs(SrgbTransfer.Encode(l) - Srgb.Encode(l))
            );
        }
        Assert.True(worst <= Lsb16, $"encode table worst error {worst:E3} exceeds one 16-bit LSB");
    }

    // The tail is not approximated at all: above 1.0 the tables defer to Srgb.Encode, so an
    // over-exposed pixel encodes byte-for-byte as it did before this task.
    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.5f)]
    [InlineData(4.0f)]
    [InlineData(32.0f)]
    public void Encode_AboveWhite_IsExactlyTheUntabledCurve(float l) =>
        Assert.Equal(Srgb.Encode(l), SrgbTransfer.Encode(l));

    [Fact]
    public void Tables_AreBuiltOnceForTheProcess()
    {
        // Touch both tables across a spread of inputs; the count must not move.
        for (int i = 0; i < 1000; i++)
        {
            SrgbTransfer.Decode(i / 1000f);
            SrgbTransfer.Encode(i / 1000f);
        }
        // Through Compile, and with DIFFERING parameters, because that is the rebuild this guards
        // against: a table keyed on anything a slider touches would be rebuilt per compile, which is
        // the one design point §4 calls the most important in the section. Direct Decode/Encode calls
        // alone cannot fail that way, so they cannot stand in for these.
        var src = new byte[] { 10, 20, 30, 255 };
        var dst = new byte[4];
        CompiledDevelopPlan
            .Compile(
                DevelopParameters.Defaults with
                {
                    Tone = new ToneSettings { ExposureEv = 1 },
                },
                PixelDepth.Unorm8,
                Matrix3.SRgbToXyz
            )
            .ProcessRow(src, dst);
        CompiledDevelopPlan
            .Compile(
                DevelopParameters.Defaults with
                {
                    Tone = new ToneSettings { ExposureEv = -2, Contrast = 30 },
                },
                PixelDepth.Unorm16,
                Matrix3.SRgbToXyz
            )
            .ProcessRow(new byte[8], new byte[8]);

        Assert.Equal(2, SrgbTransfer.BuildCount);
    }
}
