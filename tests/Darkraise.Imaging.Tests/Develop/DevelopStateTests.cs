using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopStateTests
{
    // The corpus Sony ILCE-6400 measurement, matching RawColorMathTests.SonyCamera: CamMul is the
    // file's own recorded as-shot reading, PreMul arrives unnormalised and RgbCam is row-normalised.
    private static RawCameraColor SonyCamera() =>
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

    /// <summary>The same body under a heavily green-biased balance, the shape a fluorescent or
    /// underwater capture takes, whose reading falls outside what the sliders accept.</summary>
    private static RawCameraColor CameraWithExtremeBalance() =>
        SonyCamera() with
        {
            CamMul = [0.4f, 1f, 0.35f, 1f],
        };

    private static TileSurface Pixels() =>
        TileSurface.CreateUniform(new SizeI(4, 4), TileFormat.Bgra8, 0);

    private static DevelopState RawBackedState(RawCameraColor? camera = null) =>
        new(
            new RawFileSource(
                "C:/photos/IMG_0001.ARW",
                new string('a', 64),
                Pixels(),
                camera ?? SonyCamera()
            ),
            DevelopParameters.Defaults,
            new LayerId(1),
            DevelopState.CurrentSchemaVersion
        );

    private static DevelopState EmbeddedBackedState() =>
        new(
            new EmbeddedSource(Pixels()),
            DevelopParameters.Defaults,
            new LayerId(1),
            DevelopState.CurrentSchemaVersion
        );

    [Fact]
    public void ARawSourcedState_ReportsTheCamerasReading()
    {
        var state = RawBackedState();

        var reading = state.CameraReading;

        Assert.NotNull(reading);
        Assert.InRange(reading!.Value.TemperatureK, 2000, 50000);
        Assert.InRange(reading.Value.Tint, -150, 150);
    }

    /// <summary>
    /// Clamped to what Validate accepts. An unclamped reading passes silently at As-Shot -- Validate
    /// skips every field outside Custom -- and then throws on the first slider move, which a green-cast
    /// fluorescent or underwater capture can genuinely provoke.
    /// </summary>
    [Fact]
    public void AnExtremeReading_IsClampedToTheSliderRanges()
    {
        // Without the clamp this test could not fail, so the unclamped reading is pinned as out of
        // range first: measured tint -796.6, far past what Validate accepts.
        Assert.NotInRange(RawColorMath.ReadingFor(CameraWithExtremeBalance()).Tint, -150, 150);
        var state = RawBackedState(CameraWithExtremeBalance());

        var reading = state.CameraReading!.Value;

        Assert.InRange(reading.TemperatureK, 2000, 50000);
        Assert.InRange(reading.Tint, -150, 150);
    }

    [Fact]
    public void ARenderedState_ReportsNoReading()
    {
        // PRESENCE CONTROL sits in the first test: a raw state DOES report one, so this null is a
        // discrimination rather than a member that always returns null.
        Assert.Null(EmbeddedBackedState().CameraReading);
    }

    private const string ChosenProfileId =
        "1111111111111111111111111111111111111111111111111111111111111111";
    private const string AbsentProfileId =
        "2222222222222222222222222222222222222222222222222222222222222222";

    /// <summary>Resolves exactly one identity, so "chosen" and "absent" differ by nothing but the
    /// string -- the same corpus profile, the same body, the same everything else.</summary>
    private sealed class OneProfile(DcpProfile profile) : ICameraProfileResolver
    {
        internal const long ByteLength = 4096;

        public CameraProfileSelection? Resolve(
            string contentSha256,
            long? byteLength,
            string? make,
            string? model
        ) =>
            string.Equals(contentSha256, ChosenProfileId, StringComparison.Ordinal)
                ? new CameraProfileSelection(profile, ChosenProfileId, ByteLength)
                : null;
    }

    private static DevelopState WithProfile(string id, ICameraProfileResolver? resolver) =>
        RawBackedState() with
        {
            Parameters = DevelopParameters.Defaults with { CameraProfileId = id },
            CameraProfiles = resolver,
        };

    private static OneProfile CorpusResolver() =>
        new OneProfile(DcpReader.Read(DcpTestCorpus.SonyAdobeStandard()));

    /// <summary>
    /// THE PANEL-AND-RENDERER AGREEMENT. With a profile chosen, the renderer interpolates its matrix at
    /// the temperature this fixed point solves for, so the panel has to solve it through the SAME
    /// matrices. Reading through the camera's embedded matrix instead names an illuminant the picture
    /// was never rendered at, and the two agreed exactly while no profile could be chosen -- which is
    /// why nothing caught it before this version.
    /// </summary>
    [Fact]
    public void AProfileBackedState_ReadsThroughTheProfile_NotTheEmbeddedMatrix()
    {
        var embedded = RawBackedState().CameraReading!.Value;

        var through = WithProfile(ChosenProfileId, CorpusResolver()).CameraReading!.Value;

        // MEASURED on the corpus body and its Adobe Standard profile: 4407 K / 31.7 embedded against
        // 4380 K / 33.8 through the profile. Small, because Adobe fitted that profile to the same
        // sensor LibRaw published a matrix for; the thresholds are set well inside the measurement so
        // reading through the embedded matrix -- which reproduces the first pair EXACTLY -- fails here.
        Assert.True(
            Math.Abs(through.TemperatureK - embedded.TemperatureK) > 10.0
                && Math.Abs(through.Tint - embedded.Tint) > 1.0,
            $"embedded {embedded.TemperatureK:F0} K / {embedded.Tint:F1}, profile "
                + $"{through.TemperatureK:F0} K / {through.Tint:F1}"
        );
        // PRESENCE CONTROL: both are real readings the sliders would accept, so the difference above
        // is two solves disagreeing rather than one of them having collapsed.
        Assert.InRange(through.TemperatureK, 2000, 50000);
        Assert.InRange(through.Tint, -150, 150);
        Assert.InRange(embedded.TemperatureK, 2000, 50000);
        Assert.InRange(embedded.Tint, -150, 150);
    }

    /// <summary>
    /// THE MISSING-PROFILE FALLBACK. A document developed on a machine that has the profile, opened on
    /// one that does not, reads exactly as it would with no profile named at all. Asserted against the
    /// embedded reading rather than against a range, so a fallback that quietly produced SOME other
    /// answer would fail here.
    /// </summary>
    [Fact]
    public void AnAbsentProfile_FallsBackToTheEmbeddedReading()
    {
        var embedded = RawBackedState().CameraReading!.Value;

        var absent = WithProfile(AbsentProfileId, CorpusResolver()).CameraReading!.Value;
        var noResolver = WithProfile(ChosenProfileId, resolver: null).CameraReading!.Value;

        // 1e-6 as a TOLERANCE, not `6`: the int overload xUnit would bind there means six decimal
        // places, which is not what a reader of "6" beside a kelvin value would assume. The strictness
        // is deliberate -- the fallback re-runs the identical solve, so it must land on the same answer
        // rather than a near one -- and writing it as a double says so.
        Assert.Equal(embedded.TemperatureK, absent.TemperatureK, 1e-6);
        Assert.Equal(embedded.Tint, absent.Tint, 1e-6);
        Assert.Equal(embedded.TemperatureK, noResolver.TemperatureK, 1e-6);
        Assert.Equal(embedded.Tint, noResolver.Tint, 1e-6);
        // PRESENCE CONTROL: the same resolver DOES answer for the identity the document could have
        // carried, so the fallback above is the hash missing rather than the resolver being inert.
        Assert.IsType<ProfileCameraColor>(
            WithProfile(ChosenProfileId, CorpusResolver()).ColorSource
        );
        Assert.IsType<EmbeddedCameraColor>(
            WithProfile(AbsentProfileId, CorpusResolver()).ColorSource
        );
    }
}
