using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class RawColorMathTests
{
    // Measured from the corpus Sony ILCE-6400 (Task 3): PreMul arrives UNNORMALISED, with green not
    // unity and a hard zero at index 3. RgbCam's rows each sum to 1, the row-normalised form dcraw's
    // cam_xyz_coeff produces. CamMul is likewise the file's own as-shot reading (Task 6) rather than
    // the white-balance-indifferent [1,1,1,1] placeholder Task 3 left it as -- ReadingFor(RawCameraColor)
    // is the first thing in this file that makes it load-bearing, per that task's own third concern.
    internal static RawCameraColor SonyCamera() =>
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

    // An identity camera -- one whose sensor primaries already ARE sRGB -- must produce the plain
    // sRGB-to-ProPhoto transform. That is the case with a known answer, so it pins the CONTENT of the
    // chain: using AdobeRgbToXyz instead of SRgbToXyz, or forgetting the Inverse(), both show up here.
    // It cannot pin the ORDER the two matrices are multiplied in: with an identity camera-to-sRGB
    // matrix, W.Multiply(Identity) equals Identity.Multiply(W) for every W, so a reversed chain is
    // invisible to this test. ScalingTheCameraRedResponse_ScalesEveryWorkingSpaceComponent below is
    // the one that catches that.
    [Fact]
    public void AnIdentityCamera_ReducesToTheWorkingSpaceTransform()
    {
        var identity = new RawCameraColor(
            [1f, 1f, 1f, 1f],
            [1f, 1f, 1f, 1f],
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f],
            "Test",
            "Identity"
        );

        var actual = RawColorMath.CameraToWorking(identity);
        var expected = Matrix3.ProPhotoToXyz.Inverse().Multiply(Matrix3.SRgbToXyz);

        AssertMatrixEqual(expected, actual);
    }

    // A camera whose leading 3x3 is diag(2,1,1) breaks the degeneracy the identity camera can't:
    // applied FIRST (the correct order, camera-to-working = srgbToWorking.Multiply(cameraToSrgb)),
    // doubling red in camera space doubles the entire working-space output vector, because
    // srgbToWorking is applied to an already-doubled input. Applied LAST (the reversed, broken order),
    // the doubling lands only on the working-space red component -- green and blue come out identical
    // to the identity camera's, because srgbToWorking ran on the undoubled input and only the red row
    // of cameraToSrgb ever sees the factor of two. Comparing the two cameras' outputs componentwise is
    // what pins the order.
    [Fact]
    public void ScalingTheCameraRedResponse_ScalesEveryWorkingSpaceComponent()
    {
        var identity = new RawCameraColor(
            [1f, 1f, 1f, 1f],
            [1f, 1f, 1f, 1f],
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f],
            "Test",
            "Identity"
        );
        var doubledRed = new RawCameraColor(
            [1f, 1f, 1f, 1f],
            [1f, 1f, 1f, 1f],
            [2f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f],
            "Test",
            "DoubledRed"
        );

        RawColorMath
            .CameraToWorking(identity)
            .Apply(1f, 0f, 0f, out float identityR, out float identityG, out float identityB);
        RawColorMath
            .CameraToWorking(doubledRed)
            .Apply(1f, 0f, 0f, out float doubledR, out float doubledG, out float doubledB);

        Assert.True(
            System.Math.Abs(doubledR - (2f * identityR)) < 1e-5f,
            $"R: doubled-camera output was {doubledR}, expected {2f * identityR}"
        );
        Assert.True(
            System.Math.Abs(doubledG - (2f * identityG)) < 1e-5f,
            $"G: doubled-camera output was {doubledG}, expected {2f * identityG}"
        );
        Assert.True(
            System.Math.Abs(doubledB - (2f * identityB)) < 1e-5f,
            $"B: doubled-camera output was {doubledB}, expected {2f * identityB}"
        );
    }

    // As-shot gains are normalised against green, because green is the reference channel: a raw
    // pipeline scales red and blue up to meet it rather than scaling green down, which would throw
    // away the sensor's strongest signal.
    [Fact]
    public void AsShotGains_AreNormalisedAgainstGreen()
    {
        var camera = new RawCameraColor(
            [2.4f, 1.2f, 1.8f, 1.2f],
            [1f, 1f, 1f, 1f],
            new float[12],
            "Test",
            "Bayer"
        );

        var (r, g, b) = RawColorMath.AsShotGains(camera);

        Assert.Equal(1f, g, 5);
        Assert.Equal(2f, r, 5);
        Assert.Equal(1.5f, b, 5);
    }

    // A camera that recorded no white balance at all must not silently produce a black or infinite
    // image. Zero multipliers are what a corrupt or unusual file yields, and dividing by them is the
    // failure this guard exists for.
    [Fact]
    public void AZeroGreenMultiplier_FallsBackToUnityRatherThanDividingByZero()
    {
        var camera = new RawCameraColor(
            [0f, 0f, 0f, 0f],
            [1f, 1f, 1f, 1f],
            new float[12],
            "Test",
            "Broken"
        );

        var (r, g, b) = RawColorMath.AsShotGains(camera);

        Assert.Equal(1f, r, 5);
        Assert.Equal(1f, g, 5);
        Assert.Equal(1f, b, 5);
    }

    // LibRaw leaves rgb_cam zero-filled for a body it has no colour data for, and this release offers
    // five of its six raw formats on LibRaw's word rather than on a test's -- so a body without a
    // matrix is the first way that bet loses. A zero matrix composes to a zero matrix, which would
    // open the file as a pure black frame with no diagnostic anywhere. Falling back to the plain
    // sRGB-to-working transform reads the capture as if its primaries were sRGB: the colour is wrong,
    // but the picture is there to see and work with, which is the same recoverable failure
    // AZeroGreenMultiplier_FallsBackToUnityRatherThanDividingByZero pins for the gains.
    [Fact]
    public void AZeroCameraMatrix_FallsBackToTheWorkingSpaceTransformRatherThanBlack()
    {
        var noMatrix = new RawCameraColor(
            [1f, 1f, 1f, 1f],
            [1f, 1f, 1f, 1f],
            new float[12],
            "Test",
            "NoMatrix"
        );

        var actual = RawColorMath.CameraToWorking(noMatrix);

        // Control: without the guard this matrix is all zeros, so mid grey would come out at the
        // origin -- the black frame. Asserted first, and separately, because the equality below would
        // report the same failure in terms that never mention the picture being black.
        actual.Apply(0.5f, 0.5f, 0.5f, out float r, out float g, out float b);
        Assert.True(
            r > 0.01f && g > 0.01f && b > 0.01f,
            $"mid grey came out at ({r}, {g}, {b}) — a camera with no matrix opens as a black frame"
        );

        AssertMatrixEqual(Matrix3.ProPhotoToXyz.Inverse().Multiply(Matrix3.SRgbToXyz), actual);
    }

    // UsablePreMul's own fallback, uncovered until now. Paired with an unusable RgbCam (the same
    // all-zero matrix AZeroCameraMatrix_FallsBackToTheWorkingSpaceTransformRatherThanBlack uses) so the
    // assertion is exactly spec §3.7's documented outcome: a body with no matrix has no pre_mul either,
    // and the two fallbacks agree -- an sRGB-like camera with unity D65 gains, matching AsShotGains.
    // Both fallbacks firing collapses XyzToCamera to plain SRgbToXyz.Inverse(), so GainsFor's D65 point
    // (RobertsonLocus's table approximation, not exact colorimetric D65) is the only source of error:
    // measured, that lands at (0.99547, 1, 0.99565), 0.0045-0.0046 off unity -- tight enough that 0.01
    // is an honest tolerance, not a loose one borrowed from the D65 assertion's own 0.05.
    [Fact]
    public void ANullPreMul_FallsBackToUnityGainsAtD65()
    {
        var camera = new RawCameraColor(
            [1f, 1f, 1f, 1f],
            null!,
            new float[12],
            "Test",
            "NullPreMul"
        );

        var m = RawColorMath.XyzToCamera(camera);
        var (r, _, b) = RawColorMath.GainsFor(m, 6504, 9);

        Assert.Equal(1.0, r, 0.01);
        Assert.Equal(1.0, b, 0.01);
    }

    // PreMul's own doc warns it arrives as four entries; a shorter array is a malformed read rather
    // than a valid measurement, so UsablePreMul must not index past its end. Same collapse and the same
    // measured precision as ANullPreMul_FallsBackToUnityGainsAtD65 above.
    [Fact]
    public void ATooShortPreMul_FallsBackToUnityGainsAtD65()
    {
        var camera = new RawCameraColor(
            [1f, 1f, 1f, 1f],
            [1f, 1f],
            new float[12],
            "Test",
            "ShortPreMul"
        );

        var m = RawColorMath.XyzToCamera(camera);
        var (r, _, b) = RawColorMath.GainsFor(m, 6504, 9);

        Assert.Equal(1.0, r, 0.01);
        Assert.Equal(1.0, b, 0.01);
    }

    // Both halves of IsUsableNeutral's guard (c > 0f && float.IsFinite(c)) on the same channel: a
    // non-positive green and a non-finite one, covered together since both reach the same fallback.
    // Same collapse and the same measured precision as ANullPreMul_FallsBackToUnityGainsAtD65 above.
    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void ANonPositiveOrNonFinitePreMulGreen_FallsBackToUnityGainsAtD65(float badGreen)
    {
        var camera = new RawCameraColor(
            [1f, 1f, 1f, 1f],
            [2.6526406f, badGreen, 1.4023277f, 0f],
            new float[12],
            "Test",
            "BadPreMulGreen"
        );

        var m = RawColorMath.XyzToCamera(camera);
        var (r, _, b) = RawColorMath.GainsFor(m, 6504, 9);

        Assert.Equal(1.0, r, 0.01);
        Assert.Equal(1.0, b, 0.01);
    }

    /// <summary>
    /// The assertion that catches a missing pre_mul, and the only unit test in this version that can.
    /// At D65 the true gains ARE pre_mul, by the definition of pre_mul.
    /// </summary>
    [Fact]
    public void GainsAtD65_AreTheCamerasOwnDaylightNeutral()
    {
        var camera = SonyCamera();
        var m = RawColorMath.XyzToCamera(camera);

        // No green assertion: GainsFor returns the literal 1f for green on every path, normal or
        // fallback, so no input could ever make a check on it fail -- an assertion that cannot fail.
        var (r, _, b) = RawColorMath.GainsFor(m, 6504, 9);

        // Normalised on green, so compare ratios rather than absolutes.
        Assert.Equal(camera.PreMul[0] / camera.PreMul[1], r, 0.05);
        Assert.Equal(camera.PreMul[2] / camera.PreMul[1], b, 0.05);
    }

    /// <summary>
    /// Validates the reconstructed matrix's CONTENT against an external source, not just its D65
    /// behaviour: the D65 assertion above is satisfied by construction for ANY pre_mul values (it
    /// checks A · XYZ_D65 against 1/pre_mul, a relationship UsablePreMul's own division guarantees
    /// regardless of whether the underlying camera-to-XYZ chain is right), so a systematically wrong
    /// but self-consistent matrix would pass every other test in this file. This is the one that can
    /// catch that (spec §5.2). Reference: LibRaw's published adobe_coeff entry for this body,
    /// <c>src/tables/colordata.cpp</c>, Sony ILCE-6400 --
    /// <c>{ 7657,-2847,-607,-4083,11966,2389,-684,1418,5844 }</c>, XYZ-to-camera coefficients scaled by
    /// 10000, row-major. Compared up to a single scalar: our matrix carries an extra factor of the
    /// corpus body's raw (unnormalised) green pre_mul, since UsablePreMul normalises the diagonal on
    /// green rather than using pre_mul as LibRaw reports it.
    /// </summary>
    [Fact]
    public void XyzToCamera_MatchesLibRawsPublishedAdobeCoeff_UpToScale()
    {
        var published = new Matrix3(
            0.7657f,
            -0.2847f,
            -0.0607f,
            -0.4083f,
            1.1966f,
            0.2389f,
            -0.0684f,
            0.1418f,
            0.5844f
        );
        var measured = RawColorMath.XyzToCamera(SonyCamera());

        // Scale from column 0 (the response to a pure-X stimulus): published's largest-magnitude
        // column, so the ratio is well conditioned. Measured: 0.93576467 -- the corpus body's raw
        // (unnormalised) green pre_mul (0.93576473) to float32 precision, exactly as predicted.
        published.Apply(1f, 0f, 0f, out float pubX0, out _, out _);
        measured.Apply(1f, 0f, 0f, out float measX0, out _, out _);
        double scale = measX0 / pubX0;
        Assert.True(
            scale > 0.5 && scale < 1.5,
            $"scale factor {scale} is not in the plausible range a green pre_mul normalisation implies"
        );

        // 1e-4: measured per-component agreement after scaling is ~1e-7 to 1e-8, essentially float32
        // machine precision rather than mere closeness, so 1e-4 still carries roughly 1000x margin
        // while being 100x tighter than a looser round-number tolerance would be.
        foreach (
            var (bx, by, bz, label) in new (float X, float Y, float Z, string Label)[]
            {
                (1f, 0f, 0f, "column 0 (X)"),
                (0f, 1f, 0f, "column 1 (Y)"),
                (0f, 0f, 1f, "column 2 (Z)"),
            }
        )
        {
            published.Apply(bx, by, bz, out float ex, out float ey, out float ez);
            measured.Apply(bx, by, bz, out float ax, out float ay, out float az);
            Assert.Equal(ex * scale, ax, 1e-4);
            Assert.Equal(ey * scale, ay, 1e-4);
            Assert.Equal(ez * scale, az, 1e-4);
        }
    }

    /// <summary>
    /// SENSITIVITY CONTROL for the D65 assertion above. Without the <c>diag(1/pre_mul)</c> division
    /// XyzToCamera applies, a raw file renders with a heavy green cast that still looks like a
    /// photograph -- the exact trap this whole task exists to avoid, and every obvious test misses it.
    /// This constructs precisely that broken matrix and confirms GainsFor lands nowhere near the
    /// camera's true neutral, so the D65 assertion's 0.05 tolerance is proven to have real
    /// discriminating power against the actual failure mode, not just against an arbitrary one. A
    /// presence check on the correct matrix comes first, in this same test, because the bug's own
    /// signature is near-unity gains -- the same shape GainsFor's own unity fallback would produce --
    /// so an absence check alone cannot tell "the matrix is wrong" from "GainsFor returned nothing".
    /// </summary>
    [Fact]
    public void GainsFromAMatrixMissingPreMul_LandNowhereNearTheNeutral()
    {
        var camera = SonyCamera();
        double expectedR = camera.PreMul[0] / camera.PreMul[1];
        double expectedB = camera.PreMul[2] / camera.PreMul[1];

        // PRESENCE CONTROL: the correct matrix must land close, right here, before the absence check
        // below means anything -- otherwise a GainsFor that silently always bails to its unity
        // fallback would pass this test too, since that fallback is also near-unity.
        var correct = RawColorMath.XyzToCamera(camera);
        var (rCorrect, _, bCorrect) = RawColorMath.GainsFor(correct, 6504, 9);
        Assert.Equal(expectedR, rCorrect, 0.05);
        Assert.Equal(expectedB, bCorrect, 0.05);

        // The bug itself: inverse(SRgbToXyz . rgb_cam) with no diag(1/pre_mul) left-multiplication.
        // Because rgb_cam's rows and SRgbToXyz's rows both sum to the D65 white point, this reduces at
        // D65 to gains of almost exactly (1, 1, 1) -- so the true PreMul ratios (2.8347, 1.4986) are
        // missed by 1.8371 on red and 0.5007 on blue (measured), about 37x and 10x past the D65
        // assertion's own 0.05 tolerance.
        var missingPreMul = RawColorMath.CameraToXyz(camera).Inverse();
        var (r, _, b) = RawColorMath.GainsFor(missingPreMul, 6504, 9);

        // Two separate facts, not one: 1.0 is 20x the D65 assertion's own 0.05 tolerance, and 1.8371 --
        // the measured deviation this bug produces on red -- clears that 1.0 threshold by 1.84x. Either
        // is enough on its own; blue's own 0.5007 deviation does not individually clear 1.0, but does
        // not need to, since the check below is an OR.
        Assert.True(
            Math.Abs(r - expectedR) > 1.0 || Math.Abs(b - expectedB) > 1.0,
            $"a matrix missing the pre_mul division produced ({r}, {b}), indistinguishable from the right one"
        );
    }

    /// <summary>
    /// Warmer illuminant, more blue gain and less red gain -- because a warm (low-Kelvin) light is red-
    /// heavy, so the correction must lift blue. A sign error here inverts every slider.
    /// </summary>
    [Fact]
    public void ALowerTemperature_LiftsBlueAndDropsRed()
    {
        var m = RawColorMath.XyzToCamera(SonyCamera());

        var (rWarm, _, bWarm) = RawColorMath.GainsFor(m, 2850, 0);
        var (rCool, _, bCool) = RawColorMath.GainsFor(m, 9000, 0);

        Assert.True(bWarm > bCool, $"blue gain {bWarm} at 2850 K was not above {bCool} at 9000 K");
        Assert.True(rWarm < rCool, $"red gain {rWarm} at 2850 K was not below {rCool} at 9000 K");
    }

    /// <summary>
    /// The working-space chain and the neutral model must not drift apart -- and this pins that against
    /// an EXTERNAL reference rather than against our own composition. Building the expectation as
    /// <c>inv(ProPhotoToXyz) · CameraToXyz(camera)</c> would restate <see cref="RawColorMath.CameraToWorking"/>'s
    /// body character for character and could not fail; it did exactly that until this release's final
    /// review, because Task 5's rewrite made the method equal to what the test had been checking.
    ///
    /// <para>The expectation here is derived from LibRaw's PUBLISHED adobe_coeff entry instead, the same
    /// external reference <see cref="XyzToCamera_MatchesLibRawsPublishedAdobeCoeff_UpToScale"/> uses, and
    /// never touches <c>CameraToXyz</c> or <c>CameraToSrgb</c>. The algebra: our
    /// <c>XyzToCamera = diag(1/preMulN) · inv(CameraToXyz)</c> with <c>preMulN = pre_mul / green</c>, and that
    /// matrix equals <c>green · published</c> (the scale the adobe_coeff test measures). Inverting and
    /// folding the green back in gives <c>CameraToXyz = inv(published) · diag(1/pre_mul)</c> on the camera's
    /// RAW, unnormalised pre_mul -- so the working matrix must be
    /// <c>inv(ProPhotoToXyz) · inv(published) · diag(1/pre_mul)</c>. That formulation pins CONTENT (a wrong
    /// camera matrix fails), DIRECTION (a missing Inverse fails) and ORDER (a reversed chain fails), none
    /// of which the old restatement could.</para>
    ///
    /// <para>Tolerance 1e-4: measured agreement is ~7e-8 in double precision, so this carries roughly
    /// three orders of margin over float32 accumulation while staying far tighter than the differences a
    /// wrong chain produces (order 0.1 and up).</para>
    /// </summary>
    [Fact]
    public void CameraToWorking_AgreesWithTheChainBuiltFromLibRawsPublishedMatrix()
    {
        var camera = SonyCamera();
        var published = new Matrix3(
            0.7657f,
            -0.2847f,
            -0.0607f,
            -0.4083f,
            1.1966f,
            0.2389f,
            -0.0684f,
            0.1418f,
            0.5844f
        );
        var unPreMul = new Matrix3(
            1f / camera.PreMul[0],
            0,
            0,
            0,
            1f / camera.PreMul[1],
            0,
            0,
            0,
            1f / camera.PreMul[2]
        );

        var expected = Matrix3
            .ProPhotoToXyz.Inverse()
            .Multiply(published.Inverse())
            .Multiply(unPreMul);

        AssertMatricesClose(expected, RawColorMath.CameraToWorking(camera), 1e-4f);
    }

    /// <summary>
    /// The camera's own recorded balance, read back as a temperature and tint a person recognises.
    /// A daylight frame from this body must land in daylight territory -- not a proof of exactness,
    /// but a proof the answer is in the right part of the world.
    /// </summary>
    [Fact]
    public void ReadingForTheCorpusBody_LandsInDaylightTerritory()
    {
        var camera = SonyCamera();

        var (kelvin, tint) = RawColorMath.ReadingFor(camera);

        Assert.InRange(kelvin, 4000, 9000);
        Assert.InRange(tint, -60, 60);
    }

    /// <summary>
    /// Forward and inverse compose back to where they started. Recorded as a CONSISTENCY check, never
    /// as evidence of correctness: this identity holds for any invertible matrix, including a wrong
    /// one, which is why Task 5's pre_mul assertions carry the correctness burden.
    /// </summary>
    [Fact]
    public void ForwardThenInverse_ReturnsTheSameReading()
    {
        var camera = SonyCamera();
        var m = RawColorMath.XyzToCamera(camera);

        foreach (double kelvin in new[] { 2850.0, 5500.0, 6504.0, 12000.0 })
        {
            var gains = RawColorMath.GainsFor(m, kelvin, 0);
            RawColorMath.ReadingFor(_ => m, gains, out double back, out double tint, out _);

            Assert.Equal(kelvin, back, kelvin * 0.01);
            Assert.Equal(0, tint, 1.0);
        }
    }

    /// <summary>
    /// The loop earns nothing today and must prove it: with a temperature-independent matrix it settles
    /// in a single pass. v0.22 changes the supplier, and this test is what will show the cost then.
    /// </summary>
    [Fact]
    public void TheLoopConvergesInOnePass_ForACctIndependentMatrix()
    {
        var m = RawColorMath.XyzToCamera(SonyCamera());
        var gains = RawColorMath.GainsFor(m, 5000, 0);

        RawColorMath.ReadingFor(_ => m, gains, out _, out _, out int passes);

        Assert.Equal(1, passes);
    }

    /// <summary>
    /// PRESENCE CONTROL for the convergence test: a matrix that genuinely does depend on the
    /// temperature makes the loop iterate, so "1 pass" above is a measurement rather than a constant.
    /// The threshold sits above the neutral's true 5000 K -- confirmed by instrumenting the loop -- so
    /// the first pass's correct answer still lands on the WARM side of it on pass two, forcing a real
    /// matrix switch rather than a same-matrix refetch that a looser threshold would let slip past
    /// undetected, exactly the gap that let this test pass once already without ever touching warm.
    ///
    /// <para>A threshold sweep (4900 to 6500, in this file's history rather than in code) found a
    /// PATHOLOGICAL BAND, roughly (5000, 5700], where the loop oscillates between cool and warm
    /// forever and exhausts <see cref="RawColorMath.MaxReadingPasses"/> without ever converging -- and
    /// in that band <c>warmWasUsed</c> is true and <c>passes</c> (uncapped at 30) is still greater than
    /// 1, so both assertions below would pass on a runaway exactly as readily as on healthy iteration.
    /// 6000 sits outside that band today, but a later change to <see cref="RobertsonLocus"/> could
    /// shift the recovered trajectory back into it without this test noticing. The third assertion is
    /// what closes that: <see cref="RawColorMath.MaxReadingPasses"/>'s own doc states that reaching the
    /// cap is the only way <c>passes</c> can equal it, so ruling that out is exactly "this converged,
    /// not ran away" -- the one claim the first two assertions cannot make on their own.</para>
    /// </summary>
    [Fact]
    public void TheLoopIterates_WhenTheMatrixDependsOnTemperature()
    {
        var camera = SonyCamera();
        var cool = RawColorMath.XyzToCamera(camera);
        var warm = cool.Multiply(new Matrix3(1.06f, 0, 0, 0, 1f, 0, 0, 0, 0.94f));
        var gains = RawColorMath.GainsFor(cool, 5000, 0);

        bool warmWasUsed = false;
        Matrix3 MatrixForCct(double k)
        {
            if (k > 6000)
                return cool;
            warmWasUsed = true;
            return warm;
        }

        RawColorMath.ReadingFor(MatrixForCct, gains, out _, out _, out int passes);

        // PRESENCE CONTROL for the presence control: without this, a threshold the trajectory never
        // actually crosses would still report passes > 1 by coincidence -- the exact failure this
        // test's own first draft had, caught only by instrumenting the loop rather than by reading it.
        Assert.True(warmWasUsed, "warm was never selected -- the threshold never actually applied");
        Assert.True(passes > 1, "a temperature-dependent matrix settled in one pass");
        // Closes the pathological-band gap documented above: without this, a threshold that lands the
        // loop in an oscillating runaway satisfies both assertions above just as well as genuine
        // convergence does. RawColorMath.MaxReadingPasses's own doc is the reason this check works --
        // passes reaches that value if and only if the loop never converged.
        Assert.True(
            passes < RawColorMath.MaxReadingPasses,
            $"the loop ran away to the {RawColorMath.MaxReadingPasses}-pass cap without converging -- "
                + "threshold 6000 has drifted into the oscillating band this test's own sweep found"
        );
    }

    // Matrix3 has no indexer, so two matrices are compared by applying both to the three basis vectors
    // and comparing the results componentwise -- observable behaviour rather than storage.
    private static void AssertMatrixEqual(in Matrix3 expected, in Matrix3 actual)
    {
        foreach (
            var (bx, by, bz, label) in new (float X, float Y, float Z, string Label)[]
            {
                (1f, 0f, 0f, "(1,0,0)"),
                (0f, 1f, 0f, "(0,1,0)"),
                (0f, 0f, 1f, "(0,0,1)"),
            }
        )
        {
            expected.Apply(bx, by, bz, out float ex, out float ey, out float ez);
            actual.Apply(bx, by, bz, out float ax, out float ay, out float az);
            Assert.True(System.Math.Abs(ax - ex) < 1e-5f, $"{label} R: was {ax}, expected {ex}");
            Assert.True(System.Math.Abs(ay - ey) < 1e-5f, $"{label} G: was {ay}, expected {ey}");
            Assert.True(System.Math.Abs(az - ez) < 1e-5f, $"{label} B: was {az}, expected {ez}");
        }
    }

    // Same shape as AssertMatrixEqual, with an explicit tolerance: its one caller compares against an
    // expectation built from a four-decimal published table by a different sequence of inversions and
    // multiplications, so the two sides cannot be expected to accumulate to the same float32 bits.
    private static void AssertMatricesClose(in Matrix3 expected, in Matrix3 actual, float tolerance)
    {
        foreach (
            var (bx, by, bz, label) in new (float X, float Y, float Z, string Label)[]
            {
                (1f, 0f, 0f, "(1,0,0)"),
                (0f, 1f, 0f, "(0,1,0)"),
                (0f, 0f, 1f, "(0,0,1)"),
            }
        )
        {
            expected.Apply(bx, by, bz, out float ex, out float ey, out float ez);
            actual.Apply(bx, by, bz, out float ax, out float ay, out float az);
            Assert.True(Math.Abs(ax - ex) < tolerance, $"{label} R: was {ax}, expected {ex}");
            Assert.True(Math.Abs(ay - ey) < tolerance, $"{label} G: was {ay}, expected {ey}");
            Assert.True(Math.Abs(az - ez) < tolerance, $"{label} B: was {az}, expected {ez}");
        }
    }
}
