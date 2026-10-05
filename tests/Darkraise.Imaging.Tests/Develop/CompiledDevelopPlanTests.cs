using System.Collections.Immutable;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CompiledDevelopPlanTests
{
    /// <summary>Every test here that takes a camera but no profile means the embedded case, so the
    /// wrapping happens once here rather than at each call site.</summary>
    private static CompiledDevelopPlan Compile(
        DevelopParameters p,
        PixelDepth depth = PixelDepth.Unorm8,
        RawCameraColor? camera = null
    ) =>
        CompiledDevelopPlan.Compile(
            p,
            depth,
            Matrix3.SRgbToXyz,
            camera: camera is { } c ? new EmbeddedCameraColor(c) : null
        );

    private static byte[] Row(params byte[] bgra) => bgra;

    /// <summary>A single pixel through the plan's PUBLIC entry point at 16 bits, so the passthrough
    /// short-circuit is exercised too and the quantiser costs about 1/65535 rather than 1/255. The
    /// plan must have been compiled at <see cref="PixelDepth.Unorm16"/>.</summary>
    private static (float R, float G, float B) TransformOne(
        CompiledDevelopPlan plan,
        float r,
        float g,
        float b
    )
    {
        ushort[] src =
        [
            Depth16.FromUnit(b),
            Depth16.FromUnit(g),
            Depth16.FromUnit(r),
            ushort.MaxValue,
        ];
        var dst = new ushort[4];
        plan.ProcessRow(
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(src.AsSpan()),
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(dst.AsSpan())
        );
        return (dst[2] / 65535f, dst[1] / 65535f, dst[0] / 65535f);
    }

    /// <summary>The real Sony ILCE-6400 camera-to-sRGB matrix, measured from the corpus frame the raw
    /// tests decode (RawCameraColorTests reads these same numbers off the file). Leading 3x3,
    /// row-major; each row's fourth entry is the second green's contribution and is zero on this
    /// three-colour sensor. As-shot gains are UNITY on purpose, so the matrix is the only thing this
    /// camera does to a pixel. The daylight neutral is LibRaw's own unnormalised pre_mul for this body,
    /// green at 0.936 rather than 1 and no second green -- the shape a real read hands back.</summary>
    private static RawCameraColor SonyCamera() =>
        new(
            [1f, 1f, 1f, 1f],
            [2.6526406f, 0.93576473f, 1.4023277f, 0f],
            [
                1.5278927f,
                -0.30220068f,
                -0.22569208f,
                0f,
                -0.19239253f,
                1.6219244f,
                -0.42953187f,
                0f,
                0.014407469f,
                -0.42256084f,
                1.4081534f,
                0f,
            ],
            "Sony",
            "ILCE-6400"
        );

    /// <summary>A camera whose green response is twice its red and 1.5x its blue, with an identity
    /// camera-to-sRGB matrix so the gains are the only thing under test.</summary>
    private static RawCameraColor TestCamera() =>
        new(
            [2.0f, 1.0f, 1.5f, 1.0f],
            [1f, 1f, 1f, 1f],
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f],
            "Test",
            "Bayer"
        );

    /// <summary>The same Sony ILCE-6400 measurement as <see cref="SonyCamera"/>, but carrying the
    /// file's REAL recorded as-shot multipliers (RawColorMathTests.SonyCamera, Task 6) instead of the
    /// unity placeholder above. <see cref="SonyCamera"/> stays unity deliberately -- its own doc
    /// comment explains that other tests in this file isolate the colour matrix from the as-shot
    /// balance and depend on that -- so a realistic CamMul lives in its own fixture rather than
    /// changing the shared one.</summary>
    private static RawCameraColor SonyCameraWithRecordedBalance() =>
        new(
            [2456f, 1024f, 2264f, 1024f],
            [2.6526406f, 0.93576473f, 1.4023277f, 0f],
            [
                1.5278927f,
                -0.30220068f,
                -0.22569208f,
                0f,
                -0.19239253f,
                1.6219244f,
                -0.42953187f,
                0f,
                0.014407469f,
                -0.42256084f,
                1.4081534f,
                0f,
            ],
            "Sony",
            "ILCE-6400"
        );

    /// <summary>Builds Custom-mode parameters at a given temperature/tint, the shape every white-balance
    /// test in this class needs repeatedly.</summary>
    private static DevelopParameters ParametersAt(double kelvin, double tint = 0) =>
        DevelopParameters.Defaults with
        {
            WhiteBalance = new WhiteBalanceSettings
            {
                Mode = WhiteBalanceMode.Custom,
                TemperatureK = kelvin,
                Tint = tint,
            },
        };

    /// <summary>One fixed 16-bit grey pixel through <see cref="TransformOne"/>. White balance's whole
    /// job is to move a grey pixel off neutral, so grey is the input most sensitive to it. Deliberately
    /// dark (0.3, not the 0.5 <see cref="CustomWhiteBalance_WarmsAndCoolsAndIsNotAStub"/> uses at 8
    /// bits): a raw camera gain above 2x on this corpus body would drive a mid-grey channel past 1.0
    /// pre-matrix, clipping it to white and hiding a real gain difference behind two identical
    /// saturated channels -- measured during this task, at 0.5 the R and B channels both read 1.0000
    /// and only G carried the signal. At 0.3 all three channels stay unclipped.</summary>
    private static (float R, float G, float B) RenderProbe(CompiledDevelopPlan plan) =>
        TransformOne(plan, 0.3f, 0.3f, 0.3f);

    /// <summary>Reaches the compiled white-balance matrix through <see
    /// cref="CompiledDevelopPlan.WhiteBalanceMatrixForTests"/>, so its presence or absence can be
    /// asserted directly rather than inferred from pixels.</summary>
    private static Matrix3? WhiteBalanceMatrixOf(CompiledDevelopPlan plan) =>
        plan.WhiteBalanceMatrixForTests;

    private static float MaxChannelDelta255(
        (float R, float G, float B) a,
        (float R, float G, float B) b
    ) =>
        System.Math.Max(
            System.Math.Abs(a.R - b.R),
            System.Math.Max(System.Math.Abs(a.G - b.G), System.Math.Abs(a.B - b.B))
        ) * 255f;

    /// <summary>Both probe helpers below compare in 8-bit-equivalent counts, even though the plans
    /// under test are compiled at 16 bits, so the tolerance argument reads against this file's other
    /// 8-bit-count assertions rather than a near-invisible unit-scale fraction.</summary>
    private static void AssertProbesClose(
        (float R, float G, float B) a,
        (float R, float G, float B) b,
        double toleranceCounts255
    )
    {
        float delta = MaxChannelDelta255(a, b);
        Assert.True(
            delta <= toleranceCounts255,
            $"probes should be close: ({a.R:F4},{a.G:F4},{a.B:F4}) vs ({b.R:F4},{b.G:F4},{b.B:F4}), "
                + $"max delta {delta:F3} counts, budget {toleranceCounts255}"
        );
    }

    private static void AssertProbesApart(
        (float R, float G, float B) a,
        (float R, float G, float B) b,
        double toleranceCounts255
    )
    {
        float delta = MaxChannelDelta255(a, b);
        Assert.True(
            delta > toleranceCounts255,
            $"probes should differ by more than {toleranceCounts255} counts, but max delta was only {delta:F3}"
        );
    }

    [Fact]
    public void Defaults_ArePassthrough()
    {
        var plan = Compile(DevelopParameters.Defaults);
        Assert.True(plan.IsPassthrough);
    }

    [Fact]
    public void Defaults_CopyEveryByteUnchanged()
    {
        var plan = Compile(DevelopParameters.Defaults);
        var src = Row(10, 20, 30, 255, 0, 128, 255, 40);
        var dst = new byte[src.Length];
        plan.ProcessRow(src, dst);
        Assert.Equal(src, dst);
    }

    [Fact]
    public void Defaults_CopyEveryByteUnchanged_At16Bit()
    {
        var plan = Compile(DevelopParameters.Defaults, PixelDepth.Unorm16);
        var src = new byte[16];
        System.Random.Shared.NextBytes(src);
        var dst = new byte[src.Length];
        plan.ProcessRow(src, dst);
        Assert.Equal(src, dst);
    }

    [Fact]
    public void PlusOneEv_DoublesLinearMidGrey()
    {
        // 0.5 encoded sRGB is ~0.2140 linear; +1 EV doubles that to ~0.4280 linear, which re-encodes
        // to ~0.6867 => 175. Computed rather than eyeballed so the assertion states the maths.
        float linear = Srgb.Decode(128f / 255f) * 2f;
        byte expected = (byte)System.Math.Round(Srgb.Encode(linear) * 255f);

        var plan = Compile(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 1 },
            }
        );
        var dst = new byte[4];
        plan.ProcessRow(Row(128, 128, 128, 255), dst);

        Assert.False(plan.IsPassthrough);
        Assert.InRange(dst[0], expected - 1, expected + 1);
        Assert.InRange(dst[1], expected - 1, expected + 1);
        Assert.InRange(dst[2], expected - 1, expected + 1);
    }

    [Fact]
    public void Exposure_At16Bit_TracksThe8BitResult()
    {
        // The passthrough test above short-circuits on CopyTo, so nothing else drives the 16-bit
        // branch of the row loop. A stride slip or a wrong quantiser there would ship green.
        // Widening 8-bit input by 257 lands on exactly the same unit floats, so the two depths must
        // agree to within the 8-bit rounding step.
        var p = DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = 1.5 },
        };
        byte[] source8 = Row(40, 90, 210, 77, 250, 5, 128, 200);
        var result8 = new byte[source8.Length];
        Compile(p).ProcessRow(source8, result8);

        var source16 = new ushort[source8.Length];
        for (int i = 0; i < source8.Length; i++)
            source16[i] = Depth16.From8(source8[i]);
        var result16 = new ushort[source16.Length];
        Compile(p, PixelDepth.Unorm16)
            .ProcessRow(
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(source16.AsSpan()),
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(result16.AsSpan())
            );

        for (int i = 0; i < source16.Length; i++)
            if (i % 4 == 3)
                Assert.Equal(source16[i], result16[i]);
            else
                Assert.InRange((int)Depth16.To8(result16[i]), result8[i] - 1, result8[i] + 1);
    }

    [Fact]
    public void Exposure_LeavesAlphaAlone()
    {
        var plan = Compile(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = -2 },
            }
        );
        var dst = new byte[4];
        plan.ProcessRow(Row(200, 100, 50, 77), dst);
        Assert.Equal(77, dst[3]);
    }

    [Fact]
    public void Exposure_IsNeutral_NoColourCastOnGrey()
    {
        // The D50/D65 guard at pipeline level: a neutral input must stay neutral through the ProPhoto
        // round trip, whatever the exposure. A misadapted matrix tints greys and nothing else shows it.
        var plan = Compile(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 0.75 },
            }
        );
        var dst = new byte[4];
        plan.ProcessRow(Row(120, 120, 120, 255), dst);
        Assert.Equal(dst[0], dst[1]);
        Assert.Equal(dst[1], dst[2]);
    }

    [Fact]
    public void CustomWhiteBalance_WarmsAndCoolsAndIsNotAStub()
    {
        // Ruling 1: temperature and tint are two of the nine shipped controls, so they must MOVE
        // the picture. A no-op here would put two inert sliders on the panel.
        var warm = DevelopParameters.Defaults with
        {
            WhiteBalance = new WhiteBalanceSettings
            {
                Mode = WhiteBalanceMode.Custom,
                TemperatureK = 8000,
            },
        };
        var cool = DevelopParameters.Defaults with
        {
            WhiteBalance = new WhiteBalanceSettings
            {
                Mode = WhiteBalanceMode.Custom,
                TemperatureK = 4500,
            },
        };
        var w = new byte[4];
        var c = new byte[4];
        Compile(warm).ProcessRow(Row(128, 128, 128, 255), w);
        Compile(cool).ProcessRow(Row(128, 128, 128, 255), c);

        Assert.NotEqual(128, w[2]);
        Assert.True(w[2] > c[2], $"8000K should read warmer in red than 4500K: {w[2]} vs {c[2]}");
        Assert.True(w[0] < c[0], $"8000K should read less blue than 4500K: {w[0]} vs {c[0]}");
    }

    [Fact]
    public void AsShotWhiteBalance_ChangesNothing()
    {
        var plan = Compile(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { Contrast = 10 },
            }
        );
        var a = new byte[4];
        plan.ProcessRow(Row(90, 140, 200, 255), a);

        var withAsShot = Compile(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { Contrast = 10 },
                WhiteBalance = new WhiteBalanceSettings
                {
                    Mode = WhiteBalanceMode.AsShot,
                    TemperatureK = 9000,
                },
            }
        );
        var b = new byte[4];
        withAsShot.ProcessRow(Row(90, 140, 200, 255), b);
        Assert.Equal(a, b);
    }

    [Fact]
    public void ClippingIsSaturating_NotWrapping()
    {
        var plan = Compile(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 5 },
            }
        );
        var dst = new byte[4];
        plan.ProcessRow(Row(250, 250, 250, 255), dst);
        Assert.Equal(255, dst[0]);
        Assert.Equal(255, dst[1]);
        Assert.Equal(255, dst[2]);
    }

    // Per-function accuracy does not by itself bound end-to-end error: Transform composes FOUR transfer
    // evaluations and a matrix pair, so the errors can stack. This drives every 16-bit code through a
    // tabled plan and an exact one and bounds the difference where it actually matters -- on the output.
    [Fact]
    public void TabledTransfer_MatchesTheExactPipeline_WithinOneLsb_At16Bit()
    {
        var parameters = DevelopParameters.Defaults with
        {
            // Mode = Custom is REQUIRED: WhiteBalanceSettings.IsIdentity is Mode == AsShot, so a
            // temperature written without it leaves white balance inert and this test proves nothing.
            WhiteBalance = new WhiteBalanceSettings
            {
                Mode = WhiteBalanceMode.Custom,
                TemperatureK = 7200,
                Tint = 20,
            },
            Tone = new ToneSettings
            {
                ExposureEv = 0.8,
                Contrast = 30,
                Highlights = -40,
                Shadows = 35,
                Whites = 15,
                Blacks = -20,
            },
            Presence = new PresenceSettings { Vibrance = 40, Saturation = -15 },
        };

        var src = new byte[65536 * 4 * 2];
        var s = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(src.AsSpan());
        for (int c = 0; c <= 65535; c++)
        {
            s[c * 4] = (ushort)c;
            s[c * 4 + 1] = (ushort)c;
            s[c * 4 + 2] = (ushort)c;
            s[c * 4 + 3] = 65535;
        }

        var tabled = new byte[src.Length];
        Compile(parameters, PixelDepth.Unorm16).ProcessRow(src, tabled);

        var exact = new byte[src.Length];
        CompiledDevelopPlan
            .Compile(parameters, PixelDepth.Unorm16, Matrix3.SRgbToXyz, exactTransfer: true)
            .ProcessRow(src, exact);

        var t = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(tabled);
        var e = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(exact);
        int worst = 0;
        for (int i = 0; i < t.Length; i++)
            worst = System.Math.Max(worst, System.Math.Abs(t[i] - e[i]));
        Assert.True(
            worst <= 1,
            $"tabled pipeline differs from exact by {worst} counts, budget is 1"
        );
    }

    // A raw capture is unbalanced by construction: the sensor's green response is roughly twice red and
    // blue, and the as-shot multipliers are what correct it. So compiling with camera colour must move
    // a neutral-intent camera-space pixel measurably closer to neutral than compiling without it. This
    // compares two compiles of the SAME parameters, so the only variable is the camera argument.
    [Fact]
    public void CompilingWithCameraColour_NeutralisesARawCapture()
    {
        var camera = TestCamera();

        var withCamera = Compile(DevelopParameters.Defaults, PixelDepth.Unorm16, camera);
        var without = Compile(DevelopParameters.Defaults, PixelDepth.Unorm16);

        // A pixel as the sensor recorded a grey card: green high, red and blue low by the reciprocal of
        // the as-shot gains.
        const float g = 0.5f;
        float r = g / 2.0f;
        float b = g / 1.5f;

        var balanced = TransformOne(withCamera, r, g, b);
        var raw = TransformOne(without, r, g, b);

        Assert.True(
            Spread(balanced) < Spread(raw),
            $"camera-aware spread {Spread(balanced):F4} should be below the untouched {Spread(raw):F4}"
        );
        Assert.True(
            Spread(balanced) < 0.02f,
            $"a grey card should come out near neutral, but the spread was {Spread(balanced):F4}"
        );

        static float Spread((float R, float G, float B) p) =>
            System.Math.Max(p.R, System.Math.Max(p.G, p.B))
            - System.Math.Min(p.R, System.Math.Min(p.G, p.B));
    }

    // The defect this guards is invisible to any test that calls the transform directly: a raw file
    // opens at DEFAULT parameters, and if IsPassthrough still answered on the parameters alone every
    // raw pixel in production would take the byte copy at the top of ProcessRow and none of the camera
    // colour would ever run -- the whole point of v0.20, silently unmet, with a green suite.
    [Fact]
    public void CameraColour_SurvivesDefaultParameters()
    {
        var plan = Compile(DevelopParameters.Defaults, PixelDepth.Unorm8, TestCamera());

        Assert.False(plan.IsPassthrough);

        var src = Row(85, 128, 64, 255);
        var dst = new byte[src.Length];
        plan.ProcessRow(src, dst);
        Assert.NotEqual(src, dst);
        Assert.Equal(255, dst[3]);
    }

    // The two tests above cannot see the camera MATRIX at all: their camera carries an identity RgbCam,
    // so CameraToWorking collapses to a white-preserving hop and both inspect a pixel that is neutral
    // by the time it reaches one. Deleting cameraToWorking.Apply from Transform leaves them green.
    // Task 4 pins the matrix in isolation; what this pins is that the PIPELINE calls it, which is the
    // half of the camera colour this task exists to establish.
    //
    // A real camera-to-sRGB matrix has rows summing to 1, so it leaves a neutral pixel alone -- feeding
    // it grey would rebuild the same blind spot with better numbers. Hence a sample with real chroma,
    // and unity as-shot gains so the matrix is the ONLY difference between the two compiles.
    [Fact]
    public void TheCameraMatrix_ReachesThePixels_NotJustTheCompile()
    {
        var sony = SonyCamera();
        var unmapped = sony with { RgbCam = [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f] };

        // A warm, red-dominant camera-space sample, chosen so no channel clips at either end: the
        // brightest output lands near 0.95, which leaves the movement below visible rather than
        // saturated away.
        const float r = 0.5f;
        const float g = 0.35f;
        const float b = 0.25f;

        var mapped = TransformOne(
            Compile(DevelopParameters.Defaults, PixelDepth.Unorm16, sony),
            r,
            g,
            b
        );
        var flat = TransformOne(
            Compile(DevelopParameters.Defaults, PixelDepth.Unorm16, unmapped),
            r,
            g,
            b
        );

        // The Sony matrix pulls red UP and blue DOWN on this sample -- roughly +27 and -13 counts of
        // 255. Asserting both directions, rather than a bare inequality, is what makes a transposed or
        // reversed matrix fail here too.
        Assert.True(
            mapped.R - flat.R > 0.05f,
            $"the camera matrix should lift red: mapped {mapped.R:F4} vs unmapped {flat.R:F4}"
        );
        Assert.True(
            flat.B - mapped.B > 0.02f,
            $"the camera matrix should lower blue: mapped {mapped.B:F4} vs unmapped {flat.B:F4}"
        );
    }

    /// <summary>
    /// A raw plan at Custom must neutralise through the CAMERA path, not the rendered one.
    /// PRESENCE CONTROLS FIRST -- a rendered plan at these same parameters does build an adaptation,
    /// and a raw plan at two different temperatures does produce two different pictures. Without them,
    /// "no Bradford here" is satisfied by a plan that applies no white balance at all.
    /// </summary>
    [Fact]
    public void ARawPlanAtCustom_NeutralisesInCameraSpace_NotByAdaptation()
    {
        var warm = ParametersAt(3000);
        var cool = ParametersAt(8000);

        // PRESENCE 1: the rendered path really does adapt at these parameters.
        var rendered = CompiledDevelopPlan.Compile(warm, PixelDepth.Unorm16, Matrix3.SRgbToXyz);
        Assert.False(rendered.IsPassthrough);
        Assert.NotEqual(
            RenderProbe(rendered),
            RenderProbe(CompiledDevelopPlan.Compile(cool, PixelDepth.Unorm16, Matrix3.SRgbToXyz))
        );

        // PRESENCE 2: the raw path responds to temperature at all.
        var rawWarm = CompiledDevelopPlan.Compile(
            warm,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new EmbeddedCameraColor(SonyCamera())
        );
        var rawCool = CompiledDevelopPlan.Compile(
            cool,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new EmbeddedCameraColor(SonyCamera())
        );
        Assert.NotEqual(RenderProbe(rawWarm), RenderProbe(rawCool));

        // THE ABSENCE: the raw plan holds no white-balance matrix.
        Assert.Null(WhiteBalanceMatrixOf(rawWarm));
        Assert.NotNull(WhiteBalanceMatrixOf(rendered));
    }

    /// <summary>Preset-mode parameters, the branch every other white-balance test in this class skips
    /// by going straight to Custom.</summary>
    private static DevelopParameters ParametersAtPreset(WhiteBalanceMode mode) =>
        DevelopParameters.Defaults with
        {
            WhiteBalance = new WhiteBalanceSettings { Mode = mode },
        };

    /// <summary>
    /// A preset arriving on a RENDERED document -- which persistence permits, since nothing at the model
    /// layer restricts modes to raw sources (the rule is a UI gate) -- must resolve to a real Bradford
    /// adaptation rather than being a silent no-op. <c>BuildWhiteBalance</c>'s condition was written for
    /// exactly this case: it excludes only As-Shot, not every non-Custom mode.
    /// </summary>
    [Fact]
    public void ARenderedPlanAtAPreset_BuildsAnAdaptationFromThePresetsOwnNumbers()
    {
        var plan = CompiledDevelopPlan.Compile(
            ParametersAtPreset(WhiteBalanceMode.Tungsten),
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz
        );

        Assert.NotNull(WhiteBalanceMatrixOf(plan));
        Assert.False(plan.IsPassthrough);

        // It reaches the pixels: a preset renders differently from As-Shot, which on a rendered source
        // is the byte-for-byte passthrough.
        var asShot = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz
        );
        AssertProbesApart(RenderProbe(plan), RenderProbe(asShot), 3);

        // ...and it is the PRESET's own illuminant that got through, not the stored 6500/0 default:
        // Custom at Tungsten's 2850 K renders the same picture, and Custom at the default does not.
        AssertProbesClose(
            RenderProbe(plan),
            RenderProbe(
                CompiledDevelopPlan.Compile(
                    ParametersAt(2850),
                    PixelDepth.Unorm16,
                    Matrix3.SRgbToXyz
                )
            ),
            0.5
        );
        AssertProbesApart(
            RenderProbe(plan),
            RenderProbe(
                CompiledDevelopPlan.Compile(
                    ParametersAt(6500),
                    PixelDepth.Unorm16,
                    Matrix3.SRgbToXyz
                )
            ),
            3
        );
    }

    /// <summary>
    /// The raw half of the same branch: a preset on a raw document neutralises through camera gains at
    /// the preset's resolved numbers and builds NO adaptation, exactly as Custom does. Balancing twice
    /// is the defect v0.20 shipped, and a preset is the mode no other test in this class covered.
    /// </summary>
    [Fact]
    public void ARawPlanAtAPreset_NeutralisesThroughCameraGains_WithNoAdaptation()
    {
        var camera = SonyCameraWithRecordedBalance();
        var plan = CompiledDevelopPlan.Compile(
            ParametersAtPreset(WhiteBalanceMode.Tungsten),
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new EmbeddedCameraColor(camera)
        );

        Assert.Null(WhiteBalanceMatrixOf(plan));

        // PRESENCE: the preset really did rebalance the capture, so the null above is not satisfied by
        // a plan that applied no white balance at all.
        var asShot = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new EmbeddedCameraColor(camera)
        );
        AssertProbesApart(RenderProbe(plan), RenderProbe(asShot), 3);

        // ...through the camera path at the preset's resolved illuminant: Custom at 2850 K matches.
        var custom = CompiledDevelopPlan.Compile(
            ParametersAt(2850),
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new EmbeddedCameraColor(camera)
        );
        AssertProbesClose(RenderProbe(plan), RenderProbe(custom), 0.5);
    }

    /// <summary>
    /// As-Shot on a raw source renders through the file's OWN recorded multipliers, never through the
    /// derived reading pushed back through the model. This is the invariant the whole version rests on:
    /// a rounding error in the inverse must not change how a raw file opens.
    /// </summary>
    [Fact]
    public void AsShot_RendersThroughTheFilesOwnMultipliers()
    {
        var camera = SonyCameraWithRecordedBalance();
        var asShot = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new EmbeddedCameraColor(camera)
        );

        var (kelvin, tint) = RawColorMath.ReadingFor(camera);
        var custom = CompiledDevelopPlan.Compile(
            ParametersAt(kelvin, tint),
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new EmbeddedCameraColor(camera)
        );

        // Close, because the reading round-trips: this is the anti-lurch guarantee.
        AssertProbesClose(RenderProbe(asShot), RenderProbe(custom), 3);

        // PRESENCE CONTROL: Custom two thousand kelvin away differs by MORE than that tolerance, so
        // the assertion above cannot be satisfied by a Custom path still calling AsShotGains.
        var far = CompiledDevelopPlan.Compile(
            ParametersAt(kelvin + 2000, tint),
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new EmbeddedCameraColor(camera)
        );
        AssertProbesApart(RenderProbe(asShot), RenderProbe(far), 3);
    }

    /// <summary>The corpus profile, parsed once. <see cref="DcpProfile"/> is immutable and the file is
    /// 120 KB, so re-reading it per test would be the slowest thing in this class for nothing.</summary>
    private static readonly DcpProfile SonyProfile = DcpReader.Read(
        DcpTestCorpus.SonyAdobeStandard()
    );

    [Fact]
    public void ARawPlanWithAProfile_RendersDifferentlyFromTheEmbeddedMatrix()
    {
        var camera = SonyCameraWithRecordedBalance();
        var embedded = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new EmbeddedCameraColor(camera)
        );
        var profiled = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new ProfileCameraColor(camera, SonyProfile, "h")
        );

        AssertProbesApart(RenderProbe(embedded), RenderProbe(profiled), 1.0);
    }

    /// <summary>
    /// The As-Shot invariant survives the profile: a raw document still renders through the file's own
    /// recorded multipliers. What the profile changes is the matrix, never the gains.
    /// </summary>
    [Fact]
    public void AsShotWithAProfile_StillUsesTheFilesOwnMultipliers()
    {
        var camera = SonyCameraWithRecordedBalance();
        var profiled = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new ProfileCameraColor(camera, SonyProfile, "h")
        );

        Assert.Equal(RawColorMath.AsShotGains(camera), profiled.CameraGainsForTests);
    }

    /// <summary>
    /// Spec §5.3, the D50 cancellation pinned BEHAVIOURALLY rather than numerically. A forward matrix
    /// maps a unit camera neutral to XYZ D50; the working space is D65-referenced, so the Bradford
    /// adaptation is what makes the two ends cancel and the neutral come back out neutral. Asserting
    /// on working-space SATURATION rather than on the matrix residual is deliberate: the composition
    /// is float32 through a cofactor inverse and its true residual is about 1.8e-6, so any tolerance
    /// tighter than about 1e-5 on the raw matrix would be wrong for the arithmetic.
    ///
    /// <para>2850 K is illuminant 1's own temperature (code 17), so <c>ForwardMatrixAt</c> returns
    /// ForwardMatrix1 unblended and this reads the SHIPPED matrix rather than an interpolation.</para>
    ///
    /// <para>BOTH arms are required and the second is what makes this able to fail: without it, a
    /// version that dropped the adaptation entirely could still be argued into the bound by a
    /// sufficiently generous threshold. Measured, not assumed: the adapted arm lands at 3.8e-4
    /// against the 1e-3 bound, the unadapted arm at 0.27 against the 0.1 bound.</para>
    /// </summary>
    [Fact]
    public void TheBradfordAdaptation_MakesTheForwardMatrixCarryANeutralToANeutral()
    {
        const double illuminant1K = 2850;
        var source = new ProfileCameraColor(SonyCameraWithRecordedBalance(), SonyProfile, "h");
        var xyzToWorking = Matrix3.ProPhotoToXyz.Inverse();

        xyzToWorking
            .Multiply(source.CameraToXyzAt(illuminant1K, (1f, 1f, 1f)))
            .Apply(1f, 1f, 1f, out float ar, out float ag, out float ab);
        float adapted = WorkingSaturation(ar, ag, ab);
        Assert.True(
            adapted < 1e-3f,
            $"a unit camera neutral through ForwardMatrix1 reached working-space saturation "
                + $"{adapted:G6}; the D50 adaptation should hold it below 1e-3"
        );

        float[] forward = SonyProfile.ForwardMatrixAt(illuminant1K)!;
        var unadapted = new Matrix3(
            forward[0],
            forward[1],
            forward[2],
            forward[3],
            forward[4],
            forward[5],
            forward[6],
            forward[7],
            forward[8]
        );
        xyzToWorking
            .Multiply(unadapted)
            .Apply(1f, 1f, 1f, out float ur, out float ug, out float ub);
        float raw = WorkingSaturation(ur, ug, ub);
        Assert.True(
            raw > 0.1f,
            $"with the Bradford removed the same neutral reached only {raw:G6}; if this arm cannot "
                + "reach 0.1 the first arm is not discriminating anything"
        );
    }

    // HSV saturation, the same (max - min) / max the tables index by, so the bound above is stated in
    // the quantity the pipeline actually cares about rather than in matrix components.
    private static float WorkingSaturation(float r, float g, float b)
    {
        float max = MathF.Max(r, MathF.Max(g, b));
        float min = MathF.Min(r, MathF.Min(g, b));
        return max <= 0f ? 0f : (max - min) / max;
    }

    /// <summary>
    /// The cap averages rather than throwing, and does so deterministically -- the DNG SDK's policy.
    /// A step-function matrix provably oscillates, which is what makes this reachable at all.
    /// </summary>
    [Fact]
    public void OnReachingTheCap_TheReadingAveragesTheLastTwoIterates()
    {
        var camera = RawColorMathTests.SonyCamera();
        var cool = RawColorMath.XyzToCamera(camera);
        var warm = cool.Multiply(new Matrix3(1.06f, 0, 0, 0, 1f, 0, 0, 0, 0.94f));
        var gains = RawColorMath.GainsFor(cool, 5200, 0);

        // Recording what the loop ASKS for is the only way to see its iterates: the pass that produces
        // the final one never feeds it back. The orbit is a 2-cycle, so that unseen final iterate is
        // seen[^2] again -- which the assertions below check before relying on it.
        var seen = new List<double>();
        Matrix3 Step(double k)
        {
            seen.Add(k);
            return k > 5200 ? cool : warm;
        }

        RawColorMath.ReadingFor(Step, gains, out double first, out _, out int passes);
        RawColorMath.ReadingFor(
            k => k > 5200 ? cool : warm,
            gains,
            out double second,
            out _,
            out _
        );

        Assert.Equal(RawColorMath.MaxReadingPasses, passes);
        Assert.Equal(first, second, 1e-9); // deterministic, not whatever the loop happened to end on

        // The orbit really does alternate between two values. Without this the reconstruction below
        // would assume the very thing the averaging policy is justified by.
        Assert.Equal(seen[^3], seen[^1], 1e-9);
        Assert.Equal(seen[^4], seen[^2], 1e-9);

        // Averaged in RECIPROCAL temperature, which is where this loop's own tolerance and a DCP's
        // interpolation weight both live.
        double expected = 2_000_000.0 / ((1_000_000.0 / seen[^1]) + (1_000_000.0 / seen[^2]));
        Assert.Equal(expected, first, 1e-6);

        // PRESENCE CONTROL: the midpoint sits hundreds of kelvin from either iterate, so the previous
        // policy -- return whichever the loop ended on -- fails the line above outright rather than
        // squeaking through its tolerance.
        Assert.True(
            System.Math.Abs(first - seen[^1]) > 300 && System.Math.Abs(first - seen[^2]) > 300,
            $"the averaged {first:F2} K should sit well away from both iterates, "
                + $"{seen[^1]:F2} K and {seen[^2]:F2} K"
        );
    }

    /// <summary>
    /// The illuminant As-Shot renders at is read back through the ACTIVE source's matrices, not
    /// through the camera's embedded ones. It has to be: with a profile the rendering matrix is
    /// INTERPOLATED at this temperature, so reading it off the wrong matrices would render the picture
    /// at an illuminant the profile never named -- and nothing on screen would say so.
    /// </summary>
    [Fact]
    public void TheAsShotTemperature_IsReadThroughTheActiveSource()
    {
        var camera = SonyCameraWithRecordedBalance();
        var source = new ProfileCameraColor(camera, SonyProfile, "h");
        var profiled = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: source
        );
        var embedded = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new EmbeddedCameraColor(camera)
        );

        RawColorMath.ReadingFor(
            source.XyzToCameraAt,
            RawColorMath.AsShotGains(camera),
            out double throughTheProfile,
            out _,
            out _
        );
        Assert.Equal(throughTheProfile, profiled.CameraNeutral!.Value.TemperatureK, 1e-9);

        // PRESENCE CONTROL: the two sources genuinely read the same recorded neutral as different
        // illuminants -- about 27 K apart on this body -- so the equality above cannot be satisfied by
        // a plan still solving against the embedded matrix.
        Assert.True(
            System.Math.Abs(
                embedded.CameraNeutral!.Value.TemperatureK
                    - profiled.CameraNeutral!.Value.TemperatureK
            ) > 10,
            $"embedded read {embedded.CameraNeutral!.Value.TemperatureK:F4} K and the profile "
                + $"{profiled.CameraNeutral!.Value.TemperatureK:F4} K -- too close to tell apart"
        );
    }

    /// <summary>
    /// Custom mode's GAINS come from the active source too. As-Shot cannot show this -- there the
    /// gains are the file's own recorded multipliers whatever colour it is rendered through -- so
    /// Custom is the only branch where a profile is allowed to move them.
    /// </summary>
    [Fact]
    public void ACustomPlanWithAProfile_TakesItsGainsFromTheProfilesMatrix()
    {
        var camera = SonyCameraWithRecordedBalance();
        var source = new ProfileCameraColor(camera, SonyProfile, "h");
        var parameters = ParametersAt(3000);
        var profiled = CompiledDevelopPlan.Compile(
            parameters,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: source
        );
        var embedded = CompiledDevelopPlan.Compile(
            parameters,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new EmbeddedCameraColor(camera)
        );

        Assert.Equal(
            RawColorMath.GainsFor(source.XyzToCameraAt(3000), 3000, 0),
            profiled.CameraGainsForTests
        );

        // PRESENCE CONTROL: the profile's matrix at 3000 K really is a different matrix, so the
        // equality above is not one the embedded path would satisfy as well.
        var e = embedded.CameraGainsForTests!.Value;
        var p = profiled.CameraGainsForTests!.Value;
        Assert.True(
            System.Math.Abs(e.R - p.R) > 0.005f && System.Math.Abs(e.B - p.B) > 0.005f,
            $"embedded gains ({e.R:F6}, {e.G:F6}, {e.B:F6}) vs profiled ({p.R:F6}, {p.G:F6}, {p.B:F6})"
        );
    }

    /// <summary>
    /// PRESENCE CONTROL: a continuous two-illuminant profile -- the real case -- settles well inside
    /// the cap across the whole slider range, so the averaging above is a genuine edge and not the
    /// normal path.
    /// </summary>
    [Theory]
    [InlineData(2000.0)]
    [InlineData(4407.0)]
    [InlineData(6500.0)]
    [InlineData(20000.0)]
    public void ARealProfilesInverse_SettlesWellInsideTheCap(double kelvin)
    {
        var camera = RawColorMathTests.SonyCamera();
        var source = new ProfileCameraColor(camera, SonyProfile, "h");
        var gains = RawColorMath.GainsFor(source.XyzToCameraAt(kelvin), kelvin, 0);

        RawColorMath.ReadingFor(source.XyzToCameraAt, gains, out _, out _, out int passes);

        Assert.True(
            passes < RawColorMath.MaxReadingPasses / 2,
            $"a continuous profile took {passes} passes at {kelvin} K"
        );
    }

    /// <summary>
    /// A ProfileToneCurve maps linear light to linear light, and the document transfer encodes its
    /// output. That makes the curve's SHAPE the thing these tests turn on, so this is Adobe's own data
    /// -- <see cref="DcpTestFixtures.CameraStandardToneCurve"/>, the 128 points from Camera Standard
    /// for this body -- rather than a shape written here. The previous fixture was hand-drawn and
    /// happened to look like a display encode, which is why the whole suite agreed with a pipeline
    /// that applied the curve IN PLACE OF the encode; a real curve's near-identity toe is what
    /// separates the two placements. It has to be supplied at all because the corpus Adobe Standard
    /// profile carries no ProfileToneCurve tag --
    /// <see cref="TheShippedProfile_CarriesNoToneCurve_AndKeepsTheDocumentTransfer"/> pins that.
    /// </summary>
    private static ImmutableArray<PointD> ARealProfileToneCurve() =>
        DcpTestFixtures.CameraStandardToneCurve();

    /// <summary>The corpus profile's matrices carrying the real curve above, so a rendered comparison
    /// isolates the curve: both sides of every probe below render through identical colour, and the
    /// curve is the only thing that differs.</summary>
    private static DcpProfile CorpusProfileWithACurve() =>
        DcpReader.Read(DcpTestCorpus.SonyAdobeStandard()) with
        {
            ToneCurve = ARealProfileToneCurve(),
        };

    [Fact]
    public void AProfilesToneCurve_MovesTheRenderedColour()
    {
        var camera = SonyCameraWithRecordedBalance();
        var withoutCurve = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());
        var profile = CorpusProfileWithACurve();
        // PRESENCE FIRST: the substitution under test is one that can happen rather than one that
        // silently never does. Asserted on the SUPPLIED curve -- the shipped file has none.
        Assert.NotEmpty(profile.ToneCurve);

        var curved = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new ProfileCameraColor(camera, profile, "h")
        );
        var plain = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new ProfileCameraColor(camera, withoutCurve, "h")
        );

        AssertProbesApart(RenderProbe(curved), RenderProbe(plain), 2.0);
    }

    [Fact]
    public void TheToneLut_IsMonotonicAndSpansTheUnitInterval()
    {
        var profile = DcpReader.Read(DcpTestFixtures.WithToneCurve(9));

        var lut = DcpToneCurve.BuildToneLut(profile.ToneCurve, 8192);

        Assert.Equal(8193, lut.Length);
        Assert.InRange(lut[0], -1e-4f, 1e-4f);
        Assert.InRange(lut[^1], 1f - 1e-3f, 1f + 1e-4f);
        for (int i = 1; i < lut.Length; i++)
            Assert.True(lut[i] >= lut[i - 1] - 1e-6f, $"the curve decreases at sample {i}");
    }

    /// <summary>
    /// A profile's tone curve lifts the midtones a long way off a straight line -- that lift is most of
    /// what a person would see if a profile carried one. A curve that came out as the identity would
    /// satisfy monotonicity and the endpoints while doing nothing.
    /// </summary>
    [Fact]
    public void TheToneLut_IsNotTheIdentity()
    {
        var lut = DcpToneCurve.BuildToneLut(ARealProfileToneCurve(), 8192);

        int mid = lut.Length / 2;
        Assert.True(
            Math.Abs(lut[mid] - 0.5f) > 0.02f,
            $"midpoint {lut[mid]:F4} is within 0.02 of the identity; the curve is doing nothing"
        );
    }

    /// <summary>
    /// A fact about the SHIPPED data, not an edge case: Adobe Standard for this body carries no
    /// ProfileToneCurve tag, so the curve stage is dormant on every picture this version can
    /// actually open. Adobe's own renderer would put its default base curve here; this version does
    /// not, and this test is where that decision is visible.
    /// </summary>
    [Fact]
    public void TheShippedProfile_CarriesNoToneCurve_AndKeepsTheDocumentTransfer()
    {
        var camera = SonyCameraWithRecordedBalance();
        var profile = DcpReader.Read(DcpTestCorpus.SonyAdobeStandard());

        // PRESENCE CONTROL, FIRST: the same profile with a curve attached DOES compile a table, so the
        // nulls below are the absent tag speaking and not a substitution that never works at all.
        var curved = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new ProfileCameraColor(camera, CorpusProfileWithACurve(), "h")
        );
        Assert.NotNull(curved.ProfileToneLutForTests);

        Assert.Empty(profile.ToneCurve);

        var profiled = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new ProfileCameraColor(camera, profile, "h")
        );

        Assert.Null(profiled.ProfileToneLutForTests);
    }

    /// <summary>
    /// A one-point curve is not a curve a spline can be fitted through, and the reader will hand one
    /// over rather than refuse it -- an odd FLOAT count is what it rejects, not a short even one.
    /// Returning no table is what keeps that from reaching the spline's arithmetic.
    /// </summary>
    [Fact]
    public void AToneCurveTooShortToFit_BuildsNoTable()
    {
        // PRESENCE CONTROL, FIRST: two points DO build a table, so the emptiness below is the length
        // guard speaking rather than a builder that returns nothing whatever it is given.
        Assert.NotEmpty(
            DcpToneCurve.BuildToneLut([new PointD(0.0, 0.0), new PointD(1.0, 1.0)], 8192)
        );

        Assert.Empty(DcpToneCurve.BuildToneLut([new PointD(0.4, 0.6)], 8192));
    }

    /// <summary>
    /// The curve runs at stage 4 on LINEAR light and the document transfer encodes its output. Stage
    /// 7's decode and final encode are the document's transfer and must stay it; applying the curve
    /// there as well would push the picture through it twice.
    ///
    /// <para>A NEUTRAL raw pixel is what makes the claim checkable without a single matrix. Stages 1
    /// to 3 land it on some (w, w, w); the default tone and presence stages are the identity on a
    /// neutral; and stage 7's matrix pair is an exact inverse. So the two plans below differ by
    /// exactly one composition, and their rendered values must satisfy
    /// <c>curved = sRGBencode(curve(sRGBdecode(plain)))</c>, where <c>plain = sRGBencode(w)</c> --
    /// with no knowledge of w, of the camera matrices, or of the illuminant.</para>
    ///
    /// <para>The REVERSAL CONTROL below is the point of the test. v0.22 shipped the curve as a
    /// replacement for the encode rather than a stage before it, which satisfies
    /// <c>curved = curve(sRGBdecode(plain))</c> instead -- the identity this test used to assert. Both
    /// identities are checked at every probe: the correct one within a rendering tolerance, the
    /// shipped defect's one rejected by a margin far larger than that tolerance.</para>
    /// </summary>
    [Fact]
    public void TheProfileCurve_RunsOnLinearLightAndTheTransferEncodesIt()
    {
        var camera = SonyCameraWithRecordedBalance();
        var gains = RawColorMath.AsShotGains(camera);
        var lut = DcpToneCurve.BuildToneLut(ARealProfileToneCurve(), 8192);
        var plainPlan = PlanFor(camera, DcpReader.Read(DcpTestCorpus.SonyAdobeStandard()));
        var curvedPlan = PlanFor(camera, CorpusProfileWithACurve());

        foreach (float level in new[] { 0.10f, 0.30f, 0.60f })
        {
            // Proportional to 1/gains, so the plan's own multipliers bring all three channels level.
            float r = level / gains.R;
            float b = level / gains.B;
            var plain = TransformOne(plainPlan, r, level, b);
            var curved = TransformOne(curvedPlan, r, level, b);

            // PRESENCE CONTROL: the curve moves this probe far further than the tolerance below
            // allows, so the identity is not one a no-op curve would satisfy for free.
            AssertProbesApart(curved, plain, 2.0);

            AssertEncodedCurveOfDecoded(lut, plain.R, curved.R, level, "R");
            AssertEncodedCurveOfDecoded(lut, plain.G, curved.G, level, "G");
            AssertEncodedCurveOfDecoded(lut, plain.B, curved.B, level, "B");
        }
    }

    private static CompiledDevelopPlan PlanFor(RawCameraColor camera, DcpProfile profile) =>
        CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new ProfileCameraColor(camera, profile, "h")
        );

    /// <summary>Plans over <see cref="UnityCamera"/> (CamMul all equal, so
    /// <c>AsShotGains</c> is exactly (1,1,1) and the composed matrix is the corpus profile's OWN
    /// <c>ForwardMatrixAt</c> unmixed with any camera-specific gain) so every render below isolates the
    /// PROFILE -- its matrices, illuminant blend and tables -- from a second, independent camera
    /// fixture's own numbers.</summary>
    private static CompiledDevelopPlan PlanForProfile(DcpProfile profile) =>
        PlanFor(UnityCamera(), profile);

    // Tolerance is two 16-bit LSBs (1.5e-5 each). The measured residual is under 8e-6 at every level
    // and channel; the slack absorbs the transfer tables' own round trip, which the outer encode
    // amplifies by its own slope, and nothing more.
    private static void AssertEncodedCurveOfDecoded(
        float[] lut,
        float plain,
        float curved,
        float level,
        string channel
    )
    {
        float linear = SampleCurve(lut, SrgbTransfer.Decode(plain));
        float expected = SrgbTransfer.Encode(linear);
        Assert.True(
            System.Math.Abs(curved - expected) < 3e-5f,
            $"at level {level:F2} channel {channel}: the curve is not being applied to linear light at "
                + $"stage 4 with the document transfer after it -- rendered {curved:F6}, but "
                + $"sRGBencode(curve(sRGBdecode({plain:F6}))) is {expected:F6}"
        );

        // REVERSAL BACKSTOP, and it is SHADOWED: v0.22's shipped composition -- the curve standing in
        // FOR the encode -- is what this probe would read if the fix were reverted, and this assertion
        // does reject it, by a measured 0.053 at the two placements' CLOSEST probe (level 0.60) and
        // 0.287 at their furthest, a floor 53x under the smallest real separation. But the identity
        // above fires FIRST on that revert, so this line cannot be the assertion that fails and must
        // not be credited as the thing pinning placement. It is kept as a redundant guard against a
        // future edit that weakens the identity's tolerance rather than removing it.
        Assert.True(
            System.Math.Abs(curved - linear) > 1e-3f,
            $"at level {level:F2} channel {channel}: rendered {curved:F6} is indistinguishable from "
                + $"curve(sRGBdecode({plain:F6})) = {linear:F6}, the composition v0.22 shipped, so this "
                + "probe cannot tell the two placements apart"
        );
    }

    private static float SampleCurve(float[] lut, float v)
    {
        float x = System.Math.Clamp(v, 0f, 1f) * 8192f;
        int i = (int)x;
        return i >= 8192 ? lut[8192] : lut[i] + ((lut[i + 1] - lut[i]) * (x - i));
    }

    // ---- Applying the profile colour tables in the develop pipeline ------------------------------

    // Spec section 3.4: the HueSatMap belongs in the camera-to-XYZ mapping, BEFORE exposure; the
    // LookTable belongs after exposure and before the tone curve. Placement is what a golden cannot
    // see, so it is asserted as an algebraic identity instead: doubling exposure must scale a
    // HueSatMap-only render's linear result exactly, because the table ran before the scalar.
    //
    // PlacementTable below MUST vary across at least two value divisions, and MUST be the exact same
    // table TheLookTable_RunsAfterExposure uses. A ValueDivisions == 1 table -- e.g. the "identity"
    // shape ANegativeChannel_RendersTheSameWithAndWithoutATable uses below -- samples the SAME
    // (hueShift, satScale, valScale) triple regardless of the value coordinate
    // (DcpColorTable.Split's own doc comment: a single division is constant along that axis), so
    // Apply commutes EXACTLY with any positive scalar and this test would pass whichever side of the
    // exposure multiply the table sat on -- it would not be pinning placement at all. The coupling
    // with the LookTable test below is deliberate, not incidental: that test asserts NON-exact
    // scaling, which the SAME table can only produce if its value axis genuinely discriminates -- so
    // that test passing is itself the proof this one has something to fail against.
    [Fact]
    public void TheHueSatMap_RunsBeforeExposure()
    {
        var atZero = PlanWithHueSatMapOnly(exposureEv: 0);
        var atOne = PlanWithHueSatMapOnly(exposureEv: 1);

        float[] a = RenderLinear(atZero, 0.4f, 0.1f, 0.05f);
        float[] b = RenderLinear(atOne, 0.4f, 0.1f, 0.05f);

        for (int i = 0; i < 3; i++)
            Assert.Equal(a[i] * 2f, b[i], 3);
    }

    // The mirror image: a LookTable-only plan does NOT scale exactly, because the table runs after
    // the exposure scalar and its saturation clamp and hue shift are not linear in the input.
    //
    // Shares PlacementTable with TheHueSatMap_RunsBeforeExposure above -- see that test's comment for
    // why. The real shipped HueSatMap is 90 x 30 x 1 -- DcpReaderTests pins those dimensions against
    // the corpus file -- and Split's own doc comment records
    // that a single value division makes a table constant along that axis: for the SHIPPED profile
    // the hue/sat map's placement relative to exposure is genuinely unobservable in the rendered
    // output, and the synthetic value axis here is what makes placement checkable at all. The shipped
    // LookTable is 36 x 8 x 16, so this test -- shaped like the real one -- is the stronger of the two.
    [Fact]
    public void TheLookTable_RunsAfterExposure()
    {
        var atZero = PlanWithLookTableOnly(exposureEv: 0);
        var atOne = PlanWithLookTableOnly(exposureEv: 1);

        float[] a = RenderLinear(atZero, 0.4f, 0.1f, 0.05f);
        float[] b = RenderLinear(atOne, 0.4f, 0.1f, 0.05f);

        Assert.False(
            Math.Abs((a[0] * 2f) - b[0]) < 1e-4f
                && Math.Abs((a[1] * 2f) - b[1]) < 1e-4f
                && Math.Abs((a[2] * 2f) - b[2]) < 1e-4f,
            "a LookTable applied before exposure would scale exactly, which is the placement bug "
                + "this test exists to catch"
        );
    }

    // Spec D54. A working-space pixel with a negative channel must render identically with and
    // without a table, because the pin at zero reproduces exactly what stage 4's Math.Max already
    // did. Without the pin, HSV over a negative channel CHANGES HUE: a working-space pixel at
    // (0.5, -0.1, -0.3) -- the spec's own D54 example -- leaves the old pipeline as pure red and
    // leaves an unpinned table as an orange.
    //
    // RenderLinear drives this through ProcessRow's 16-bit UNORM entry point, and Depth16.FromUnit
    // floors a negative FLOAT ARGUMENT to zero before Transform ever runs (clamps to [0, 65535]) --
    // so a negative camera-space ARGUMENT never reaches the camera-to-working matrix as negative.
    // Only the matrix itself can turn a non-negative camera pixel into a negative working-space
    // channel, and an IDENTITY matrix (which preserves sign) never can -- that is why this test uses
    // PlacementForwardMatrix rather than the identity: its composed matrix carries negative
    // off-diagonal entries, so a single positive camera channel lands with one working-space channel
    // positive and another negative.
    //
    // Two rows, because the pin sits on THREE independent lines (wr, wg, wb), and asserting only one
    // line's effect proves nothing about the other two -- a single row whose only negative channel is
    // wg cannot tell a correctly-pinned wr line from a silently-deleted one. Working-space values
    // measured directly, not derived: camera-space (0.5, -0.1, -0.3) -- which UNORM-clamps to
    // (0.5, 0, 0) before the matrix -- lands at working (0.336486, -0.136150, ~0), pinning wg.
    // Camera-space (0, 0.5, 0) lands at working (-0.063902, 0.377042, ~0), pinning wr instead. Blue
    // is not reached by either row and is not reachable through this fixture at all:
    // PlacementForwardMatrix's composed third row is approximately (0, 0, 0.606), so any
    // non-negative camera-space pixel produces a non-negative working-space blue through it. The pin
    // logic is textually identical for all three channels (Math.Max(0f, wr); Math.Max(0f, wg);
    // Math.Max(0f, wb)), so an omission specific to blue would still be a real defect -- this is a
    // gap in what THIS fixture can reach, not evidence the implementation treats blue differently.
    //
    // PlanWithIdentityHueSatMap, PlanWithIdentityLookTable and PlanWithNoTables are built from the
    // SAME camera and profile shape, with table presence as the ONLY difference, so this compares
    // two otherwise-identical pipelines rather than two unrelated ones.
    //
    // Both slots, because a profile may carry a LookTable and no HueSatMap -- the specification
    // permits it and DcpReader builds each table independently -- and a pin that ran only ahead of
    // the HueSatMap would leave such a profile's LookTable to meet the negative channel unpinned.
    // The HueSatMap rows cannot see that; only a LookTable-only plan can.
    [Theory]
    [InlineData(TableSlot.HueSatMap, 0.5f, -0.1f, -0.3f)] // pins the wg pin line
    [InlineData(TableSlot.HueSatMap, 0f, 0.5f, 0f)] // pins the wr pin line
    [InlineData(TableSlot.LookTable, 0.5f, -0.1f, -0.3f)]
    [InlineData(TableSlot.LookTable, 0f, 0.5f, 0f)]
    public void ANegativeChannel_RendersTheSameWithAndWithoutATable(
        TableSlot slot,
        float r,
        float g,
        float b
    )
    {
        var plan =
            slot == TableSlot.LookTable ? PlanWithIdentityLookTable() : PlanWithIdentityHueSatMap();
        float[] withTable = RenderLinear(plan, r, g, b);
        float[] without = RenderLinear(PlanWithNoTables(), r, g, b);
        for (int i = 0; i < 3; i++)
            Assert.Equal(without[i], withTable[i], 5);
    }

    public enum TableSlot
    {
        HueSatMap,
        LookTable,
    }

    // Spec D55.
    //
    // RenderLinear drives inputs through ProcessRow's 16-bit UNORM entry point, and
    // Depth16.FromUnit clamps a negative FLOAT ARGUMENT to zero (see RenderLinear's own comment), so
    // (-0.2, -0.4, -0.6) would reach ProcessRow as (0, 0, 0) -- byte-identical to the first row,
    // leaving D55's all-negative arm untested by either InlineData row. RenderLinearBeforeEncode
    // bypasses that entry point entirely (TransformBeforeEncodeForTests takes floats directly), so
    // the second row's negative channels genuinely reach the camera-to-working matrix as negative
    // numbers.
    //
    // The matrix actually applied is _cameraToWorking = ProPhotoToXyz^-1 * BradfordD50ToD65 *
    // ForwardMatrix1. PlacementForwardMatrix (0.5*I) is diagonal, but composing a diagonal matrix
    // between two FIXED, non-diagonal matrices does not keep the composition diagonal -- it scales a
    // fixed, non-diagonal matrix by 0.5. For THIS input, that fixed matrix happens to carry
    // (-0.2, -0.4, -0.6) to an all-negative output too, measured directly rather than assumed: working
    // (-0.068139, -0.253334, -0.363544) -- distinct from the first row's (0, 0, 0) and still
    // exercising D55's guard (max <= 0 skips the table) rather than D54's pin.
    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(-0.2f, -0.4f, -0.6f)]
    public void ANonPositivePixel_ProducesNoNaN(float r, float g, float b)
    {
        float[] rendered = RenderLinearBeforeEncode(PlanWithBothTables(), r, g, b);
        Assert.All(rendered, c => Assert.False(float.IsNaN(c)));
    }

    // An exact per-channel value is strictly stronger than a bare `> 1f` bound: it still proves D53's
    // headroom claim (1.35 > 1), and it ALSO discriminates a doubled Apply call and a channel
    // permutation at the Apply call site, neither of which `> 1f` alone can see.
    //
    // IdentityForwardMatrix makes cameraToWorking the identity, so the working-space pixel IS the
    // input (0.9, 0.6, 0.3). ValueScaleTable(10, 1.5) shifts hue by 10 degrees and scales V by 1.5.
    // Full derivation, confirmed against the real DcpColorTable.Apply via a diagnostic run: HSV(0.9,
    // 0.6, 0.3) has max=0.9 (r), min=0.3 (b), chroma=0.6, s=chroma/max=2/3; hue=((g-b)/chroma)*60 =
    // ((0.6-0.3)/0.6)*60 = 30 degrees. The table adds 10 degrees, giving h=40, sector=40/60=2/3,
    // floor=0, fraction=2/3, index=0; v scales to 0.9*1.5=1.35. HsvToRgb's index-0 case sets r=v,
    // g=t, b=p, where p=v*(1-s)=1.35*(1/3)=0.45 and t=v*(1-s*(1-fraction))=1.35*(7/9)=1.05. So
    // (r, g, b) = (1.35, 1.05, 0.45) exactly.
    //
    // Distinct per-channel values kill a g/b permutation at the Apply call site: a HUE-BLIND table
    // (hueShift=0) does NOT catch this, because RgbToHsv/HsvToRgb exactly undoes a channel
    // permutation when the sampled (hueShift, satScale, valScale) triple does not depend on hue.
    // Verified empirically with a temporary diagnostic (DcpColorTable.Apply called directly, once
    // normally and once with the g/b ref arguments swapped): at hueShift=0 the permuted result
    // differs from the correct one by a single float32 ULP (0.90000004 against 0.9), invisible to
    // any reasonable tolerance; at hueShift=10 the permuted G lands at 0.75 against the correct 1.05,
    // a clear divergence. The nonzero hueShift here is what breaks that symmetry.
    //
    // An EXACT value rather than `> 1f` kills a doubled Apply call too: applying this table twice
    // would compound both the shift (+20 deg total) and the scale (x2.25, not x1.5), landing nowhere
    // near 1.35/1.05/0.45.
    [Fact]
    public void TheHueSatMapsValueScale_LandsExactlyOnceOnEveryChannel()
    {
        float[] p = RenderLinearBeforeEncode(PlanWithHueSatMapValueScale(1.5f), 0.9f, 0.6f, 0.3f);
        Assert.Equal(1.35f, p[0], 4); // still > 1.0, so this keeps D53's headroom claim too
        Assert.Equal(1.05f, p[1], 4);
        Assert.Equal(0.45f, p[2], 4);
    }

    // The mirror of the test above for the LookTable slot instead of the HueSatMap slot -- same
    // table shape, same pixel, same expected values, since exposure is a no-op (EV=0) between the
    // camera matrix and the LookTable here. Discriminates the LookTable running AFTER
    // EncodeToDisplay instead of before it: that placement would leave RenderLinearBeforeEncode's
    // pre-encode value at the untouched camera-space input (0.9, 0.6, 0.3), not (1.35, 1.05, 0.45).
    [Fact]
    public void TheLookTablesValueScale_LandsExactlyOnceOnEveryChannel()
    {
        float[] p = RenderLinearBeforeEncode(PlanWithLookTableValueScale(1.5f), 0.9f, 0.6f, 0.3f);
        Assert.Equal(1.35f, p[0], 4);
        Assert.Equal(1.05f, p[1], 4);
        Assert.Equal(0.45f, p[2], 4);
    }

    // No other fixture in this file carries both a ProfileToneCurve and a LookTable at once, so
    // their RELATIVE order is untested by TheLookTable_RunsAfterExposure alone -- that test only
    // pins the look table against EXPOSURE, not against the tone curve inside EncodeToDisplay.
    // ValueScaleTable(10, 1.2) in the LookTable slot, with the file's real Adobe tone-curve fixture,
    // on a neutral pixel (hue/saturation are then irrelevant, since HsvToRgb short-circuits to
    // r=g=b=v for s<=0, so the look table's effect reduces to a clean scalar x1.2 and the arithmetic
    // below is exact rather than approximate).
    //
    // RenderLinear now decodes its result back to linear (see that helper's own comment), so for a
    // plan compiled against Matrix3.ProPhotoToXyz (PlanFor's 3-argument overload, identity
    // to/fromWorking) the returned value is exactly SampleCurve(lut, preEncodeValue) -- the curve's
    // own effect with nothing left to invert.
    [Fact]
    public void TheLookTable_RunsBeforeTheProfileToneCurve()
    {
        var lut = DcpToneCurve.BuildToneLut(ARealProfileToneCurve(), 8192);
        var profile = SyntheticProfile(IdentityForwardMatrix, null, ValueScaleTable(0f, 1.2f)) with
        {
            ToneCurve = ARealProfileToneCurve(),
        };
        var plan = PlanFor(UnityCamera(), profile, exposureEv: 0);

        float[] rendered = RenderLinear(plan, 0.5f, 0.5f, 0.5f);

        // CORRECT order: curve(look(x)) -- the look table's x1.2 runs first, then the curve.
        float expected = SampleCurve(lut, 0.5f * 1.2f);
        Assert.Equal(expected, rendered[0], 4);

        // REVERSAL BACKSTOP: look(curve(x)) -- the curve runs on the RAW pixel first, and the look
        // table's x1.2 scales the CURVED result afterward. A profile with a real, non-identity curve
        // (TheToneLut_IsNotTheIdentity pins that) makes these two orders diverge measurably; this
        // guards against a future edit that weakens the primary assertion's tolerance rather than
        // fixing the placement, mirroring AssertEncodedCurveOfDecoded's own backstop pattern below.
        float wrongOrder = SampleCurve(lut, 0.5f) * 1.2f;
        Assert.True(
            Math.Abs(rendered[0] - wrongOrder) > 1e-3f,
            $"rendered {rendered[0]:F6} is indistinguishable from look(curve(x)) = {wrongOrder:F6}, "
                + "the wrong order, so this probe cannot tell the two placements apart"
        );
    }

    // Spec Β§5.3 asks for a working-space pixel genuinely ABOVE 1.0 and a REAL exposure multiply (not
    // a no-op EV=0), so headroom actually has to survive a scalar rather than merely exist before one.
    // RenderLinearBeforeEncode bypasses the 16-bit UNORM entry point entirely (see RenderLinear's own
    // comment on Depth16.FromUnit), so a literal 1.2 reaches the camera matrix as 1.2, genuinely
    // above 1.0 -- IdentityForwardMatrix keeps the working-space pixel equal to the input, and (1.2,
    // 1.2, 1.2) is neutral (s=0), so hueShift is irrelevant (HsvToRgb short-circuits to r=g=b=v when
    // s<=0) and the math is exact: 1.2 x 1.5 (table) x 2 (EV+1) = 3.6 on every channel.
    [Fact]
    public void AValueScaleAboveOne_SurvivesARealExposureMultiply()
    {
        var plan = PlanWithHueSatMapValueScale(1.5f, exposureEv: 1);
        float[] rendered = RenderLinearBeforeEncode(plan, 1.2f, 1.2f, 1.2f);
        Assert.Equal(3.6f, rendered[0], 4);
        Assert.Equal(3.6f, rendered[1], 4);
        Assert.Equal(3.6f, rendered[2], 4);
    }

    // Spec Β§5.3's OTHER stated condition: when a profile carries a ProfileToneCurve, headroom above
    // 1.0 does not survive into the rendered pixel. Two overshoot levels that both clear 1.0 by
    // different amounts (0.5 x 3 = 1.5, and 0.9 x 3 = 2.7) render IDENTICALLY here, which is
    // consistent with that claim but does not, by itself, prove the PROFILE CURVE specifically is
    // what discards the difference -- measured directly: neither of two independent guards, tried
    // separately, breaks this test. Replacing SampleProfileLut's `Math.Clamp(v, 0f, 1f)` with plain
    // `v` still leaves this test green, because the `if (i >= ProfileToneCurveSamples) return
    // lut[ProfileToneCurveSamples];` bounds check two lines below is an independent second guard that
    // catches the same overshoot on its own. Removing the profile curve's application ENTIRELY
    // (EncodeToDisplay falling back to Encode(l) unconditionally) ALSO leaves this test green, because
    // the default tone-range LUT's own domain clamp (ApplyDisplayReferredStages, by way of
    // SampleToneLut's `Math.Clamp(v, 0f, 1f)` on luma) independently renormalises any luma above 1.0
    // down to the LUT's own value at 1.0, regardless of whether a profile curve ran first. So this
    // test pins that a value that far above 1.0 does not survive to the final render through THIS
    // pipeline as a whole -- it does not isolate which of the pipeline's several clamps is
    // responsible, and no single-guard mutation of the ones checked here makes it fail.
    [Fact]
    public void AProfileToneCurve_DiscardsHeadroomAboveOne()
    {
        var profile = SyntheticProfile(IdentityForwardMatrix, ValueScaleTable(0f, 3f), null) with
        {
            ToneCurve = ARealProfileToneCurve(),
        };
        var plan = PlanFor(UnityCamera(), profile, exposureEv: 0);

        float[] moderateOvershoot = RenderLinear(plan, 0.5f, 0.5f, 0.5f);
        float[] largeOvershoot = RenderLinear(plan, 0.9f, 0.9f, 0.9f);
        Assert.Equal(moderateOvershoot[0], largeOvershoot[0], 5);
    }

    // The tables are inert on a document that is not a profiled raw.
    [Fact]
    public void ARenderedDocument_NeverReachesTheTables()
    {
        var plan = RenderedDocumentPlan();
        Assert.Null(plan.HueSatMapForTests);
        Assert.Null(plan.LookTableForTests);
    }

    // A mutation that applies `_hueSatMap` unconditionally, ignoring its null check, throws
    // NullReferenceException in every OTHER test that renders a raw-camera plan with no HueSatMap --
    // but is invisible to ARenderedDocument_NeverReachesTheTables above, because a rendered document
    // (camera: null) takes Transform's ELSE branch entirely and never reaches the mutated line, which
    // lives inside the raw-camera `if` block. This test's plan is the SIBLING absence check that CAN
    // reach it: EmbeddedCameraColor is a raw camera source with no HueSatMap, so it enters the SAME
    // `if (_cameraGains is {} ...)` branch a profiled source does, and _hueSatMap stays null. The
    // null checks are kept -- they pin the constructor's own assignment, which is their real job --
    // and the render below (values measured directly via RenderLinearBeforeEncode, which bypasses the
    // 16-bit UNORM entry point so the pre-encode value is exact rather than quantised) is what makes
    // THIS test able to fail on that mutation rather than only the other, unrelated tests it also
    // breaks.
    [Fact]
    public void TheEmbeddedMatrixSource_NeverReachesTheTables()
    {
        var plan = EmbeddedCameraPlan();
        Assert.Null(plan.HueSatMapForTests);
        Assert.Null(plan.LookTableForTests);

        // Measured, not hand-derived: UnityCamera's RgbCam is the identity, so the embedded matrix
        // reduces to ProPhotoToXyz^-1 * SRgbToXyz, a fixed matrix wholly independent of the profile
        // tables -- these are its numbers for (0.5, 0.3, 0.1), to four decimal places.
        float[] rendered = RenderLinearBeforeEncode(plan, 0.5f, 0.3f, 0.1f);
        Assert.Equal(0.3778f, rendered[0], 4);
        Assert.Equal(0.3140f, rendered[1], 4);
        Assert.Equal(0.1303f, rendered[2], 4);
    }

    // The two absence tests above never establish that a profiled raw plan carries the tables AT
    // ALL, or pin WHICH table landed in which field -- a constructor that assigns two nullable
    // tables side by side can have them crossed by a copy-paste or a refactor, and neither absence
    // check above would notice. BothTablesProfile is single-illuminant (ColorMatrix2 null), so
    // DcpProfile.HueSatMapAt returns HueSatMap1 BY REFERENCE at every temperature (its own doc
    // comment), which is what lets this assert Assert.Same for the hue/sat map too, not only for the
    // look table.
    [Fact]
    public void AProfiledRawPlan_CarriesBothTablesFromItsOwnProfile()
    {
        var profile = BothTablesProfile;
        var plan = PlanWithBothTables();

        Assert.NotNull(plan.HueSatMapForTests);
        Assert.Same(profile.HueSatMap1, plan.HueSatMapForTests);
        // Reference identity, not shape: the LookTable is handed over as-is, so a constructor that
        // crossed the two fields would still produce two non-null tables of plausible dimensions.
        Assert.Same(profile.LookTable, plan.LookTableForTests);
        Assert.NotSame(profile.LookTable, plan.HueSatMapForTests);
    }

    // Nothing before this test observed WHICH temperature the HueSatMap blend runs at -- every
    // fixture in this file up to here is single-illuminant (ColorMatrix2: null), so
    // DcpProfile.HueSatMapAt ignores its argument entirely and returns HueSatMap1 unchanged whatever
    // temperature is passed. Spec Β§5.7 lists "blend at the wrong temperature" as a mandatory
    // mutation; a hard-coded 5000 K in place of _cameraNeutral!.Value.TemperatureK passed the WHOLE
    // 1899-test engine suite before this test existed.
    //
    // DualIlluminantProfileWithDifferingHueSatMaps carries two genuinely different tables. Custom
    // white balance mode resolves CameraNeutral to EXACTLY the requested temperature with no
    // fixed-point iteration (kelvin = p.WhiteBalance.ResolvedTemperatureK, read directly) -- unlike
    // As-Shot, which would need RawColorMath.ReadingFor to converge and would make the resolved
    // temperature something to measure rather than something chosen. 3000 K is deliberately far from
    // both the mutation's 5000 K and the two illuminants (2850 K / 6500 K). WeightAt blends linearly
    // in reciprocal temperature, weight = (1/t - 1/6500) / (1/2850 - 1/6500): at t=3000 K that is
    // (0.00033333 - 0.00015385) / (0.00035088 - 0.00015385) β‰ˆ 0.911, against β‰ˆ0.234 at the
    // mutation's 5000 K -- different enough that the two blended tables are materially distinct, not
    // merely technically unequal.
    [Fact]
    public void TheHueSatMap_IsBlendedAtThePlansOwnResolvedTemperature()
    {
        var profile = DualIlluminantProfileWithDifferingHueSatMaps();
        var plan = CompiledDevelopPlan.Compile(
            ParametersAt(3000),
            PixelDepth.Unorm16,
            Matrix3.SRgbToXyz,
            camera: new ProfileCameraColor(UnityCamera(), profile, "h")
        );
        double k = plan.CameraNeutral!.Value.TemperatureK;
        Assert.Equal(3000.0, k); // Custom mode: the resolved neutral IS the parameter, no iteration.

        Assert.Equal(profile.HueSatMapAt(k)!.Entries, plan.HueSatMapForTests!.Entries);
        // The arm that makes this test able to fail: a hard-coded constant must NOT reproduce the
        // resolved-temperature table. Verified to actually fail when the implementation is mutated to
        // resolve the blend at a hard-coded 5000 K instead of the plan's own resolved temperature --
        // that mutation makes plan.HueSatMapForTests equal profile.HueSatMapAt(5000.0) exactly, so
        // this line's Assert.NotEqual compares two equal arrays and fails.
        Assert.NotEqual(profile.HueSatMapAt(5000.0)!.Entries, plan.HueSatMapForTests!.Entries);
    }

    // ---- The stripped-profile byte-identity gate ---------------------------------------------------

    // Spec section 5.4. "The EMBEDDED render is byte-identical" is vacuous: the embedded source
    // carries no tables at all, so no table bug can reach it. This is the gate that can actually
    // fail -- a profile identical to the shipped one except that its five table tags are gone, parsed
    // from the COMMITTED stripped file rather than re-stripped at test time, must render exactly as a
    // profile with the same matrices and illuminants but its tables nulled IN MEMORY. If stripping
    // perturbed a matrix, an illuminant, a value offset or the (absent) tone curve, or if a table bug
    // (an unconditional HSV round trip, a moved Math.Max, a table applied where none is present) moved
    // either side's render, these two diverge.
    [Fact]
    public void TheStrippedProfile_DiffersFromTheShippedOneOnlyInItsTables()
    {
        var full = SonyProfile;
        var stripped = DcpReader.Read(DcpTestCorpus.NoTablesProfileBytes());

        Assert.Null(stripped.HueSatMap1);
        Assert.Null(stripped.HueSatMap2);
        Assert.Null(stripped.LookTable);

        var reference = full with { HueSatMap1 = null, HueSatMap2 = null, LookTable = null };

        float[] a = RenderLinear(PlanForProfile(stripped), 0.6f, 0.35f, 0.2f);
        float[] b = RenderLinear(PlanForProfile(reference), 0.6f, 0.35f, 0.2f);

        for (int i = 0; i < 3; i++)
            Assert.Equal(b[i], a[i], 6);
    }

    // The negative-channel companion to the gate above. Measured, not assumed: with UnityCamera
    // (AsShotGains = (1,1,1)) this profile's composed cameraToWorking columns at its own resolved
    // AsShot temperature are ALL strictly positive -- camera-space (1,0,0), (0,1,0) and (0,0,1) land at
    // working (0.604866, 0.083530, 0.134632), (0.315683, 0.911636, 0.001333) and (0.079699, 0.004733,
    // 0.863901) respectively. Checked across the whole illuminant blend, not only at the resolved
    // temperature: recomputing the composed matrix at blend weights 0, 0.25, 0.5, 0.75 and 1 (the full
    // span WeightAt can produce) leaves all nine entries strictly positive at every weight, the smallest
    // 0.000396 -- so a negative working channel is unreachable through this profile's matrices at ANY
    // temperature it can resolve to, not merely at As-Shot. Unlike the synthetic
    // PlacementForwardMatrix the placement tests above use, no NON-NEGATIVE camera-space pixel can reach the table with a negative
    // channel through this real profile: a non-negative combination of three non-negative columns is
    // never negative. RenderLinear's 16-bit UNORM entry point cannot supply a negative channel either
    // way (Depth16.FromUnit clamps a negative float argument to zero before Transform runs), so this
    // row uses RenderLinearBeforeEncode instead, which bypasses that entry point (see its own comment)
    // and lets a literal negative camera-space green reach the matrix as negative. Measured: camera
    // (0.5, -0.5, 0) lands at working (0.144591, -0.414053, 0.066649) -- one negative channel with
    // max > 0, exercising D54's pin rather than D55's all-negative guard.
    [Fact]
    public void TheStrippedProfile_MatchesTheReference_WithAGenuinelyNegativeWorkingChannel()
    {
        var full = SonyProfile;
        var stripped = DcpReader.Read(DcpTestCorpus.NoTablesProfileBytes());
        var reference = full with { HueSatMap1 = null, HueSatMap2 = null, LookTable = null };

        float[] a = RenderLinearBeforeEncode(PlanForProfile(stripped), 0.5f, -0.5f, 0f);
        float[] b = RenderLinearBeforeEncode(PlanForProfile(reference), 0.5f, -0.5f, 0f);

        for (int i = 0; i < 3; i++)
            Assert.Equal(b[i], a[i], 6);
    }

    // The presence control: without it the two tests above would pass on a build that applies no
    // table at all, which is precisely the regression they exist to exclude.
    [Fact]
    public void TheUnstrippedProfile_RendersDifferentlyFromTheStrippedOne()
    {
        var full = SonyProfile;
        var stripped = DcpReader.Read(DcpTestCorpus.NoTablesProfileBytes());

        float[] a = RenderLinear(PlanForProfile(full), 0.6f, 0.35f, 0.2f);
        float[] b = RenderLinear(PlanForProfile(stripped), 0.6f, 0.35f, 0.2f);

        Assert.True(
            Math.Abs(a[0] - b[0]) + Math.Abs(a[1] - b[1]) + Math.Abs(a[2] - b[2]) > 1e-3f,
            "the tables must actually change the picture, or the byte-identity gate above is vacuous"
        );
    }

    // Spec sections 3.7 and 5.3. Measured, not assumed: with UnityCamera, a near-neutral camera pixel
    // (0.5005, 0.5, 0.4995) -- never an exact grey -- lands at working (0.500386, 0.499989, 0.499569),
    // HSV saturation S = 0.001634. That fails the `s == 0f && ZeroSaturationIsIdentity` fast-path check
    // in DcpColorTable.Apply (S is nonzero, the same order of magnitude as spec 3.7's own ~3.8e-4 figure
    // and just as decisively away from zero), so this pixel genuinely goes THROUGH the general
    // trilinear-sampling branch of Apply rather than round the zero-saturation shortcut -- which is the
    // trap spec section 3.7 exists to name. Fed an exact grey (S == 0 exactly) this would test the
    // shortcut instead and prove nothing about the table.
    //
    // A "less than one 16-bit LSB" bound is FALSE against this correct, unmutated code -- measured
    // directly, not merely reasoned about. The rendered channels move by (0.00016230, 0.00013897,
    // 0.00011572), 7.6x-10.6x one 16-bit LSB (1/65535 = 0.00001526). This is not a fixture artefact:
    // re-measured with a genuine camera (SonyCameraWithRecordedBalance, As-Shot, a near-neutral CAMERA
    // reading scaled by 1/gains so the working-space pixel is still near (0.5,0.5,0.5)) the movement is
    // the same order of magnitude, (0.00023186, 0.00020862, 0.00020835). And it holds even in the exact
    // scenario spec section 3.7 describes -- a unit camera neutral through ForwardMatrix1 ALONE (no
    // gains, no illuminant blend, S = 0.00038102) -- where HueSatMap1 alone moves the pixel by
    // (0.00011289, 0.00012058, 0.00011057), 7.4x-7.9x one LSB, not "well under" it. The bound this test
    // actually asserts, 5e-4, carries a real margin over every measurement above: 2.16x the largest
    // (0.00023186, the SonyCameraWithRecordedBalance figure) and 3.08x this fixture's own largest
    // (0.00016230).
    //
    // WHAT THIS TEST DOES NOT ESTABLISH. This bounds movement from ABOVE only -- it cannot tell a
    // correct table from a wrong one that happens to move a near-neutral pixel by some other amount
    // under 5e-4, and none of the four tests in this section can see a near-neutral correctness defect:
    // the two byte-identity comparisons are symmetric (a shared bug moves both arms alike and the
    // difference stays zero), the presence control only needs a 1e-3 difference to survive, and this
    // test only bounds magnitude. Confirmed by mutation testing, not merely reasoned about: mutating
    // the fast path to reproduce spec 3.7's original (superseded, since-corrected) claim left all four
    // of these tests, and the other 48 in this class, green. Near-neutral correctness is established by
    // the independent Chapter 6 oracle gate, not by any test in this file.
    [Fact]
    public void ANearNeutralPixel_MovesByALimitedAmount()
    {
        var full = SonyProfile;
        var stripped = DcpReader.Read(DcpTestCorpus.NoTablesProfileBytes());

        float[] rendered = RenderLinear(PlanForProfile(full), 0.5005f, 0.5f, 0.4995f);
        float[] reference = RenderLinear(PlanForProfile(stripped), 0.5005f, 0.5f, 0.4995f);

        for (int i = 0; i < 3; i++)
            Assert.True(
                Math.Abs(rendered[i] - reference[i]) < 5e-4f,
                $"channel {i} moved {Math.Abs(rendered[i] - reference[i])}, over the measured-and-"
                    + "margined bound -- a near-neutral pixel should move by a small amount, not swing"
            );
    }

    // ---- Fixtures for the tests above -------------------------------------------------------------

    /// <summary>Unity as-shot gains (CamMul green-normalised to (1,1,1)), so every fixture below
    /// isolates the PROFILE's own matrix and tables rather than mixing in a camera gain. RgbCam and
    /// PreMul are only exercised by <see cref="EmbeddedCameraPlan"/>; both are identity-shaped so
    /// that path is inert too.</summary>
    private static RawCameraColor UnityCamera() =>
        new(
            [1f, 1f, 1f, 1f],
            [1f, 1f, 1f, 1f],
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f],
            "Test",
            "Synthetic"
        );

    /// <summary>ForwardMatrix1 scaled to one half of the identity. The tables see the pixel AFTER
    /// cameraToWorking.Apply, so this matrix is deliberately non-trivial rather than the identity --
    /// the working-space value has to be MEASURED rather than assumed. Measured directly: camera-space
    /// (0.4, 0.1, 0.05) lands at working (0.25513044, -0.03299803, 0.030295312). The one-half scale
    /// is what keeps the doubled/exposed magnitudes clear of the display pipeline's [0,1] clamp:
    /// RenderLinear runs the FULL pipeline, unlike RenderLinearBeforeEncode, and an unscaled identity
    /// pushes the exposed case's pre-encode value past 1.0, where the clamp erases the exact
    /// difference these two tests exist to detect.
    /// </summary>
    private static readonly float[] PlacementForwardMatrix =
    [
        0.5f,
        0f,
        0f,
        0f,
        0.5f,
        0f,
        0f,
        0f,
        0.5f,
    ];

    /// <summary>ForwardMatrix1 set to ProPhotoToXyzD50's own nine values (Matrix3.cs). Composed with
    /// the Bradford adaptation CameraToXyzAt applies, this reproduces Matrix3.ProPhotoToXyz exactly,
    /// so cameraToWorking collapses to the identity and a camera-space pixel reaches the table
    /// UNCHANGED. Safe ONLY for a helper reached through <see
    /// cref="CompiledDevelopPlan.TransformBeforeEncodeForTests"/> (bypassing the 16-bit UNORM entry
    /// point ProcessRow uses): identity preserves sign, so it can never turn a non-negative
    /// camera-space input into a negative working-space channel, and every float RenderLinear can
    /// pass in is non-negative by construction (Depth16.FromUnit clamps). Used by
    /// PlanWithHueSatMapValueScale (D53) for exactly that reason -- a clean neutral pixel with no
    /// matrix mixing to reason about. NOT used for D54/D55: see
    /// ANegativeChannel_RendersTheSameWithAndWithoutATable's comment for what that one needs instead.
    /// </summary>
    private static readonly float[] IdentityForwardMatrix =
    [
        0.7976749f,
        0.1351917f,
        0.0313534f,
        0.2880402f,
        0.7118741f,
        0.0000857f,
        0.0000000f,
        0.0000000f,
        0.8252100f,
    ];

    /// <summary>A single-illuminant synthetic profile (ColorMatrix2 null, so IsDualIlluminant is
    /// false): HueSatMapAt and ForwardMatrixAt then ignore the temperature they are asked for and
    /// return HueSatMap1/ForwardMatrix1 unchanged, which is what makes every fixture below
    /// deterministic without reasoning about illuminant blending. ColorMatrix1 is never read for
    /// anything this file checks -- CameraToXyzAt takes the ForwardMatrix1 branch unconditionally --
    /// so it is a placeholder invertible matrix, present only because RawColorMath.ReadingFor needs
    /// SOME finite matrix to resolve an As-Shot temperature against.</summary>
    private static DcpProfile SyntheticProfile(
        float[] forwardMatrix1,
        DcpColorTable? hueSatMap,
        DcpColorTable? lookTable
    ) =>
        new(
            ProfileName: "Synthetic",
            UniqueCameraModel: "Test Synthetic",
            Illuminant1: 21,
            Illuminant2: 17,
            ColorMatrix1: [1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            ColorMatrix2: null,
            ForwardMatrix1: forwardMatrix1,
            ForwardMatrix2: null,
            ToneCurve: ImmutableArray<PointD>.Empty,
            HueSatMap1: hueSatMap,
            HueSatMap2: null,
            LookTable: lookTable
        );

    /// <summary>
    /// Shared by <see cref="PlanWithHueSatMapOnly"/> and <see cref="PlanWithLookTableOnly"/>: 1 hue
    /// division x 2 saturation divisions x 4 value divisions, hue shift and value scale varying
    /// monotonically along the value axis at full saturation. The s=0 entries stay the identity (so
    /// this table's ZeroSaturationIsIdentity happens to be true), though nothing here depends on
    /// that -- the pixels these two tests render are fully saturated and never sample the s=0 column.
    /// Using the SAME table shape for both placement tests is deliberate; see the comments on
    /// TheHueSatMap_RunsBeforeExposure and TheLookTable_RunsAfterExposure above.
    /// </summary>
    private static DcpColorTable PlacementTable() =>
        new(
            1,
            2,
            4,
            DcpTableEncoding.Linear,
            [
                0f,
                1f,
                1f,
                0f,
                1f,
                1.00f, // value slice 0: s=0 identity, s=1 (0 deg, x1.00)
                0f,
                1f,
                1f,
                5f,
                1f,
                1.10f, // value slice 1: s=0 identity, s=1 (5 deg, x1.10)
                0f,
                1f,
                1f,
                10f,
                1f,
                1.20f, // value slice 2: s=0 identity, s=1 (10 deg, x1.20)
                0f,
                1f,
                1f,
                15f,
                1f,
                1.30f, // value slice 3: s=0 identity, s=1 (15 deg, x1.30)
            ]
        );

    /// <summary>The brief's own identity table: one hue division, two saturation divisions each
    /// carrying hueShift 0 / satScale 1 / valScale 1, one value division -- a true no-op multiplier,
    /// unlike PlacementTable, whose entire job is to NOT be one. One shape serves either slot, as
    /// DcpColorTable itself does.</summary>
    private static DcpColorTable IdentityTable() =>
        new(1, 2, 1, DcpTableEncoding.Linear, [0f, 1f, 1f, 0f, 1f, 1f]);

    /// <summary>Cached rather than a method: AProfiledRawPlan_CarriesBothTablesFromItsOwnProfile needs
    /// the SAME DcpProfile instance the plan was compiled from, to assert reference identity rather
    /// than merely equal shape -- calling SyntheticProfile twice would build two distinct
    /// DcpColorTable instances with equal but non-identical entries. PlacementForwardMatrix rather
    /// than IdentityForwardMatrix for the same reason PlanWithIdentityHueSatMap below uses it: this
    /// feeds ANonPositivePixel_ProducesNoNaN too, and PlacementForwardMatrix's diagonal (sign-
    /// preserving) shape is what makes that Theory's second InlineData row reach the table as a
    /// genuinely negative pixel rather than a permuted-but-still-signed one.</summary>
    private static readonly DcpProfile BothTablesProfile = SyntheticProfile(
        PlacementForwardMatrix,
        IdentityTable(),
        PlacementTable()
    );

    /// <summary>
    /// Genuinely dual-illuminant, unlike every other profile in this file. Illuminant1=17
    /// (Standard A) and Illuminant2=21 (D65) resolve to 2850 K and 6500 K
    /// (DcpIlluminant, Adobe's own rounded figures) and ColorMatrix2 is non-null, so
    /// DcpProfile.IsDualIlluminant is true and HueSatMapAt actually blends rather than short-
    /// circuiting to HueSatMap1. HueSatMap1's hue shift is 10 degrees, HueSatMap2's is 20 -- entries
    /// that DIFFER, which is what makes a wrong blend weight produce a DIFFERENT table rather than an
    /// accidentally-identical one.
    ///
    /// <para>ColorMatrix1 and ColorMatrix2 are set to the SAME identity matrix (not
    /// DcpTestFixtures.MinimalMatrix(), which is singular -- its three rows are an exact arithmetic
    /// progression, det = 0 -- and would invert to Infinity/NaN inside
    /// ProfileCameraColor.CameraToXyzAt's no-forward-matrix branch). Using identical values for both
    /// keeps ColorMatrixAt numerically temperature-INVARIANT despite genuinely interpolating (weight
    /// * x + (1 - weight) * x == x for any weight), which is irrelevant here anyway since this test
    /// never renders, only inspects HueSatMapForTests and CameraNeutral -- but it keeps the fixture
    /// safe to reuse if a future test does render through it. ForwardMatrix1/2 are the identity too,
    /// so CameraToXyzAt takes the branch that never inverts anything.</para>
    /// </summary>
    private static DcpProfile DualIlluminantProfileWithDifferingHueSatMaps() =>
        new(
            ProfileName: "Dual-Illuminant Blend Test Profile",
            UniqueCameraModel: "Test Synthetic",
            Illuminant1: 17,
            Illuminant2: 21,
            ColorMatrix1: [1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            ColorMatrix2: [1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            ForwardMatrix1: [1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            ForwardMatrix2: [1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            ToneCurve: ImmutableArray<PointD>.Empty,
            HueSatMap1: new DcpColorTable(
                1,
                2,
                1,
                DcpTableEncoding.Linear,
                [0f, 1f, 1f, 10f, 1f, 1f]
            ),
            HueSatMap2: new DcpColorTable(
                1,
                2,
                1,
                DcpTableEncoding.Linear,
                [0f, 1f, 1f, 20f, 1f, 1f]
            )
        );

    /// <summary>Overload of <see cref="PlanFor(RawCameraColor, DcpProfile)"/> above that also sets
    /// exposure. Compiled against <c>Matrix3.ProPhotoToXyz</c> as the DOCUMENT space rather than the
    /// other overload's sRGB: with sRGB, stage 7's <c>_fromWorking</c> carries every rendered pixel
    /// from ProPhoto primaries back through sRGB's narrower gamut, which is an independent,
    /// LINEAR-but-then-CLAMPED source of distortion that has nothing to do with table placement or
    /// the D54 pin and would contaminate every test below that renders through <see
    /// cref="RenderLinear"/>. Two separate failure modes come from it: the two placement tests can
    /// fail against genuinely CORRECT code (a linear matrix preserves an exact scalar difference
    /// between two renders, but a clamp immediately downstream of it does not, so a value pushed
    /// above 1.0 by the gamut matrix loses the exact doubling relationship the placement tests check
    /// for reasons that have nothing to do with table placement), and
    /// <see cref="ANegativeChannel_RendersTheSameWithAndWithoutATable"/>'s with/without comparison can
    /// go silently blind to a deleted D54 pin, because the gamut matrix pushes BOTH sides' red
    /// channel above 1.0 and the final clamp collapses them to the identical (1,0,0), erasing a real
    /// difference between the two sides before the assertion ever sees it. With ProPhotoToXyz as the
    /// document space, <c>_toWorking</c>/<c>_fromWorking</c>
    /// collapse to the identity (up to float rounding), removing the clamp risk along with the
    /// matrix, so every test using this overload reasons about the pre-encode value directly.
    /// </summary>
    private static CompiledDevelopPlan PlanFor(
        RawCameraColor camera,
        DcpProfile profile,
        double exposureEv
    ) =>
        CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = exposureEv },
            },
            PixelDepth.Unorm16,
            Matrix3.ProPhotoToXyz,
            camera: new ProfileCameraColor(camera, profile, "h")
        );

    private static CompiledDevelopPlan PlanWithHueSatMapOnly(double exposureEv) =>
        PlanFor(
            UnityCamera(),
            SyntheticProfile(PlacementForwardMatrix, PlacementTable(), null),
            exposureEv
        );

    private static CompiledDevelopPlan PlanWithLookTableOnly(double exposureEv) =>
        PlanFor(
            UnityCamera(),
            SyntheticProfile(PlacementForwardMatrix, null, PlacementTable()),
            exposureEv
        );

    private static CompiledDevelopPlan PlanWithIdentityHueSatMap() =>
        PlanFor(
            UnityCamera(),
            SyntheticProfile(PlacementForwardMatrix, IdentityTable(), null),
            exposureEv: 0
        );

    private static CompiledDevelopPlan PlanWithIdentityLookTable() =>
        PlanFor(
            UnityCamera(),
            SyntheticProfile(PlacementForwardMatrix, null, IdentityTable()),
            exposureEv: 0
        );

    private static CompiledDevelopPlan PlanWithNoTables() =>
        PlanFor(UnityCamera(), SyntheticProfile(PlacementForwardMatrix, null, null), exposureEv: 0);

    private static CompiledDevelopPlan PlanWithBothTables() =>
        PlanFor(UnityCamera(), BothTablesProfile, exposureEv: 0);

    /// <summary>Single-entry table (every division is 1, so hue/saturation/value all collapse to the
    /// one entry) carrying a NONZERO hue shift, which is load-bearing: a hueShift of 0 makes the
    /// table hue-BLIND, and HsvMath's round trip then exactly UNDOES a channel permutation at the
    /// Apply call site (verified empirically -- a diagnostic run showed hueShift=0 leaves a g/b swap
    /// invisible to float32 precision, while hueShift=10 makes the G channel diverge from 1.05 to
    /// 0.75 for the fixture below). The permutation "self-corrects" because RgbToHsv/HsvToRgb are
    /// exact inverses per channel-label, and a hue-independent (satScale, valScale) pair commutes
    /// with that relabelling -- only a hue-dependent term breaks the symmetry.</summary>
    private static DcpColorTable ValueScaleTable(float hueShift, float valueScale) =>
        new(1, 1, 1, DcpTableEncoding.Linear, [hueShift, 1f, valueScale]);

    private static CompiledDevelopPlan PlanWithHueSatMapValueScale(float valueScale) =>
        PlanWithHueSatMapValueScale(valueScale, exposureEv: 0);

    private static CompiledDevelopPlan PlanWithHueSatMapValueScale(
        float valueScale,
        double exposureEv
    ) =>
        PlanFor(
            UnityCamera(),
            SyntheticProfile(IdentityForwardMatrix, ValueScaleTable(10f, valueScale), null),
            exposureEv
        );

    /// <summary>Mirror of <see cref="PlanWithHueSatMapValueScale(float)"/> with the SAME table shape
    /// in the LookTable slot instead, so <see
    /// cref="TheLookTablesValueScale_LandsExactlyOnceOnEveryChannel"/> can pin the same three
    /// exact values through the opposite table -- discriminating the look table moved to after
    /// EncodeToDisplay, since that placement would leave the PRE-ENCODE value at the raw camera-space
    /// input, untouched by any table.</summary>
    private static CompiledDevelopPlan PlanWithLookTableValueScale(float valueScale) =>
        PlanFor(
            UnityCamera(),
            SyntheticProfile(IdentityForwardMatrix, null, ValueScaleTable(10f, valueScale)),
            exposureEv: 0
        );

    private static CompiledDevelopPlan RenderedDocumentPlan() =>
        Compile(DevelopParameters.Defaults, PixelDepth.Unorm16);

    private static CompiledDevelopPlan EmbeddedCameraPlan() =>
        Compile(DevelopParameters.Defaults, PixelDepth.Unorm16, UnityCamera());

    /// <summary>One pixel through the plan's PUBLIC entry point at 16 bits -- the FULL pipeline,
    /// through the display-referred clamp and back -- with the display-encoded result DECODED back
    /// to linear before returning it, which is what makes this "Linear" rather than merely
    /// TransformOne's shape as an array.
    ///
    /// <para>This decode is load-bearing, not decorative: stage 4's EncodeToDisplay applies the sRGB
    /// transfer, which is NOT linear (Encode(2x) != 2*Encode(x) except within a hair of black), so
    /// comparing TransformOne's raw, still-encoded output can never satisfy an exact-doubling
    /// assertion regardless of table placement -- against correct code, doubling exposure would still
    /// fail an assertion built on the raw encoded output, by exactly the gap between Encode(2x) and
    /// 2*Encode(x). Stage 7's Decode-then-matrix-then-Encode is linear-matrix-then-nonlinear-encode,
    /// and PlanFor's use of Matrix3.ProPhotoToXyz as the document space (see that overload's comment)
    /// collapses the matrix to the identity and keeps every measured value clear of the final
    /// Clamp(...,0,1), so decoding here recovers the pre-encode linear value the two placement tests'
    /// comments are actually reasoning about, up to 16-bit quantisation and one table round trip --
    /// both far under the 3-decimal-place tolerance those tests use.</para>
    ///
    /// <para>Matches TransformOne's channel order (R,G,B) but as an array, since the placement tests
    /// index into the result and ANonPositivePixel_ProducesNoNaN needs an IEnumerable.</para>
    /// </summary>
    private static float[] RenderLinear(CompiledDevelopPlan plan, float r, float g, float b)
    {
        var (or, og, ob) = TransformOne(plan, r, g, b);
        return [SrgbTransfer.Decode(or), SrgbTransfer.Decode(og), SrgbTransfer.Decode(ob)];
    }

    /// <summary>The seam onto the working-space value immediately before EncodeToDisplay, via
    /// <see cref="CompiledDevelopPlan.TransformBeforeEncodeForTests"/> -- needed because D53's
    /// headroom claim is about a value the display-referred clamp would otherwise erase before a
    /// full-pipeline render (<see cref="RenderLinear"/>) could ever see it.</summary>
    private static float[] RenderLinearBeforeEncode(
        CompiledDevelopPlan plan,
        float r,
        float g,
        float b
    )
    {
        var (pr, pg, pb) = plan.TransformBeforeEncodeForTests(r, g, b);
        return [pr, pg, pb];
    }
}
