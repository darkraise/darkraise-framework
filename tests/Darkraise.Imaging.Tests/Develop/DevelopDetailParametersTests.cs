using System.Text.Json;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopDetailParametersTests
{
    private static DevelopParameters With(string control, double value) =>
        control switch
        {
            "clarity" => DevelopParameters.Defaults with
            {
                Presence = new PresenceSettings { Clarity = value },
            },
            "dehaze" => DevelopParameters.Defaults with
            {
                Presence = new PresenceSettings { Dehaze = value },
            },
            "amount" => Sharpen(new SharpeningSettings { Amount = value }),
            "radius" => Sharpen(new SharpeningSettings { Radius = value }),
            "detail" => Sharpen(new SharpeningSettings { Detail = value }),
            "masking" => Sharpen(new SharpeningSettings { Masking = value }),
            "luminance" => Denoise(new NoiseReductionSettings { Luminance = value }),
            "color" => Denoise(new NoiseReductionSettings { Color = value }),
            _ => throw new ArgumentOutOfRangeException(nameof(control)),
        };

    private static DevelopParameters Sharpen(SharpeningSettings s) =>
        DevelopParameters.Defaults with
        {
            Detail = new DetailSettings { Sharpening = s },
        };

    private static DevelopParameters Denoise(NoiseReductionSettings n) =>
        DevelopParameters.Defaults with
        {
            Detail = new DetailSettings { NoiseReduction = n },
        };

    private static DevelopParameters Everything =>
        DevelopParameters.Defaults with
        {
            Presence = new PresenceSettings
            {
                Vibrance = 5,
                Clarity = 35,
                Dehaze = -20,
            },
            Detail = new DetailSettings
            {
                Sharpening = new SharpeningSettings
                {
                    Amount = 60,
                    Radius = 1.4,
                    Detail = 40,
                    Masking = 15,
                },
                NoiseReduction = new NoiseReductionSettings { Luminance = 30, Color = 25 },
            },
        };

    [Fact]
    public void TheDefaults_AreIdentity_AndCarryLightroomsSharpeningDefaults()
    {
        var d = DevelopParameters.Defaults;
        Assert.True(d.IsIdentity);
        Assert.Equal(0, d.Presence.Clarity);
        Assert.Equal(0, d.Presence.Dehaze);
        Assert.Equal(0, d.Detail.Sharpening.Amount);
        Assert.Equal(1.0, d.Detail.Sharpening.Radius);
        Assert.Equal(25, d.Detail.Sharpening.Detail);
        Assert.Equal(0, d.Detail.Sharpening.Masking);
        Assert.Equal(0, d.Detail.NoiseReduction.Luminance);
        Assert.Equal(0, d.Detail.NoiseReduction.Color);
    }

    [Theory]
    [InlineData("clarity", 10)]
    [InlineData("clarity", -10)]
    [InlineData("dehaze", 10)]
    [InlineData("dehaze", -10)]
    [InlineData("amount", 40)]
    [InlineData("luminance", 20)]
    [InlineData("color", 25)]
    public void EachNewAmount_BreaksIdentity(string control, double value) =>
        Assert.False(With(control, value).IsIdentity);

    [Theory]
    [InlineData("radius", 2.5)]
    [InlineData("detail", 80)]
    [InlineData("masking", 40)]
    public void ASharpeningShapeAlone_StaysIdentity(string control, double value) =>
        Assert.True(With(control, value).IsIdentity);

    [Theory]
    [InlineData("clarity", -100)]
    [InlineData("clarity", 100)]
    [InlineData("dehaze", -100)]
    [InlineData("dehaze", 100)]
    [InlineData("amount", 0)]
    [InlineData("amount", 150)]
    [InlineData("radius", 0.5)]
    [InlineData("radius", 3.0)]
    [InlineData("detail", 0)]
    [InlineData("detail", 100)]
    [InlineData("masking", 100)]
    [InlineData("luminance", 100)]
    [InlineData("color", 100)]
    public void TheRangeEnds_Validate(string control, double value) =>
        With(control, value).Validate();

    [Theory]
    [InlineData("clarity", -100.5)]
    [InlineData("clarity", 100.5)]
    [InlineData("dehaze", 101)]
    [InlineData("amount", -1)]
    [InlineData("amount", 151)]
    [InlineData("radius", 0.4)]
    [InlineData("radius", 3.1)]
    [InlineData("detail", -1)]
    [InlineData("detail", 101)]
    [InlineData("masking", 101)]
    [InlineData("luminance", -1)]
    [InlineData("color", 101)]
    [InlineData("color", double.NaN)]
    public void AValueOutsideItsRange_FailsValidation(string control, double value) =>
        Assert.Throws<DevelopParameterException>(() => With(control, value).Validate());

    [Fact]
    public void AnUntouchedRecord_WritesNoDetailClarityOrDehaze()
    {
        string json = JsonSerializer.Serialize(
            DevelopParameters.Defaults,
            DevelopJsonContext.Default.DevelopParameters
        );
        Assert.DoesNotContain("\"detail\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"clarity\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"dehaze\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ARadiusChangeAlone_IsWritten_AndReadsBack()
    {
        var p = With("radius", 2.0);
        string json = JsonSerializer.Serialize(p, DevelopJsonContext.Default.DevelopParameters);
        Assert.Contains("\"detail\"", json, StringComparison.Ordinal);
        Assert.Equal(
            p,
            JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopParameters)
        );
    }

    [Fact]
    public void EveryNewField_RoundTripsThroughJson()
    {
        string json = JsonSerializer.Serialize(
            Everything,
            DevelopJsonContext.Default.DevelopParameters
        );
        Assert.Equal(
            Everything,
            JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopParameters)
        );
    }

    [Fact]
    public void TheDetailGroup_CarriesNoIsIdentityMember()
    {
        string json = JsonSerializer.Serialize(
            Everything,
            DevelopJsonContext.Default.DevelopParameters
        );
        using var doc = JsonDocument.Parse(json);
        var detail = doc.RootElement.GetProperty("detail");
        Assert.Equal(
            ["sharpening", "noiseReduction"],
            detail.EnumerateObject().Select(m => m.Name).ToArray()
        );
        Assert.Equal(
            ["amount", "radius", "detail", "masking"],
            detail.GetProperty("sharpening").EnumerateObject().Select(m => m.Name).ToArray()
        );
    }
}
