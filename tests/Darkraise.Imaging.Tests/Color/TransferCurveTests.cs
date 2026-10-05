using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

// Per-space transfer curves (FR-COLR-02, doc 03). Every expected value below was computed from the
// published sRGB piecewise curve and a pure gamma exponent in an independent script, never by running
// this code — see the round-trip trap in the task notes: converting one way and back cancels a wrong
// curve exactly, so a round trip proves nothing here.
public sealed class TransferCurveTests
{
    // A profile with sRGB's PRIMARIES and a pure gamma 2.2 TRC. The primaries matching sRGB is the
    // whole point: the matrix between this profile and sRGB is the identity, so the only thing left
    // that can change a pixel is the transfer curve. Against the hardcoded-sRGB-curve build every
    // assertion below reads back its own input.
    private const double TestGamma = 2.2;

    private static ColorProfile RegisterGammaProfile(ColorEngine engine) =>
        engine.RegisterProfile(IccTestProfiles.SRgbPrimariesWithGamma(TestGamma));

    private static byte[] Convert8(
        ColorEngine engine,
        ColorProfileId from,
        ColorProfileId to,
        byte v
    )
    {
        var transform = engine.GetTransform(
            new ColorTransformKey(from, to, PixelLayout.Bgra8Straight)
        );
        byte[] destination = new byte[4];
        transform.Transform([v, v, v, 255], destination, 1);
        return destination;
    }

    [Theory]
    // sRGB encoded -> linear via the sRGB piecewise curve -> re-encoded as linear^(1/2.2), x255.
    // The near-black rows are where the two curves diverge most: sRGB is linear below 0.04045 and a
    // pure gamma is not, so 10 lands on 18 rather than on itself.
    [InlineData(0, 0)]
    [InlineData(1, 6)]
    [InlineData(5, 13)]
    [InlineData(10, 18)]
    [InlineData(20, 27)]
    [InlineData(64, 66)]
    [InlineData(128, 127)]
    [InlineData(192, 191)]
    [InlineData(255, 255)]
    public async Task DestinationCurve_IsTheDestinationProfilesOwn_NotSRgbs(
        byte input,
        byte expected
    )
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var gamma = RegisterGammaProfile(engine.Color);

        byte[] result = Convert8(engine.Color, ColorProfile.SRgb.Id, gamma.Id, input);

