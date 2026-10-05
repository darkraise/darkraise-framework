using System.Linq;
using System.Text.Json;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopParametersTests
{
    [Fact]
    public void Defaults_AreIdentity()
    {
        var d = DevelopParameters.Defaults;
        Assert.Equal(0.0, d.Tone.ExposureEv);
        Assert.Equal(0.0, d.Tone.Contrast);
        Assert.Equal(0.0, d.Presence.Vibrance);
        Assert.Equal(WhiteBalanceMode.AsShot, d.WhiteBalance.Mode);
        Assert.True(d.IsIdentity);
    }

    [Fact]
    public void StructuralEquality_HoldsForEqualValues()
    {
        var a = DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1.5 } };
        var b = DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1.5 } };
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void OneChangedField_BreaksEquality()
    {
        var a = DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1.5 } };
        var b = DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1.6 } };
        Assert.NotEqual(a, b);
    }

    [Theory]
    [InlineData(-5.1)]
    [InlineData(5.1)]
    [InlineData(double.NaN)]
    public void Validate_RejectsExposureOutOfRange(double ev)
    {
        var p = DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = ev } };
        var ex = Assert.Throws<DevelopParameterException>(p.Validate);
        Assert.Contains("ExposureEv", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-101.0)]
    [InlineData(101.0)]
    [InlineData(double.NaN)]
    public void Validate_RejectsContrastOutOfRange(double v)
    {
        var p = DevelopParameters.Defaults with { Tone = new ToneSettings { Contrast = v } };
        Assert.Throws<DevelopParameterException>(p.Validate);
    }

    [Fact]
    public void Validate_RejectsTemperatureOutOfRange()
    {
        var p = DevelopParameters.Defaults with
        {
            WhiteBalance = new WhiteBalanceSettings
            {
                Mode = WhiteBalanceMode.Custom,
                TemperatureK = 1999,
            },
        };
        Assert.Throws<DevelopParameterException>(p.Validate);
    }

    [Fact]
    public void JsonRoundTrip_IsExact()
    {
        var p = DevelopParameters.Defaults with
        {
            Tone = new ToneSettings
            {
                ExposureEv = -1.25,
                Highlights = -40,
                Shadows = 30,
            },
            Presence = new PresenceSettings { Vibrance = 20, Saturation = -10 },
        };
        string json = JsonSerializer.Serialize(p, DevelopJsonContext.Default.DevelopParameters);
        var back = JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopParameters);
        Assert.Equal(p, back);
    }

    [Fact]
    public void TheWireFormat_MatchesTheDfpFileFormatContract()
    {
        // Ruling 7: this payload is embedded in the .dfp manifest, so it follows the manifest's own
        // rules. A numeric enum here would pin saved files to declaration order.
        var p = DevelopParameters.Defaults with
        {
            WhiteBalance = new WhiteBalanceSettings
            {
                Mode = WhiteBalanceMode.Custom,
                TemperatureK = 5200,
            },
        };
        string json = JsonSerializer.Serialize(p, DevelopJsonContext.Default.DevelopParameters);

        Assert.Contains("\"custom\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"Mode\":0", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Mode\":1", json, StringComparison.Ordinal);
        // The two above cannot fail once the naming policy is camelCase -- the key is never "Mode"
        // again -- so the ordinal-blind pair below is what actually holds the enum to a string.
        Assert.DoesNotContain("\"mode\":0", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"mode\":1", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("whiteBalance", json, StringComparison.Ordinal);
    }

    /// <summary>
    /// The two RESOLVED properties are derived, not stored, and must never reach the wire: spec §3.5
    /// says this release adds no field to the develop section. They serialised until the final review
    /// caught it -- and because they are preset constants, a saved file carrying them would keep
    /// today's provisional numbers after a later release corrected <c>PresetFor</c>.
    /// Asserted at a PRESET, the mode where the two would carry values distinct from the stored fields,
    /// so the check cannot pass merely because the derived and stored numbers coincide.
    /// </summary>
    [Fact]
    public void TheResolvedProperties_AreNotPartOfTheWireFormat()
    {
        var p = DevelopParameters.Defaults with
        {
            WhiteBalance = new WhiteBalanceSettings { Mode = WhiteBalanceMode.Fluorescent },
        };
        string json = JsonSerializer.Serialize(p, DevelopJsonContext.Default.DevelopParameters);

        Assert.DoesNotContain("resolved", json, StringComparison.OrdinalIgnoreCase);
        // Presence control: the stored fields the schema DOES define are still written, so the
        // assertion above cannot be satisfied by a develop section that serialised nothing.
        Assert.Contains("temperatureK", json, StringComparison.Ordinal);
        Assert.Contains("tint", json, StringComparison.Ordinal);
    }

    [Fact]
    public void CustomWhiteBalance_RoundTripsThroughJson()
    {
        // The branch Task 2's round-trip test never exercised: Custom mode with real temperature and
        // tint, which is the only path where WhiteBalanceSettings.Validate's range checks run.
        var p = DevelopParameters.Defaults with
        {
            WhiteBalance = new WhiteBalanceSettings
            {
                Mode = WhiteBalanceMode.Custom,
                TemperatureK = 4800,
                Tint = -35,
            },
        };
        string json = JsonSerializer.Serialize(p, DevelopJsonContext.Default.DevelopParameters);
        var back = JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopParameters);
        Assert.Equal(p, back);
    }

    [Fact]
    public void EachPresetResolvesToItsOwnIlluminant()
    {
        var tungsten = new WhiteBalanceSettings { Mode = WhiteBalanceMode.Tungsten };
        var shade = new WhiteBalanceSettings { Mode = WhiteBalanceMode.Shade };

        Assert.Equal(2850, tungsten.ResolvedTemperatureK);
        Assert.Equal(7500, shade.ResolvedTemperatureK);
        Assert.True(tungsten.ResolvedTemperatureK < shade.ResolvedTemperatureK);
    }

    [Fact]
    public void CustomResolvesToItsOwnFields_AndAsShotToTheDefault()
    {
        var custom = new WhiteBalanceSettings
        {
            Mode = WhiteBalanceMode.Custom,
            TemperatureK = 4200,
            Tint = -12,
        };

        Assert.Equal(4200, custom.ResolvedTemperatureK);
        Assert.Equal(-12, custom.ResolvedTint);
        Assert.Equal(6500, new WhiteBalanceSettings().ResolvedTemperatureK);
    }

    /// <summary>
    /// A preset is a change on any source, so it must not read as identity -- otherwise a raw document
    /// at a preset would take the passthrough branch and show the sensor's own unbalanced dump.
    /// </summary>
    [Fact]
    public void APresetIsNotIdentity()
    {
        var p = DevelopParameters.Defaults with
        {
            WhiteBalance = new WhiteBalanceSettings { Mode = WhiteBalanceMode.Flash },
        };

        Assert.False(p.IsIdentity);
        Assert.True(DevelopParameters.Defaults.IsIdentity);
    }

    /// <summary>
    /// The chosen profile's identity IS part of the wire format, unlike the resolved white-balance
    /// values above -- it is a fact about the document, not a value derived from constants this build
    /// might correct. A <c>[JsonIgnore]</c> on it would leave a saved document silently reverting to
    /// the camera's own matrix on every reopen.
    /// </summary>
    [Fact]
    public void TheProfileIdentity_IsPartOfTheWireFormat()
    {
        string id = new('b', 64);
        var p = DevelopParameters.Defaults with { CameraProfileId = id };

        string json = JsonSerializer.Serialize(p, DevelopJsonContext.Default.DevelopParameters);

        Assert.Contains("cameraProfileId", json, StringComparison.Ordinal);
        Assert.Contains(id, json, StringComparison.Ordinal);
        var back = JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopParameters);
        Assert.Equal(id, back!.CameraProfileId);
    }

    /// <summary>
    /// ABSENCE CONTROL for the test above: a document with no profile writes no member at all, so a
    /// file saved by this build stays byte-identical to one saved before the field existed. Nulls are
    /// omitted by the context's own options, and this is what holds that together with the field.
    /// </summary>
    [Fact]
    public void NoChosenProfile_WritesNoMember()
    {
        string json = JsonSerializer.Serialize(
            DevelopParameters.Defaults,
            DevelopJsonContext.Default.DevelopParameters
        );

        Assert.DoesNotContain("cameraProfileId", json, StringComparison.OrdinalIgnoreCase);
        // Presence control: the section is not empty, so the absence above is about this member only.
        Assert.Contains("whiteBalance", json, StringComparison.Ordinal);
    }

    /// <summary>
    /// The identity participates in equality, which is the whole reason the plan cache needs no
    /// profile key of its own: <c>DevelopCompositeProvider.PlanFor</c> compares these records, so
    /// switching profiles recompiles by construction.
    /// </summary>
    [Fact]
    public void TheProfileIdentity_BreaksEquality()
    {
        var a = DevelopParameters.Defaults with { CameraProfileId = new string('a', 64) };
        var b = DevelopParameters.Defaults with { CameraProfileId = new string('b', 64) };

        Assert.NotEqual(a, b);
        Assert.NotEqual(a, DevelopParameters.Defaults);
        Assert.Equal(a, DevelopParameters.Defaults with { CameraProfileId = new string('a', 64) });
    }

    /// <summary>
    /// The .dfp writer's parameter allowlist and the members this record serialises must be the SAME
    /// SET, in both directions.
    ///
    /// <para>Forward: a member the record writes but the list omits becomes impossible to clear once
    /// saved -- the exact defect the profile identity shipped with, because the list is what tells a
    /// save that an ABSENT member was cleared rather than written by a newer build.</para>
    ///
    /// <para>Converse, and the direction this test was missing until the branch review: a name on the
    /// list that the record does NOT write makes a genuinely unknown future member of that name
    /// droppable on save. The splice preserves unknown members by checking them against this list, so
    /// a stale entry silently converts "some newer build wrote this" into "this build owns it and
    /// chose not to write it". That is the inverse of the defect the forward direction catches, and it
    /// is the more dangerous of the two: it destroys another build's data rather than merely pinning
    /// this one's.</para>
    ///
    /// <para>Reflection on both sides rather than a hand-copied list, so the two cannot drift.</para>
    /// </summary>
    [Fact]
    public void TheKnownParameterMembers_AreExactlyThePropertiesOfTheRecord()
    {
        string json = JsonSerializer.Serialize(
            DevelopParameters.Defaults with
            {
                CameraProfileId = "x",
                CameraProfileBytes = 1,
                ToneCurve = new ToneCurveSettings { Darks = 5 },
                Hsl = new HslSettings { Green = new HslBand { Hue = 5 } },
                Detail = new DetailSettings { Sharpening = new SharpeningSettings { Amount = 10 } },
                Effects = new EffectsSettings { Vignette = new VignetteSettings { Amount = -10 } },
            },
            DevelopJsonContext.Default.DevelopParameters
        );
        using var doc = JsonDocument.Parse(json);

        var written = doc.RootElement.EnumerateObject().Select(m => m.Name).ToArray();

        string[] known = Darkraise
            .Imaging
            .Formats
            .Dfp
            .DfpDocumentSerializer
            .KnownDevelopParameterMembers;

        Assert.NotEmpty(written);
        Assert.NotEmpty(known);
        foreach (string name in written)
            Assert.Contains(name, known);
        foreach (string name in known)
            Assert.Contains(name, written);
    }

    [Fact]
    public void TwoCopiesReadFromTheSameJson_AreEqualAndHashEqual()
    {
        var p = DevelopParameters.Defaults with
        {
            ToneCurve = new ToneCurveSettings
            {
                Composite = new DevelopCurve([
                    new Darkraise.Imaging.Primitives.PointD(0, 0),
                    new Darkraise.Imaging.Primitives.PointD(0.4, 0.55),
                    new Darkraise.Imaging.Primitives.PointD(1, 1),
                ]),
            },
        };
        string json = JsonSerializer.Serialize(p, DevelopJsonContext.Default.DevelopParameters);

        var a = JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopParameters)!;
        var b = JsonSerializer.Deserialize(json, DevelopJsonContext.Default.DevelopParameters)!;

        Assert.Equal(p, a);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }
}
