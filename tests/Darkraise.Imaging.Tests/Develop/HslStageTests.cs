using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class HslStageTests
{
    private const float Eps = 2e-3f;

    private static (float R, float G, float B) Anchor(HslBandId id) => HslStage.Anchors[(int)id];

    /// <summary>An sRGB anchor expressed as the display-referred ProPhoto value the stage receives.</summary>
    private static (float R, float G, float B) InWorkingSpace((float R, float G, float B) s) =>
        HslStage.FromSrgbCoordinatesForTests(s.R, s.G, s.B);

    private static (float R, float G, float B) Run(
        HslSettings settings,
        (float R, float G, float B) v
    )
    {
        var stage = new HslStage(settings);
        float r = v.R,
            g = v.G,
            b = v.B;
        stage.Apply(ref r, ref g, ref b);
        return (r, g, b);
    }

    private static HslSettings Only(HslBandId id, HslBand band) => new HslSettings().With(id, band);

    private static float CircularDistance(float a, float b)
    {
        float d = MathF.Abs(a - b) % 360f;
        return d > 180f ? 360f - d : d;
    }

    [Fact]
    public void EveryAnchor_MeasuresAtItsBandsCentre()
    {
        foreach (var id in Enum.GetValues<HslBandId>())
        {
            var w = InWorkingSpace(Anchor(id));
            HslStage.MeasureForTests(w.R, w.G, w.B, out float hue, out float saturation);
            Assert.True(
                CircularDistance(hue, HslStage.CentresDeg[(int)id]) < 0.5f,
                $"{id} measured at {hue}°"
            );
            Assert.True(saturation > 0.99f, $"{id} measured saturation {saturation}");
        }
    }

    [Fact]
    public void Weights_SumToOne_AtEveryDegree_AndAreWholeAtEachCentre()
    {
        for (int degree = 0; degree < 360; degree++)
        {
            HslStage.WeighForTests(degree, out _, out _, out float wLo, out float wHi);
            Assert.InRange(wLo, 0f, 1f);
            Assert.InRange(wHi, 0f, 1f);
            Assert.Equal(1f, wLo + wHi, 5);
        }
        for (int i = 0; i < 8; i++)
        {
            HslStage.WeighForTests(HslStage.CentresDeg[i], out int lo, out _, out float wLo, out _);
            Assert.Equal(i, lo);
            Assert.Equal(1f, wLo, 5);
        }
    }

    [Fact]
    public void ANeutralGrey_IsUntouched_AtEveryExtreme()
    {
        var all = new HslSettings();
        foreach (var id in Enum.GetValues<HslBandId>())
            all = all.With(
                id,
                new HslBand
                {
                    Hue = 100,
                    Saturation = 100,
                    Luminance = 100,
                }
            );

        Assert.Equal((0.5f, 0.5f, 0.5f), Run(all, (0.5f, 0.5f, 0.5f)));
        Assert.Equal((0.2f, 0.2f, 0.2f), Run(all, (0.2f, 0.2f, 0.2f)));
    }

    [Fact]
    public void SaturationMinus100_TurnsEachAnchorGrey_AtItsOwnLuma()
    {
        foreach (var id in Enum.GetValues<HslBandId>())
        {
            var anchor = Anchor(id);
            var result = Run(Only(id, new HslBand { Saturation = -100 }), InWorkingSpace(anchor));
            var s = HslStage.ToSrgbCoordinatesForTests(result.R, result.G, result.B);

            Assert.True(MathF.Abs(s.R - s.G) < Eps && MathF.Abs(s.G - s.B) < Eps, $"{id}: {s}");
            Assert.Equal(
                HslMath.Luma601(anchor.R, anchor.G, anchor.B),
                HslMath.Luma601(s.R, s.G, s.B),
                Eps
            );
        }
    }

    [Fact]
    public void LuminanceMinus100_ScalesLuma_WithoutMovingHue()
    {
        float ratio = MathF.Pow(2f, -HslStage.LuminanceStopsAtFull);
        foreach (var id in Enum.GetValues<HslBandId>())
        {
            var anchor = Anchor(id);
            var result = Run(Only(id, new HslBand { Luminance = -100 }), InWorkingSpace(anchor));
            var s = HslStage.ToSrgbCoordinatesForTests(result.R, result.G, result.B);

            Assert.Equal(
                HslMath.Luma601(anchor.R, anchor.G, anchor.B) * ratio,
                HslMath.Luma601(s.R, s.G, s.B),
                Eps
            );
            Assert.True(
                CircularDistance(
                    HslStage.PlaneAngleDeg(s.R, s.G, s.B),
                    HslStage.PlaneAngleDeg(anchor.R, anchor.G, anchor.B)
                ) < 0.5f,
                $"{id} hue moved"
            );
        }
    }

    /// <summary>Half-way from mid grey to the anchor: the same hue and plane angle, fully gated, and
    /// far enough inside the gamut that a rotation cannot be clamped. A FULLY saturated anchor rotated
    /// at ±100 leaves even ProPhoto (pure red toward orange drives blue to about -0.018 linear) and the
    /// stage's final clamp then moves its hue, so it cannot test the calibration.</summary>
    private static (float R, float G, float B) HalfSaturated((float R, float G, float B) a) =>
        (0.5f + 0.5f * (a.R - 0.5f), 0.5f + 0.5f * (a.G - 0.5f), 0.5f + 0.5f * (a.B - 0.5f));

    [Theory]
    [InlineData(100)]
    [InlineData(-100)]
    public void HueAtFull_CarriesEachAnchorOntoItsNeighbour(int slider)
    {
        foreach (var id in Enum.GetValues<HslBandId>())
        {
            int i = (int)id;
            var neighbour = HslStage.Anchors[slider > 0 ? (i + 1) % 8 : (i + 7) % 8];
            var result = Run(
                Only(id, new HslBand { Hue = slider }),
                InWorkingSpace(HalfSaturated(Anchor(id)))
            );
            var s = HslStage.ToSrgbCoordinatesForTests(result.R, result.G, result.B);

            float got = HslStage.PlaneAngleDeg(s.R, s.G, s.B);
            float want = HslStage.PlaneAngleDeg(neighbour.R, neighbour.G, neighbour.B);
            Assert.True(CircularDistance(got, want) < 1f, $"{id} at {slider}: {got}° vs {want}°");
        }
    }

    [Fact]
    public void AColourOutsideSrgb_RoundTripsWithoutClipping()
    {
        (float R, float G, float B) wide = (0.05f, 0.8f, 0.05f);
        var s = HslStage.ToSrgbCoordinatesForTests(wide.R, wide.G, wide.B);
        Assert.True(s.R < 0f || s.B < 0f, $"precondition: {s} should lie outside sRGB");

        // The pixel is green; only Magenta moves, so every effect on it is zero and only the round trip
        // through sRGB coordinates acts.
        var result = Run(Only(HslBandId.Magenta, new HslBand { Luminance = 50 }), wide);

        Assert.Equal(wide.R, result.R, 1e-3f);
        Assert.Equal(wide.G, result.G, 1e-3f);
        Assert.Equal(wide.B, result.B, 1e-3f);
    }

    [Fact]
    public void ThePlan_CompilesNoHslStage_AtIdentity()
    {
        var plain = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz
        );
        var tinted = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults with
            {
                Hsl = Only(HslBandId.Red, new HslBand { Hue = 10 }),
            },
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz
        );

        Assert.Null(plain.HslStageForTests);
        Assert.NotNull(tinted.HslStageForTests);
    }

    /// <summary>D65: HSL after the curves. Curves-then-HSL leaves a grey (every band desaturated);
    /// HSL-then-curves would let the red curve lift R off that grey.</summary>
    [Fact]
    public void Hsl_RunsAfterTheCurves()
    {
        var allGrey = new HslSettings();
        foreach (var id in Enum.GetValues<HslBandId>())
            allGrey = allGrey.With(id, new HslBand { Saturation = -100 });
        var p = DevelopParameters.Defaults with
        {
            ToneCurve = new ToneCurveSettings
            {
                Red = new DevelopCurve([new PointD(0, 0), new PointD(0.5, 0.8), new PointD(1, 1)]),
            },
            Hsl = allGrey,
        };
        var plan = CompiledDevelopPlan.Compile(p, PixelDepth.Unorm8, Matrix3.SRgbToXyz);
        var start = InWorkingSpace((0.6f, 0.4f, 0.3f));

        var (r, g, b) = plan.DisplayReferredForTests(start.R, start.G, start.B);

        Assert.Equal(r, g, Eps);
        Assert.Equal(g, b, Eps);
    }

    public static TheoryData<string> Sources => new() { "rendered", "raw", "profiled" };

    /// <summary>End to end through ProcessRow, the path the preview actually takes: every band at
    /// saturation -100 must turn coloured pixels grey, on a rendered source and on a raw one.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public void AllBandsDesaturated_TurnsColouredPixelsGrey_ThroughProcessRow(string source)
    {
        var allGrey = new HslSettings();
        foreach (var id in Enum.GetValues<HslBandId>())
            allGrey = allGrey.With(id, new HslBand { Saturation = -100 });
        var unity = new Darkraise.Imaging.Formats.Raw.RawCameraColor(
            [1f, 1f, 1f, 1f],
            [1f, 1f, 1f, 1f],
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f],
            "Test",
            "Unity"
        );
        CameraColorSource? camera = source switch
        {
            "raw" => new EmbeddedCameraColor(unity),
            "profiled" => new ProfileCameraColor(
                unity,
                Darkraise.Imaging.Formats.Dcp.DcpReader.Read(
                    Darkraise.Imaging.Tests.Formats.DcpTestCorpus.SonyAdobeStandard()
                ),
                "h"
            ),
            _ => null,
        };
        var plan = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults with
            {
                Hsl = allGrey,
            },
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz,
            camera: camera
        );
        // BGRA: a red, a green-ish, a sky blue and a skin tone.
        byte[] src = [40, 40, 200, 255, 60, 170, 90, 255, 230, 180, 110, 255, 120, 150, 210, 255];
        var dst = new byte[src.Length];

        plan.ProcessRow(src, dst);

        for (int i = 0; i < dst.Length; i += 4)
        {
            int spread =
                Math.Max(dst[i], Math.Max(dst[i + 1], dst[i + 2]))
                - Math.Min(dst[i], Math.Min(dst[i + 1], dst[i + 2]));
            Assert.True(
                spread <= 3,
                $"pixel {i / 4} came out ({dst[i + 2]},{dst[i + 1]},{dst[i]}), not grey"
            );
        }
    }

    /// <summary>The saturation gate: a near-grey keeps most of its colour when its band is fully
    /// desaturated, while a saturated colour loses all of it. Without the gate every warm grey in a
    /// picture would swing with the Orange band.</summary>
    [Fact]
    public void ANearGrey_IsOnlyPartlyAffected()
    {
        var allGrey = new HslSettings();
        foreach (var id in Enum.GetValues<HslBandId>())
            allGrey = allGrey.With(id, new HslBand { Saturation = -100 });
        (float R, float G, float B) nearGrey = (0.5f, 0.49f, 0.48f); // HSV saturation 0.04, hue 30°

        var result = Run(allGrey, InWorkingSpace(nearGrey));
        var s = HslStage.ToSrgbCoordinatesForTests(result.R, result.G, result.B);

        float before = nearGrey.R - nearGrey.B;
        float after = MathF.Max(s.R, MathF.Max(s.G, s.B)) - MathF.Min(s.R, MathF.Min(s.G, s.B));
        Assert.True(after > 0.5f * before, $"chroma {before} became {after}");
    }

    /// <summary>D65: HSL before vibrance and saturation. HSL's luminance darkens a coloured pixel before
    /// Presence greys it; with the order reversed, HSL would see only grey and leave it alone.</summary>
    [Fact]
    public void Hsl_RunsBeforePresence()
    {
        var darker = new HslSettings();
        foreach (var id in Enum.GetValues<HslBandId>())
            darker = darker.With(id, new HslBand { Luminance = -100 });
        var presence = new PresenceSettings { Saturation = -100 };
        var greyOnly = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults with
            {
                Presence = presence,
            },
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz
        );
        var both = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults with
            {
                Presence = presence,
                Hsl = darker,
            },
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz
        );
        var start = InWorkingSpace((0.2f, 0.4f, 0.8f));

        var a = greyOnly.DisplayReferredForTests(start.R, start.G, start.B);
        var b = both.DisplayReferredForTests(start.R, start.G, start.B);

        Assert.True(b.G < 0.8f * a.G, $"HSL did not darken before Presence: {b.G} vs {a.G}");
    }

    /// <summary>Spec §5.1: a colour outside sRGB survives a real Saturation and Hue change without being
    /// clipped into sRGB first. The same adjustment applied to the colour already clipped into sRGB must
    /// give a different answer, and the result must still lie outside sRGB.</summary>
    [Fact]
    public void AColourOutsideSrgb_KeepsItsGamut_ThroughAnEffect()
    {
        (float R, float G, float B) wide = (0.05f, 0.8f, 0.05f);
        var settings = Only(HslBandId.Green, new HslBand { Saturation = 50, Hue = 30 });
        var s = HslStage.ToSrgbCoordinatesForTests(wide.R, wide.G, wide.B);
        var clipped = HslStage.FromSrgbCoordinatesForTests(
            Math.Clamp(s.R, 0f, 1f),
            Math.Clamp(s.G, 0f, 1f),
            Math.Clamp(s.B, 0f, 1f)
        );

        var fromWide = Run(settings, wide);
        var fromClipped = Run(settings, clipped);
        var out_ = HslStage.ToSrgbCoordinatesForTests(fromWide.R, fromWide.G, fromWide.B);

        Assert.True(
            MathF.Min(out_.R, MathF.Min(out_.G, out_.B)) < 0f,
            $"the adjusted colour {out_} was pulled inside sRGB"
        );
        float apart = MathF.Max(
            MathF.Abs(fromWide.R - fromClipped.R),
            MathF.Max(MathF.Abs(fromWide.G - fromClipped.G), MathF.Abs(fromWide.B - fromClipped.B))
        );
        Assert.True(apart > 1e-2f, $"the wide colour was adjusted as if clipped ({apart})");
    }
}
