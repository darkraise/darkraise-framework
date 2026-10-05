using System.Runtime.InteropServices;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CompiledDevelopPlanSplitTests
{
    private static CompiledDevelopPlan Plan(DevelopParameters p, PixelDepth depth) =>
        CompiledDevelopPlan.Compile(p, depth, Matrix3.SRgbToXyz);

    private static DevelopCurve S(double lift) =>
        new([
            new PointD(0, 0),
            new PointD(0.3, 0.3 - lift),
            new PointD(0.7, 0.7 + lift),
            new PointD(1, 1),
        ]);

    private static DevelopParameters Look(string name) =>
        name switch
        {
            "exposure" => DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 0.8 },
            },
            "tone" => DevelopParameters.Defaults with
            {
                Tone = new ToneSettings
                {
                    Contrast = 30,
                    Highlights = -40,
                    Shadows = 35,
                    Whites = 10,
                    Blacks = -15,
                },
            },
            "curve-hsl" => DevelopParameters.Defaults with
            {
                ToneCurve = new ToneCurveSettings
                {
                    Lights = 20,
                    Composite = S(0.05),
                    Red = S(0.03),
                },
                Hsl = new HslSettings
                {
                    Blue = new HslBand { Hue = 10, Saturation = -30 },
                },
            },
            "white-balance" => DevelopParameters.Defaults with
            {
                WhiteBalance = new WhiteBalanceSettings
                {
                    Mode = WhiteBalanceMode.Custom,
                    TemperatureK = 4500,
                    Tint = 10,
                },
            },
            "everything" => DevelopParameters.Defaults with
            {
                WhiteBalance = new WhiteBalanceSettings
                {
                    Mode = WhiteBalanceMode.Custom,
                    TemperatureK = 7200,
                    Tint = -5,
                },
                Tone = new ToneSettings { ExposureEv = -0.6, Contrast = 25 },
                Presence = new PresenceSettings { Vibrance = 30, Saturation = -10 },
                ToneCurve = new ToneCurveSettings { Darks = -10, Composite = S(0.04) },
            },
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

    private static byte[] Pixels8()
    {
        var bytes = new byte[4 * 4096];
        new Random(5).NextBytes(bytes);
        for (int i = 0; i < 256; i++)
        {
            bytes[i * 4] = (byte)i;
            bytes[i * 4 + 1] = (byte)i;
            bytes[i * 4 + 2] = (byte)i;
        }
        for (int i = 3; i < bytes.Length; i += 4)
            bytes[i] = 255;
        return bytes;
    }

    [Theory]
    [InlineData("exposure")]
    [InlineData("tone")]
    [InlineData("curve-hsl")]
    [InlineData("white-balance")]
    [InlineData("everything")]
    public void FrontThenBack_IsTheRowLoop_BitForBit_At8Bit(string look)
    {
        var plan = Plan(Look(look), PixelDepth.Unorm8);
        var src = Pixels8();
        var viaRow = new byte[src.Length];
        plan.ProcessRow(src, viaRow);

        for (int i = 0; i < src.Length; i += 4)
        {
            float b = src[i] / 255f,
                g = src[i + 1] / 255f,
                r = src[i + 2] / 255f;
            plan.Front(ref r, ref g, ref b);
            plan.Back(ref r, ref g, ref b);
            Assert.Equal(viaRow[i], Depth8.FromUnit(b));
            Assert.Equal(viaRow[i + 1], Depth8.FromUnit(g));
            Assert.Equal(viaRow[i + 2], Depth8.FromUnit(r));
        }
    }

    [Theory]
    [InlineData("exposure")]
    [InlineData("everything")]
    public void FrontThenBack_IsTheRowLoop_BitForBit_At16Bit(string look)
    {
        var plan = Plan(Look(look), PixelDepth.Unorm16);
        var words = new ushort[4 * 4096];
        var rng = new Random(9);
        for (int i = 0; i < words.Length; i++)
            words[i] = (ushort)rng.Next(0, 65536);
        for (int i = 3; i < words.Length; i += 4)
            words[i] = 65535;
        var src = MemoryMarshal.AsBytes(words.AsSpan()).ToArray();
        var viaRow = new byte[src.Length];
        plan.ProcessRow(src, viaRow);
        var outWords = MemoryMarshal.Cast<byte, ushort>(viaRow);

        for (int i = 0; i < words.Length; i += 4)
        {
            float b = words[i] / 65535f,
                g = words[i + 1] / 65535f,
                r = words[i + 2] / 65535f;
            plan.Front(ref r, ref g, ref b);
            plan.Back(ref r, ref g, ref b);
            Assert.Equal(outWords[i], Depth16.FromUnit(b));
            Assert.Equal(outWords[i + 1], Depth16.FromUnit(g));
            Assert.Equal(outWords[i + 2], Depth16.FromUnit(r));
        }
    }

    [Fact]
    public void TheDefaults_HaveNoSpatialStage()
    {
        var plan = Plan(DevelopParameters.Defaults, PixelDepth.Unorm8);
        Assert.False(plan.HasSpatial);
        Assert.False(plan.Spatial.HasCoarse);
    }

    [Fact]
    public void ASharpeningShapeAlone_HasNoSpatialStage()
    {
        var p = DevelopParameters.Defaults with
        {
            Detail = new DetailSettings
            {
                Sharpening = new SharpeningSettings { Radius = 2.5, Masking = 30 },
            },
        };
        Assert.False(Plan(p, PixelDepth.Unorm8).HasSpatial);
    }

    [Theory]
    [InlineData("clarity")]
    [InlineData("dehaze")]
    [InlineData("amount")]
    [InlineData("luminance")]
    [InlineData("color")]
    public void EachNewAmount_TurnsTheSpatialStageOn(string control)
    {
        var p = control switch
        {
            "clarity" => DevelopParameters.Defaults with
            {
                Presence = new PresenceSettings { Clarity = -5 },
            },
            "dehaze" => DevelopParameters.Defaults with
            {
                Presence = new PresenceSettings { Dehaze = 5 },
            },
            "amount" => DevelopParameters.Defaults with
            {
                Detail = new DetailSettings { Sharpening = new SharpeningSettings { Amount = 5 } },
            },
            "luminance" => DevelopParameters.Defaults with
            {
                Detail = new DetailSettings
                {
                    NoiseReduction = new NoiseReductionSettings { Luminance = 5 },
                },
            },
            _ => DevelopParameters.Defaults with
            {
                Detail = new DetailSettings
                {
                    NoiseReduction = new NoiseReductionSettings { Color = 5 },
                },
            },
        };
        var plan = Plan(p, PixelDepth.Unorm8);
        Assert.True(plan.HasSpatial);
        Assert.Equal(control is "clarity" or "dehaze", plan.Spatial.HasCoarse);
    }

    [Fact]
    public void SpatialSettings_CarryEveryValue()
    {
        var p = DevelopParameters.Defaults with
        {
            Presence = new PresenceSettings { Clarity = 12, Dehaze = -7 },
            Detail = new DetailSettings
            {
                Sharpening = new SharpeningSettings
                {
                    Amount = 90,
                    Radius = 2.0,
                    Detail = 60,
                    Masking = 30,
                },
                NoiseReduction = new NoiseReductionSettings { Luminance = 40, Color = 35 },
            },
        };
        Assert.Equal(
            new SpatialSettings(40, 35, 90, 2.0f, 60, 30, 12, -7),
            SpatialSettings.From(p)
        );
    }
}
