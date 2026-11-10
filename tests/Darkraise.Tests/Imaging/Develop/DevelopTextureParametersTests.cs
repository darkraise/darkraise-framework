using System.Text.Json;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopTextureParametersTests
{
    private static DevelopParameters With(string control, double value) =>
        control switch
        {
            "texture" => DevelopParameters.Defaults with { Presence = new PresenceSettings { Texture = value } },
            "luminanceDetail" => Denoise(new NoiseReductionSettings { LuminanceDetail = value }),
            "luminanceContrast" => Denoise(new NoiseReductionSettings { LuminanceContrast = value }),
            "colorDetail" => Denoise(new NoiseReductionSettings { ColorDetail = value }),
            "colorSmoothness" => Denoise(new NoiseReductionSettings { ColorSmoothness = value }),
            _ => throw new ArgumentOutOfRangeException(nameof(control)),
        };

    private static DevelopParameters Denoise(NoiseReductionSettings n) =>
        DevelopParameters.Defaults with
        {
            Detail = new DetailSettings { NoiseReduction = n },
        };

    private static DevelopParameters Everything =>
        DevelopParameters.Defaults with
        {
            Presence = new PresenceSettings { Texture = -35, Clarity = 20 },
            Detail = new DetailSettings
            {
                NoiseReduction = new NoiseReductionSettings
                {
                    Luminance = 30,
                    Color = 25,
                    LuminanceDetail = 20,
                    LuminanceContrast = 40,
                    ColorDetail = 70,
                    ColorSmoothness = 85,
                },
            },
        };

    private static string Json(DevelopParameters p) => JsonSerializer.Serialize(p, DevelopJsonContext.Default.DevelopParameters);

    private static DevelopParameters Read(string json) =>
        JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopParameters)
        ?? throw new InvalidOperationException("the JSON read as null");

    [Fact]
    public void TheDefaults_AreLightrooms()
    {
        var d = DevelopParameters.Defaults;
        Assert.Equal(0, d.Presence.Texture);
        Assert.Equal(50, d.Detail.NoiseReduction.LuminanceDetail);
        Assert.Equal(0, d.Detail.NoiseReduction.LuminanceContrast);
        Assert.Equal(50, d.Detail.NoiseReduction.ColorDetail);
        Assert.Equal(50, d.Detail.NoiseReduction.ColorSmoothness);
        Assert.True(d.IsIdentity);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(-30)]
    public void Texture_BreaksIdentity(double value) => Assert.False(With("texture", value).IsIdentity);

    [Theory]
    [InlineData("luminanceDetail", 10)]
    [InlineData("luminanceContrast", 80)]
    [InlineData("colorDetail", 90)]
    [InlineData("colorSmoothness", 5)]
    public void ASubSliderAlone_StaysIdentity(string control, double value) => Assert.True(With(control, value).IsIdentity);

    [Theory]
    [InlineData("texture", -100)]
    [InlineData("texture", 100)]
    [InlineData("luminanceDetail", 0)]
    [InlineData("luminanceDetail", 100)]
    [InlineData("luminanceContrast", 100)]
    [InlineData("colorDetail", 0)]
    [InlineData("colorSmoothness", 100)]
    [InlineData("luminanceContrast", 0)]
    [InlineData("colorDetail", 100)]
    [InlineData("colorSmoothness", 0)]
    public void TheRangeEnds_Validate(string control, double value) => With(control, value).Validate();

    [Theory]
    [InlineData("texture", -100.5)]
    [InlineData("texture", 101)]
    [InlineData("luminanceDetail", -1)]
    [InlineData("luminanceDetail", 101)]
    [InlineData("luminanceContrast", -1)]
    [InlineData("colorDetail", 101)]
    [InlineData("colorSmoothness", -1)]
    [InlineData("colorSmoothness", double.NaN)]
    [InlineData("luminanceContrast", 101)]
    [InlineData("colorDetail", -1)]
    [InlineData("colorSmoothness", 101)]
    public void AValueOutsideItsRange_FailsValidation(string control, double value) =>
        Assert.Throws<DevelopParameterException>(() => With(control, value).Validate());

    [Fact]
    public void AtTheirDefaults_NoNewMemberIsWritten()
    {
        var p = Denoise(new NoiseReductionSettings { Luminance = 20, Color = 10 });
        using var doc = JsonDocument.Parse(Json(p));

        Assert.Equal(
            ["luminance", "color"],
            doc.RootElement.GetProperty("detail").GetProperty("noiseReduction").EnumerateObject().Select(m => m.Name).ToArray()
        );
        Assert.Equal(
            ["vibrance", "saturation"],
            doc.RootElement.GetProperty("presence").EnumerateObject().Select(m => m.Name).ToArray()
        );
    }

    [Fact]
    public void TheNewMembers_CarryTheirWireNames()
    {
        using var doc = JsonDocument.Parse(Json(Everything));

        Assert.Equal(-35, doc.RootElement.GetProperty("presence").GetProperty("texture").GetDouble());
        Assert.Equal(
            ["luminance", "color", "luminanceDetail", "luminanceContrast", "colorDetail", "colorSmoothness"],
            doc.RootElement.GetProperty("detail").GetProperty("noiseReduction").EnumerateObject().Select(m => m.Name).ToArray()
        );
    }

    [Fact]
    public void AV036Record_ReadsTheNewControlsAtTheirDefaults()
    {
        const string json = """
            {"presence":{"vibrance":5,"saturation":0,"clarity":30},
             "detail":{"sharpening":{"amount":40,"radius":1,"detail":25,"masking":0},
                       "noiseReduction":{"luminance":20,"color":10}}}
            """;

        var p = Read(json);

        Assert.Equal(0, p.Presence.Texture);
        Assert.Equal(new NoiseReductionSettings { Luminance = 20, Color = 10 }, p.Detail.NoiseReduction);
    }

    [Fact]
    public void EveryNewField_RoundTripsThroughJson() => Assert.Equal(Everything, Read(Json(Everything)));

    [Fact]
    public void APresencePreset_ResetsTexture()
    {
        var document = DevelopParameters.Defaults with
        {
            Presence = new PresenceSettings { Texture = 40, Vibrance = 5 },
        };
        var preset = new DevelopPreset
        {
            Name = "Punch",
            Presence = new PresenceSettings { Vibrance = 20 },
        };

        var applied = preset.AppliedTo(document);

        Assert.Equal(0, applied.Presence.Texture);
        Assert.Equal(20, applied.Presence.Vibrance);
    }

    [Fact]
    public void ADetailPreset_CarriesTheSubSliders()
    {
        var detail = new DetailSettings
        {
            NoiseReduction = new NoiseReductionSettings { Luminance = 30, ColorSmoothness = 80 },
        };
        var preset = new DevelopPreset { Name = "Smooth", Detail = detail };

        Assert.Equal(80, preset.AppliedTo(DevelopParameters.Defaults).Detail.NoiseReduction.ColorSmoothness);
        var read = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(preset, DevelopJsonContext.Default.DevelopPreset),
            DevelopJsonContext.Default.DevelopPreset
        )!;
        Assert.Equal(detail, read.Detail);
    }

    [Fact]
    public void APresetFileFromBeforeV037_ReadsTheNewControlsAtTheirDefaults()
    {
        const string json = """
            {"schemaVersion":1,"name":"Old","presence":{"vibrance":20,"saturation":5},
             "detail":{"sharpening":{"amount":40,"radius":1,"detail":25,"masking":0},"noiseReduction":{"luminance":20,"color":0}}}
            """;

        var preset = JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopPreset)!;

        Assert.Equal(0, preset.Presence!.Texture);
        Assert.Equal(50, preset.Detail!.NoiseReduction.LuminanceDetail);
        Assert.Equal(50, preset.Detail.NoiseReduction.ColorSmoothness);
    }
}