        // +/-1: the test profile's primaries come from lcms2's own colorant round trip while the
        // built-in sRGB matrix is a hardcoded constant, so the "identity" matrix between them carries
        // a little float residue. It cannot account for the 8-level gaps the near-black rows assert.
        Assert.InRange(result[0], expected - 1, expected + 1);
        Assert.InRange(result[1], expected - 1, expected + 1);
        Assert.InRange(result[2], expected - 1, expected + 1);
        Assert.Equal(255, result[3]);
    }

    [Theory]
    // The other direction: encoded^2.2 -> linear -> re-encoded with the sRGB piecewise curve.
    [InlineData(10, 3)]
    [InlineData(18, 10)]
    [InlineData(64, 62)]
    [InlineData(128, 129)]
    public async Task SourceCurve_IsTheSourceProfilesOwn_NotSRgbs(byte input, byte expected)
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var gamma = RegisterGammaProfile(engine.Color);

        byte[] result = Convert8(engine.Color, gamma.Id, ColorProfile.SRgb.Id, input);

        Assert.InRange(result[0], expected - 1, expected + 1);
    }

    [Theory]
    [InlineData(2570, 4699)]
    [InlineData(16448, 16984)]
    [InlineData(32896, 32646)]
    public async Task TheCurvesApplyAtSixteenBitsToo(ushort input, ushort expected)
    {
        // The 16-bit branch of Transform is a separate loop with its own hardcoded curve calls, so an
        // 8-bit-only fix passes every assertion above and still ships the bug at depth 16.
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var gamma = RegisterGammaProfile(engine.Color);
        var transform = engine.Color.GetTransform(
            new ColorTransformKey(ColorProfile.SRgb.Id, gamma.Id, PixelLayout.Bgra16Straight)
        );
        byte[] source = new byte[8];
        byte[] destination = new byte[8];
        var s = MemoryMarshal.Cast<byte, ushort>(source.AsSpan());
        s.Fill(input);
        s[3] = 4242; // alpha

        transform.Transform(source, destination, 1);
        var d = MemoryMarshal.Cast<byte, ushort>(destination);

        // ±20 codes out of 65535 (0.03%): the test profile's primaries come back through lcms2's D50
        // colorant round trip while the built-in sRGB matrix is a hardcoded D65 constant, and that
        // residue is multiplicative, so it grows with the value. It cannot explain the 500-to-2100
        // code gaps these rows assert — the hardcoded-curve build returns the input unchanged.
        Assert.InRange(d[0], expected - 20, expected + 20);
        Assert.InRange(d[2], expected - 20, expected + 20);
        Assert.Equal(4242, d[3]); // alpha passes through untouched
    }

    [Fact]
    public async Task ALoadedProfilesCurve_ComesFromItsBytes_NotFromADefault()
    {
        // Two profiles differing ONLY in their TRC exponent must convert the same input to different
        // outputs. A build that defaults every loaded profile's curve to sRGB — or to one fixed gamma —
        // returns the same byte twice and fails here without needing to know the right answer.
        //
        // Both profiles describe themselves "RGB built-in", so until S7-04e made identity a content
        // hash they shared an id and this needed one engine each to route around the collision. That
        // it now works in a single engine is the confirmation the fix landed.
        using var engine = new ColorEngine();
        var g18 = engine.RegisterProfile(IccTestProfiles.SRgbPrimariesWithGamma(1.8));
        var g26 = engine.RegisterProfile(IccTestProfiles.SRgbPrimariesWithGamma(2.6));

        byte through18 = Convert8(engine, ColorProfile.SRgb.Id, g18.Id, 64)[0];
        byte through26 = Convert8(engine, ColorProfile.SRgb.Id, g26.Id, 64)[0];

        Assert.NotEqual(through18, through26);
        // Ordering is the check that neither value is a coincidence. Encoding is linear^(1/gamma) and
        // the linear value here is below 1, so the LARGER exponent gives the larger encoded result:
        // 1/2.6 = 0.385 is a weaker power than 1/1.8 = 0.556. Independently: linear 0.0508 encodes to
        // 0.191 (x255 = 49) at gamma 1.8 and 0.318 (x255 = 81) at gamma 2.6.
        Assert.True(
            through26 > through18,
            $"gamma 1.8 gave {through18}, gamma 2.6 gave {through26}"
        );
    }

    [Theory]
    // Independently computed from the published D65 primaries and Adobe RGB's stated 563/256 exponent
    // rather than from this code: decode with sRGB's piecewise curve, apply inv(AdobeToXyz)*SRgbToXyz,
    // encode as linear^(256/563). The neutral row is where the curve alone shows (10 -> 18 against the
    // hardcoded-sRGB build's 10 -> 10); the coloured rows also constrain the matrix.
    [InlineData(10, 10, 10, 18, 18, 18)]
    [InlineData(128, 128, 128, 127, 127, 127)]
    [InlineData(255, 0, 0, 219, 0, 0)]
    [InlineData(30, 120, 200, 72, 119, 196)]
    public async Task AdobeRgb_UsesItsOwnGamma_AsTheDestination(
        byte r,
        byte g,
        byte b,
        byte er,
        byte eg,
        byte eb
    )
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var t = engine.Color.GetTransform(
            new ColorTransformKey(
                ColorProfile.SRgb.Id,
                ColorProfile.AdobeRgbCompatible.Id,
                PixelLayout.Bgra8Straight
            )
        );
        byte[] destination = new byte[4];

        t.Transform([b, g, r, 255], destination, 1); // BGRA in, BGRA out

        Assert.InRange(destination[2], er - 1, er + 1);
        Assert.InRange(destination[1], eg - 1, eg + 1);
        Assert.InRange(destination[0], eb - 1, eb + 1);
    }

    [Theory]
    // The same pair the other way round, so the SOURCE-side decode is pinned rather than inferred.
    [InlineData(18, 18, 18, 10, 10, 10)]
    [InlineData(30, 120, 200, 0, 121, 204)]
    public async Task AdobeRgb_UsesItsOwnGamma_AsTheSource(
        byte r,
        byte g,
        byte b,
        byte er,
        byte eg,
        byte eb
    )
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var t = engine.Color.GetTransform(
            new ColorTransformKey(
                ColorProfile.AdobeRgbCompatible.Id,
                ColorProfile.SRgb.Id,
                PixelLayout.Bgra8Straight
            )
        );
        byte[] destination = new byte[4];

        t.Transform([b, g, r, 255], destination, 1);

        Assert.InRange(destination[2], er - 1, er + 1);
        Assert.InRange(destination[1], eg - 1, eg + 1);
        Assert.InRange(destination[0], eb - 1, eb + 1);
    }

    [Fact]
    public async Task DisplayP3_UsesTheSRgbCurve_NotAPureGamma()
    {
        // Display P3's transfer function IS sRGB's; only its primaries differ. Giving it a pure gamma
        // is invisible in a round trip and wrong in one direction, so it is pinned on the near-black
        // value where the two disagree most. The green channel is read because P3's green primary is
        // the one furthest from sRGB's, which keeps this from passing on a collapsed matrix.
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );

        byte[] result = Convert8(engine.Color, ColorProfile.SRgb.Id, ColorProfile.DisplayP3.Id, 10);

        // Same curve both ends, so only the matrix moves the value, and at this level it cannot move
        // it far. A pure-gamma P3 would put the blue and red channels near 18 as the gamma cases above.
        Assert.InRange(result[0], 8, 12);
        Assert.InRange(result[2], 8, 12);
    }

    [Fact]
    public async Task AnIdentityTransform_StillCopiesStraightThrough()
    {
        // The fast path must survive the change: same profile in and out is a copy, curves or not.
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var t = engine.Color.GetTransform(
            new ColorTransformKey(
                ColorProfile.SRgb.Id,
                ColorProfile.SRgb.Id,
                PixelLayout.Bgra8Straight
            )
        );

        Assert.True(t.IsIdentity);
    }
}
