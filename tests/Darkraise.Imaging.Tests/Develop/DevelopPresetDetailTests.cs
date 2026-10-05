using System.Text.Json;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopPresetDetailTests
{
    private static readonly DetailSettings Sharp = new()
    {
        Sharpening = new SharpeningSettings { Amount = 70, Radius = 1.2 },
        NoiseReduction = new NoiseReductionSettings { Luminance = 20 },
    };

    private static DevelopParameters Document =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = 0.7, Contrast = 15 },
            Presence = new PresenceSettings
            {
                Vibrance = 30,
                Clarity = 40,
                Dehaze = 25,
            },
        };

    [Fact]
    public void ADetailPreset_AppliesOnlyDetail()
    {
        var preset = new DevelopPreset { Name = "Sharp", Detail = Sharp };

        var applied = preset.AppliedTo(Document);

        Assert.Equal(Document with { Detail = Sharp }, applied);
        Assert.Equal(DevelopPresetGroups.Detail, preset.Groups);
    }

    [Fact]
    public void APresencePreset_ResetsClarityAndDehaze()
    {
        var preset = new DevelopPreset
        {
            Name = "Punch",
            Presence = new PresenceSettings { Vibrance = 20 },
        };

        var applied = preset.AppliedTo(Document);

        Assert.Equal(0, applied.Presence.Clarity);
        Assert.Equal(0, applied.Presence.Dehaze);
        Assert.Equal(20, applied.Presence.Vibrance);
    }

    [Fact]
    public void APresetFileFromBeforeV035_ReadsClarityAndDehazeAsZero()
    {
        const string json =
            """{"schemaVersion":1,"name":"Old","presence":{"vibrance":20,"saturation":5}}""";

        var preset = JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopPreset)!;

        Assert.Equal(0, preset.Presence!.Clarity);
        Assert.Equal(0, preset.Presence.Dehaze);
        Assert.Null(preset.Detail);
    }

    [Fact]
    public void CapturingDetail_CarriesIt_AndOnlyWhenAsked()
    {
        var parameters = Document with { Detail = Sharp };

        var with = DevelopPreset.Capture(
            parameters,
            DevelopPresetGroups.Detail,
            "x",
            DevelopPresetSourceKind.Any
        );
        var without = DevelopPreset.Capture(
            parameters,
            DevelopPresetGroups.Tone,
            "y",
            DevelopPresetSourceKind.Any
        );

        Assert.Equal(Sharp, with.Detail);
        Assert.Null(without.Detail);
    }

    [Fact]
    public void ADetailPreset_RoundTripsThroughJson()
    {
        var preset = new DevelopPreset { Name = "Sharp", Detail = Sharp };
        string json = JsonSerializer.Serialize(preset, DevelopJsonContext.Default.DevelopPreset);
        Assert.Equal(
            preset,
            JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopPreset)
        );
    }

    [Fact]
    public void AnOutOfRangeDetail_FailsValidation()
    {
        var preset = new DevelopPreset
        {
            Name = "Bad",
            Detail = new DetailSettings { Sharpening = new SharpeningSettings { Amount = 200 } },
        };
        Assert.Throws<DevelopParameterException>(preset.Validate);
    }
}
