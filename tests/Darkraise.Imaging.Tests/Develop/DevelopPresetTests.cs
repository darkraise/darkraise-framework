using System.Text.Json;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopPresetTests
{
    // Every group carries a NON-DEFAULT value, so a test claiming a group is untouched cannot pass
    // by the group already being default. This is the assertions-that-cannot-fail guard the plan's
    // global constraints require; do not simplify this fixture.
    private static DevelopParameters Busy() =>
        new()
        {
            WhiteBalance = new()
            {
                Mode = WhiteBalanceMode.Custom,
                TemperatureK = 4200,
                Tint = -37,
            },
            Tone = new()
            {
                ExposureEv = 1.25,
                Contrast = 22,
                Highlights = -44,
                Shadows = 15,
                Whites = 8,
                Blacks = -12,
            },
            Presence = new() { Vibrance = 31, Saturation = -19 },
            CameraProfileId = "abc123",
            CameraProfileBytes = 4096,
            ToneCurve = new ToneCurveSettings
            {
                Darks = 18,
                ShadowSplit = 30,
                Composite = new DevelopCurve([
                    new PointD(0, 0),
                    new PointD(0.5, 0.6),
                    new PointD(1, 1),
                ]),
            },
            Hsl = new HslSettings { Blue = new HslBand { Saturation = -35 } },
        };

    // Deliberately differs from Busy() in every group a test compares against it, and MUST keep
    // doing so: a round-trip test that captures from Busy() and applies onto a second Busy() (or
    // onto Defaults, whose groups can coincidentally match a fixture's defaults) cannot tell a
    // correctly-substituted value from one a deleted branch would have left untouched, because the
    // "before" and "after" values are equal either way. Do not collapse this back into Busy().
    private static DevelopParameters Other() =>
        new()
        {
            WhiteBalance = new()
            {
                Mode = WhiteBalanceMode.Custom,
                TemperatureK = 3000,
                Tint = 12,
            },
            Tone = new()
            {
                ExposureEv = -0.5,
                Contrast = -30,
                Highlights = 20,
                Shadows = -25,
                Whites = -10,
                Blacks = 5,
            },
            Presence = new() { Vibrance = -40, Saturation = 55 },
            CameraProfileId = "def456",
            CameraProfileBytes = 2048,
            ToneCurve = new ToneCurveSettings
            {
                Highlights = -22,
                Red = new DevelopCurve([new PointD(0, 0.1), new PointD(1, 0.9)]),
            },
            Hsl = new HslSettings
            {
                Orange = new HslBand { Hue = 12, Luminance = 20 },
            },
        };

    [Fact]
    public void AppliedTo_SubstitutesOnlyTheNonNullGroups()
    {
        var current = Busy();
        var preset = new DevelopPreset
        {
            Name = "presence only",
            Presence = new() { Vibrance = -5, Saturation = 60 },
        };

        var result = preset.AppliedTo(current);

        Assert.Equal(new PresenceSettings { Vibrance = -5, Saturation = 60 }, result.Presence);
        Assert.Equal(current.WhiteBalance, result.WhiteBalance);
        Assert.Equal(current.Tone, result.Tone);
        Assert.Equal(current.CameraProfileId, result.CameraProfileId);
        Assert.Equal(current.CameraProfileBytes, result.CameraProfileBytes);
    }

    [Fact]
    public void AppliedTo_WithAnAbsentCameraProfileSlot_LeavesTheProfileAlone()
    {
        var result = new DevelopPreset { Name = "no profile" }.AppliedTo(Busy());

        Assert.Equal("abc123", result.CameraProfileId);
        Assert.Equal(4096, result.CameraProfileBytes);
    }

    // The distinction the first draft of the spec had no way to express: a PRESENT slot carrying a
    // null id means "use the camera's embedded matrix", which is a choice the picker offers today.
    [Fact]
    public void AppliedTo_WithAPresentSlotCarryingANullId_SelectsTheEmbeddedMatrix()
    {
        var preset = new DevelopPreset
        {
            Name = "embedded",
            CameraProfile = new DevelopPresetCameraProfile(null, null),
        };

        var result = preset.AppliedTo(Busy());

        Assert.Null(result.CameraProfileId);
        Assert.Null(result.CameraProfileBytes);
    }

    [Fact]
    public void Capture_TakesExactlyTheRequestedGroups()
    {
        var preset = DevelopPreset.Capture(
            Busy(),
            DevelopPresetGroups.Tone | DevelopPresetGroups.Presence,
            "vivid",
            DevelopPresetSourceKind.Any
        );

        Assert.Equal("vivid", preset.Name);
        Assert.NotNull(preset.Tone);
        Assert.NotNull(preset.Presence);
        Assert.Null(preset.WhiteBalance);
        Assert.Null(preset.CameraProfile);
        Assert.Equal(DevelopPresetGroups.Tone | DevelopPresetGroups.Presence, preset.Groups);
    }

    [Fact]
    public void CaptureThenApply_RoundTripsTheCapturedGroups()
    {
        var source = Busy();
        var preset = DevelopPreset.Capture(
            source,
            DevelopPresetGroups.Tone,
            "tone",
            DevelopPresetSourceKind.Any
        );
        var current = Other();

        var result = preset.AppliedTo(current);

        // The five look controls come from the preset; exposure stays the document's, because a Tone
        // capture no longer carries it. Asserted field by field rather than against a whole record so
        // both halves are visible: a leak either way changes exactly one of these lines.
        Assert.Equal(source.Tone with { ExposureEv = current.Tone.ExposureEv }, result.Tone);
        Assert.Equal(current.Tone.ExposureEv, result.Tone.ExposureEv);
        Assert.Equal(source.Tone.Contrast, result.Tone.Contrast);
        Assert.Equal(current.Presence, result.Presence);
    }

    [Fact]
    public void Json_OmitsAbsentGroupsAndRoundTrips()
    {
        var preset = DevelopPreset.Capture(
            Busy(),
            DevelopPresetGroups.Presence,
            "presence",
            DevelopPresetSourceKind.Raw
        );

        string json = JsonSerializer.Serialize(preset, DevelopJsonContext.Default.DevelopPreset);

        Assert.DoesNotContain("\"tone\"", json);
        Assert.DoesNotContain("\"whiteBalance\"", json);
        Assert.Contains("\"presence\"", json);

        var back = JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopPreset);

        Assert.NotNull(back);
        Assert.Equal(preset, back);
    }

    [Fact]
    public void Validate_RejectsANonFiniteTemperatureInANonCustomMode()
    {
        var preset = new DevelopPreset
        {
            Name = "bad",
            WhiteBalance = new()
            {
                Mode = WhiteBalanceMode.AsShot,
                TemperatureK = double.PositiveInfinity,
            },
        };

        Assert.Throws<DevelopParameterException>(preset.Validate);
    }

    [Fact]
    public void Validate_IgnoresGroupsThePresetDoesNotCarry()
    {
        // A preset carrying only Presence must not be rejected for a Tone value it does not have.
        new DevelopPreset
        {
            Name = "ok",
            Presence = new() { Vibrance = 10 },
        }.Validate();
    }

    [Fact]
    public void AppliedTo_OnAMatchingSourceKind_AppliesTheWhiteBalance()
    {
        var preset = DevelopPreset.Capture(
            Busy(),
            DevelopPresetGroups.WhiteBalance | DevelopPresetGroups.Tone,
            "raw look",
            DevelopPresetSourceKind.Raw
        );

        var applied = preset.AppliedTo(DevelopParameters.Defaults, DevelopPresetSourceKind.Raw);

        Assert.False(applied.WhiteBalanceSkipped);
        Assert.Equal(4200, applied.Parameters.WhiteBalance.TemperatureK);
    }

    [Fact]
    public void AppliedTo_AcrossASourceKindMismatch_SkipsWhiteBalanceAndAppliesTheRest()
    {
        var preset = DevelopPreset.Capture(
            Busy(),
            DevelopPresetGroups.WhiteBalance | DevelopPresetGroups.Tone,
            "raw look",
            DevelopPresetSourceKind.Raw
        );

        var applied = preset.AppliedTo(
            DevelopParameters.Defaults,
            DevelopPresetSourceKind.Rendered
        );

        Assert.True(applied.WhiteBalanceSkipped);
        Assert.Equal(DevelopParameters.Defaults.WhiteBalance, applied.Parameters.WhiteBalance);
        // Exposure is not part of a Tone capture, so it stays at the target's value rather than
        // arriving from the preset — see DevelopPresetGroups.Exposure.
        Assert.Equal(
            Busy().Tone with
            {
                ExposureEv = DevelopParameters.Defaults.Tone.ExposureEv,
            },
            applied.Parameters.Tone
        );
    }

    // Custom is legal on a rendered document, which is exactly what makes allowing it tempting and
    // wrong: both kinds read the number as a stated illuminant, but tint zero sits on the Planckian
    // locus for raw and the daylight locus for rendered, so the same numbers are a different picture.
    // The Tone group is here so "skipped" cannot be satisfied by an implementation that applies
    // nothing at all: the rest of the preset must still land.
    [Fact]
    public void AppliedTo_AcrossAMismatch_SkipsCustomModeToo()
    {
        var preset = new DevelopPreset
        {
            Name = "custom",
            SourceKind = DevelopPresetSourceKind.Raw,
            WhiteBalance = new()
            {
                Mode = WhiteBalanceMode.Custom,
                TemperatureK = 3100,
                Tint = 20,
            },
            Tone = DevelopPresetTone.From(Busy().Tone),
        };

        var applied = preset.AppliedTo(
            DevelopParameters.Defaults,
            DevelopPresetSourceKind.Rendered
        );

        Assert.True(applied.WhiteBalanceSkipped);
        Assert.Equal(DevelopParameters.Defaults.WhiteBalance, applied.Parameters.WhiteBalance);
        // Exposure is not part of a Tone capture, so it stays at the target's value rather than
        // arriving from the preset — see DevelopPresetGroups.Exposure.
        Assert.Equal(
            Busy().Tone with
            {
                ExposureEv = DevelopParameters.Defaults.Tone.ExposureEv,
            },
            applied.Parameters.Tone
        );
    }

    // The preset carries a white balance here on purpose: with no white-balance group the "not
    // skipped" claim would hold under any rule at all, so the test would prove nothing about Any.
    [Fact]
    public void AppliedTo_WithAKindAgnosticPreset_AppliesEverywhere()
    {
        var preset = DevelopPreset.Capture(
            Busy(),
            DevelopPresetGroups.WhiteBalance | DevelopPresetGroups.Tone,
            "tone",
            DevelopPresetSourceKind.Any
        );

        foreach (
            var kind in (DevelopPresetSourceKind[])
                [DevelopPresetSourceKind.Raw, DevelopPresetSourceKind.Rendered]
        )
        {
            var applied = preset.AppliedTo(DevelopParameters.Defaults, kind);

            Assert.False(applied.WhiteBalanceSkipped);
            Assert.Equal(4200, applied.Parameters.WhiteBalance.TemperatureK);
        }
    }

    // THE BUG THIS FIXES: applying a starter preset reset exposure to zero, because ExposureEv lived
    // inside the Tone group and an omitted value deserialised to the default. Exposure is a
    // per-photograph correction, not a look, so it is now its own capturable group.
    [Fact]
    public void AppliedTo_WithAToneOnlyPreset_LeavesExposureAlone()
    {
        var current = Busy();
        var preset = DevelopPreset.Capture(
            Other(),
            DevelopPresetGroups.Tone,
            "look",
            DevelopPresetSourceKind.Any
        );

        var result = preset.AppliedTo(current);

        Assert.Equal(current.Tone.ExposureEv, result.Tone.ExposureEv);
        Assert.Equal(Other().Tone.Contrast, result.Tone.Contrast);
        Assert.Equal(Other().Tone.Blacks, result.Tone.Blacks);
    }

    [Fact]
    public void AppliedTo_WithTheExposureGroup_SubstitutesExposureOnly()
    {
        var current = Busy();
        var preset = DevelopPreset.Capture(
            Other(),
            DevelopPresetGroups.Exposure,
            "push",
            DevelopPresetSourceKind.Any
        );

        var result = preset.AppliedTo(current);

        Assert.Equal(Other().Tone.ExposureEv, result.Tone.ExposureEv);
        Assert.Equal(current.Tone.Contrast, result.Tone.Contrast);
    }

    [Fact]
    public void Capture_WithToneOnly_ReportsNoExposureGroup()
    {
        var preset = DevelopPreset.Capture(
            Busy(),
            DevelopPresetGroups.Tone,
            "look",
            DevelopPresetSourceKind.Any
        );

        Assert.Equal(DevelopPresetGroups.Tone, preset.Groups);
        Assert.Null(preset.ExposureEv);
    }

    [Fact]
    public void Json_OmitsExposureWhenTheGroupIsNotCaptured()
    {
        var preset = DevelopPreset.Capture(
            Busy(),
            DevelopPresetGroups.Tone,
            "look",
            DevelopPresetSourceKind.Any
        );

        string json = JsonSerializer.Serialize(preset, DevelopJsonContext.Default.DevelopPreset);

        Assert.DoesNotContain("exposure", json, StringComparison.OrdinalIgnoreCase);

        var back = JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopPreset);
        Assert.NotNull(back);
        Assert.Equal(preset, back);
    }

    // A shipped starter omits exposure entirely; reading one must not resurrect the reset.
    [Fact]
    public void AStarterShapedPreset_DoesNotTouchExposure()
    {
        var preset = JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "name": "Vivid",
              "tone": { "contrast": 20, "blacks": -8 },
              "presence": { "vibrance": 28 }
            }
            """,
            DevelopJsonContext.Default.DevelopPreset
        )!;

        var result = preset.AppliedTo(Busy());

        Assert.Equal(Busy().Tone.ExposureEv, result.Tone.ExposureEv);
        Assert.Equal(20, result.Tone.Contrast);
    }

    // A preset saved by v0.24 carries its exposure INSIDE the tone block, where nothing reads it now.
    // Those files therefore stop applying exposure — pinned here because it is a deliberate, silent
    // behaviour change on already-written files, and prose in a changelog does not survive a refactor.
    [Fact]
    public void APresetSavedBeforeTheSplit_NoLongerAppliesItsExposure()
    {
        var preset = JsonSerializer.Deserialize(
            """
            {
              "schemaVersion": 1,
              "name": "old look",
              "tone": { "exposureEv": 3.5, "contrast": 20 }
            }
            """,
            DevelopJsonContext.Default.DevelopPreset
        )!;

        var result = preset.AppliedTo(Busy());

        Assert.Null(preset.ExposureEv);
        Assert.Equal(Busy().Tone.ExposureEv, result.Tone.ExposureEv);
        Assert.Equal(20, result.Tone.Contrast);
    }

    [Fact]
    public void CapturingToneCurve_CarriesItAndNothingElse()
    {
        var preset = DevelopPreset.Capture(
            Busy(),
            DevelopPresetGroups.ToneCurve,
            "c",
            DevelopPresetSourceKind.Rendered
        );
        var applied = preset.AppliedTo(Other());

        Assert.Equal(DevelopPresetGroups.ToneCurve, preset.Groups);
        Assert.Equal(Busy().ToneCurve, applied.ToneCurve);
        Assert.Equal(Other() with { ToneCurve = Busy().ToneCurve }, applied);
    }

    [Fact]
    public void CapturingHsl_CarriesItAndNothingElse()
    {
        var preset = DevelopPreset.Capture(
            Busy(),
            DevelopPresetGroups.Hsl,
            "h",
            DevelopPresetSourceKind.Rendered
        );
        var applied = preset.AppliedTo(Other());

        Assert.Equal(DevelopPresetGroups.Hsl, preset.Groups);
        Assert.Equal(Other() with { Hsl = Busy().Hsl }, applied);
    }

    [Fact]
    public void AToneCurvePreset_ReplacesTheWholeGroup()
    {
        var onlyComposite = new ToneCurveSettings
        {
            Composite = new DevelopCurve([
                new PointD(0, 0),
                new PointD(0.4, 0.5),
                new PointD(1, 1),
            ]),
        };
        var preset = new DevelopPreset { Name = "c", ToneCurve = onlyComposite };

        var applied = preset.AppliedTo(Other());

        Assert.Equal(onlyComposite, applied.ToneCurve);
        Assert.Null(applied.ToneCurve.Red);
        Assert.Equal(0, applied.ToneCurve.Highlights);
    }

    [Fact]
    public void TheOlderGroups_LeaveCurveAndHslAlone()
    {
        var groups =
            DevelopPresetGroups.WhiteBalance
            | DevelopPresetGroups.Tone
            | DevelopPresetGroups.Exposure
            | DevelopPresetGroups.Presence
            | DevelopPresetGroups.CameraProfile;
        var applied = DevelopPreset
            .Capture(Busy(), groups, "o", DevelopPresetSourceKind.Any)
            .AppliedTo(Other());

        Assert.Equal(Other().ToneCurve, applied.ToneCurve);
        Assert.Equal(Other().Hsl, applied.Hsl);
    }

    [Fact]
    public void APresetWithTheNewGroups_RoundTripsThroughJson()
    {
        var preset = DevelopPreset.Capture(
            Busy(),
            DevelopPresetGroups.ToneCurve | DevelopPresetGroups.Hsl,
            "both",
            DevelopPresetSourceKind.Any
        );
        string json = JsonSerializer.Serialize(preset, DevelopJsonContext.Default.DevelopPreset);

        var back = JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopPreset)!;

        Assert.Equal(preset, back);
    }

    [Fact]
    public void APresetNamingAnUnknownGroup_StillLoads()
    {
        const string json =
            """{"schemaVersion":1,"name":"x","groups":"Tone, Sparkle","presence":{"vibrance":5,"saturation":0}}""";

        var preset = JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopPreset)!;

        Assert.Equal(5, preset.Presence!.Vibrance);
        Assert.Equal(DevelopPresetGroups.Presence, preset.Groups);
    }

    [Fact]
    public void AnInvalidCurveInAPreset_IsRefused()
    {
        var preset = new DevelopPreset
        {
            Name = "bad",
            ToneCurve = new ToneCurveSettings { Composite = new DevelopCurve([new PointD(0, 0)]) },
        };
        Assert.Throws<DevelopParameterException>(preset.Validate);
    }
}
