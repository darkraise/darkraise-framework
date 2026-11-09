using System.Text.Json;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopEffectsParametersTests
{
    private static DevelopParameters WithVignette(VignetteSettings v) =>
        DevelopParameters.Defaults with
        {
            Effects = new EffectsSettings { Vignette = v },
        };

    private static VignetteSettings Vignette(string field, double value) =>
        field switch
        {
            "amount" => new VignetteSettings { Amount = value },
            "midpoint" => new VignetteSettings { Midpoint = value },
            "roundness" => new VignetteSettings { Roundness = value },
            "feather" => new VignetteSettings { Feather = value },
            _ => new VignetteSettings { Highlights = value },
        };

    private static string Json(DevelopParameters p) => JsonSerializer.Serialize(p, DevelopJsonContext.Default.DevelopParameters);

    [Fact]
    public void TheDefaults_AreLightroomsAndAreIdentity()
    {
        var v = new VignetteSettings();
        Assert.Equal((0d, 50d, 0d, 50d, 0d), (v.Amount, v.Midpoint, v.Roundness, v.Feather, v.Highlights));
        Assert.True(DevelopParameters.Defaults.IsIdentity);
    }

    [Fact]
    public void AnAmount_IsNotIdentity_ButTheShapeAloneIs()
    {
        Assert.False(WithVignette(new VignetteSettings { Amount = -20 }).IsIdentity);
        Assert.True(WithVignette(new VignetteSettings { Roundness = 40, Feather = 10 }).IsIdentity);
    }

    [Fact]
    public void AnUntouchedDocument_WritesNoEffects()
    {
        Assert.DoesNotContain("effects", Json(DevelopParameters.Defaults), StringComparison.Ordinal);
    }

    [Fact]
    public void AMovedShape_IsWritten_AndRoundTrips()
    {
        var p = WithVignette(new VignetteSettings { Midpoint = 30 });
        string json = Json(p);
        Assert.Contains("\"effects\"", json, StringComparison.Ordinal);
        Assert.Equal(p, JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopParameters));
    }

    [Fact]
    public void TheIdentityHelpers_StayOffTheWire()
    {
        // DevelopParameters' own IsIdentity is on the wire since v0.18 (DfpDocumentSerializer's known
        // members list it); the new groups' helpers are internal and must not be.
        string json = Json(WithVignette(new VignetteSettings { Amount = 10 }));
        var effects = JsonDocument.Parse(json).RootElement.GetProperty("effects");
        Assert.False(effects.TryGetProperty("isIdentity", out _));
        Assert.False(effects.GetProperty("vignette").TryGetProperty("isIdentity", out _));
    }

    [Theory]
    [InlineData("amount", -101)]
    [InlineData("amount", 101)]
    [InlineData("midpoint", -1)]
    [InlineData("midpoint", 101)]
    [InlineData("roundness", -101)]
    [InlineData("roundness", 101)]
    [InlineData("feather", -1)]
    [InlineData("feather", 101)]
    [InlineData("highlights", -1)]
    [InlineData("highlights", 101)]
    public void EveryRange_IsChecked(string field, double value) =>
        Assert.Throws<DevelopParameterException>(() => WithVignette(Vignette(field, value)).Validate());

    [Theory]
    [InlineData("amount", -100)]
    [InlineData("amount", 100)]
    [InlineData("midpoint", 0)]
    [InlineData("midpoint", 100)]
    [InlineData("roundness", -100)]
    [InlineData("roundness", 100)]
    [InlineData("feather", 0)]
    [InlineData("feather", 100)]
    [InlineData("highlights", 0)]
    [InlineData("highlights", 100)]
    public void EveryRange_AcceptsBothEnds(string field, double value) => WithVignette(Vignette(field, value)).Validate();
}
