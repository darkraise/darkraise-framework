using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopPresetEffectsTests
{
    private static DevelopParameters Vignetted =>
        DevelopParameters.Defaults with
        {
            Effects = new EffectsSettings
            {
                Vignette = new VignetteSettings { Amount = -35, Roundness = 20 },
            },
        };

    [Fact]
    public void TheFlag_IsTheNextBit()
    {
        Assert.Equal(256, (int)DevelopPresetGroups.Effects);
    }

    [Fact]
    public void CapturingEffects_CarriesTheVignette_AndAppliesIt()
    {
        var preset = DevelopPreset.Capture(
            Vignetted,
            DevelopPresetGroups.Effects,
            "vignette",
            DevelopPresetSourceKind.Any
        );
        Assert.Equal(DevelopPresetGroups.Effects, preset.Groups);
        Assert.Equal(Vignetted.Effects, preset.Effects);
        Assert.Equal(Vignetted.Effects, preset.AppliedTo(DevelopParameters.Defaults).Effects);
    }

    [Fact]
    public void APresetWithoutEffects_LeavesThemAlone()
    {
        var preset = DevelopPreset.Capture(
            Vignetted,
            DevelopPresetGroups.Tone,
            "tone",
            DevelopPresetSourceKind.Any
        );
        Assert.Null(preset.Effects);
        Assert.Equal(Vignetted.Effects, preset.AppliedTo(Vignetted).Effects);
    }

    [Fact]
    public void Validate_ChecksTheEffectsGroup()
    {
        var preset = new DevelopPreset
        {
            Effects = new EffectsSettings { Vignette = new VignetteSettings { Feather = 150 } },
        };
        Assert.Throws<DevelopParameterException>(() => preset.Validate());
    }
}
