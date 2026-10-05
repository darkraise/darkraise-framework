using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Turns a camera's own recorded colour facts into the two things the develop pipeline needs for a raw
/// source: the gains that neutralise the capture, and the matrix that carries camera primaries into the
/// working space. Doc 15 §White balance duality is the authority; this is its RAW half, and the As-Shot
/// baseline only -- temperature and tint conversion needs a camera-neutral model and arrives with DCP
/// profiles.
/// </summary>
internal static class RawColorMath
{
    /// <summary>
    /// Camera primaries to the pipeline's ProPhoto working space, composed from the same
    /// <see cref="CameraToXyz"/> the white-balance neutral reads in <see cref="XyzToCamera"/>, so the
    /// working-space chain and the neutral model cannot drift apart --
    /// CameraToWorking_AgreesWithTheChainBuiltFromLibRawsPublishedMatrix pins that against LibRaw's own
    /// adobe_coeff table rather than against this composition, so it can actually fail. LibRaw's
    /// rgb_cam is camera-to-sRGB, so the chain is camera to sRGB to XYZ to ProPhoto -- three hops, and
    /// the order is what ScalingTheCameraRedResponse_ScalesEveryWorkingSpaceComponent pins, because a
    /// reversed chain still yields plausible-looking colour.
    /// </summary>
    internal static Matrix3 CameraToWorking(RawCameraColor camera) =>
        Matrix3.ProPhotoToXyz.Inverse().Multiply(CameraToXyz(camera));

    /// <summary>
    /// Camera primaries to CIE XYZ. Extracted so the working-space matrix and the white-balance neutral
    /// read ONE camera matrix rather than each composing its own chain.
    /// </summary>
    internal static Matrix3 CameraToXyz(RawCameraColor camera) =>
        Matrix3.SRgbToXyz.Multiply(CameraToSrgb(camera));

    /// <summary>
    /// XYZ to camera: the DNG ColorMatrix, recovered from what LibRaw exposes.
    ///
    /// <para>⚠ The division by <c>pre_mul</c> is not optional and its absence is silent. dcraw's
    /// cam_xyz_coeff divides each row of the camera matrix by that row's sum and stores the reciprocals
    /// as pre_mul, so inverting the rgb_cam chain yields <c>diag(pre_mul) · A</c> rather than A. Gains
    /// built from the uncorrected product come out as the true gains divided by pre_mul -- unity at
    /// D65 -- and the picture merely looks green rather than broken. The invariant that holds this
    /// down: <c>A · XYZ_D65 == 1 / pre_mul</c>, up to scale -- <see cref="UsablePreMul"/> green-
    /// normalises, so the matrix actually returned satisfies <c>A · XYZ_D65 == 1 / (pre_mul / green)</c>,
    /// and both consumers (<see cref="GainsFor"/>'s ratio, a chromaticity read) are scale-invariant.</para>
    /// </summary>
    internal static Matrix3 XyzToCamera(RawCameraColor camera)
    {
        var normalised = CameraToXyz(camera).Inverse();
        var preMul = UsablePreMul(camera);
        // Scaling each ROW is a left-multiplication by diag(1/pre_mul), which is also how the formula
        // reads on paper. Matrix3 keeps its nine components private and exposes no accessor, so this
        // is the composition the public API supports -- do not add one to index them.
        var unnormalise = new Matrix3(
            1f / preMul.R,
            0,
            0,
            0,
            1f / preMul.G,
            0,
            0,
            0,
            1f / preMul.B
        );
        return unnormalise.Multiply(normalised);
    }

    /// <summary>
    /// The gains that neutralise a capture lit by the stated illuminant: the illuminant's camera
    /// response, reciprocated, normalised so green is 1 -- green for the same reason
    /// <see cref="AsShotGains"/> gives.
    /// </summary>
    internal static (float R, float G, float B) GainsFor(
        in Matrix3 xyzToCamera,
        double temperatureK,
        double tint
    )
    {
        var white = RobertsonLocus.XyzFor(temperatureK, tint);
        xyzToCamera.Apply(
            (float)white.X,
            (float)white.Y,
            (float)white.Z,
            out float r,
            out float g,
            out float b
        );
        if (!IsUsableNeutral(r) || !IsUsableNeutral(g) || !IsUsableNeutral(b))
            return (1f, 1f, 1f);
        // Reciprocal, then normalise on green: (1/r)/(1/g) == g/r.
        return (g / r, 1f, g / b);
    }

    /// <summary>
    /// Camera primaries to sRGB: rgb_cam's leading 3x3, taken directly. LibRaw leaves rgb_cam
    /// zero-filled for a body it has no colour data for -- cam_xyz_coeff is only reached once
    /// adobe_coeff has matched the body, and five of the six raw formats this release offers are
    /// offered on LibRaw's word rather than on a test's. A zero matrix composes to a zero matrix, so
    /// such a file would open as a pure black frame with nothing said. Falling back to the identity
    /// reads the capture as if its primaries were already sRGB, which gets the colour wrong but leaves
    /// the person a picture to see and work with -- the same recoverable failure AsShotGains chooses
    /// below, for the same reason.
    /// </summary>
    private static Matrix3 CameraToSrgb(RawCameraColor camera)
    {
        if (!HasUsableRows(camera.RgbCam))
            return Matrix3.Identity;

        // rgb_cam's fourth column is the second green and is zero on three-colour sensors; the working
        // pipeline is three-channel, so only the leading 3x3 participates.
        return new Matrix3(
            camera.RgbCam[0],
            camera.RgbCam[1],
            camera.RgbCam[2],
            camera.RgbCam[4],
            camera.RgbCam[5],
            camera.RgbCam[6],
            camera.RgbCam[8],
            camera.RgbCam[9],
            camera.RgbCam[10]
        );
    }

    /// <summary>
    /// Whether LibRaw actually filled the matrix. Each row of a real rgb_cam sums to 1 by construction
    /// (dcraw normalises it that way in cam_xyz_coeff), so a row that sums to zero -- or to anything
    /// non-finite -- is a row that would send its output channel to black whatever the pixel was.
    /// </summary>
    private static bool HasUsableRows(float[] rgbCam)
    {
        if (rgbCam is null || rgbCam.Length < 11)
            return false;
        for (int row = 0; row < 3; row++)
        {
            float sum = rgbCam[row * 4] + rgbCam[(row * 4) + 1] + rgbCam[(row * 4) + 2];
            if (!float.IsFinite(sum) || Math.Abs(sum) < 1e-6f)
                return false;
        }
        return true;
    }

    /// <summary>
    /// The as-shot gains, normalised so green is 1. Green is the reference because a Bayer sensor's
    /// green sites carry the most signal: scaling red and blue up to meet green preserves that, where
    /// normalising the other way would discard it.
    /// </summary>
    internal static (float R, float G, float B) AsShotGains(RawCameraColor camera)
    {
        float g = camera.CamMul[1];
        // A file that recorded no white balance yields zeros. Unity gains leave the capture unbalanced
        // rather than black or infinite, which is the recoverable failure: the person can still see the
        // picture and set white balance by hand.
        if (g <= 0f || !float.IsFinite(g))
            return (1f, 1f, 1f);
        return (camera.CamMul[0] / g, 1f, camera.CamMul[2] / g);
    }

    /// <summary>
    /// The camera's PreMul normalised on green: PreMul arrives UNNORMALISED, with green not equal to 1
    /// and a hard zero at its fourth entry (RawCameraColor.PreMul's own warning), so this divides
    /// indices 0..2 through by green and never reads index 3. Falls back to (1, 1, 1) when PreMul is
    /// null or any of those three entries is non-finite or non-positive -- the same fallback
    /// CameraToSrgb reaches when RgbCam has no usable rows, so a body with no matrix has no pre_mul
    /// either and the two fallbacks agree by construction (spec §3.7).
    /// </summary>
    private static (float R, float G, float B) UsablePreMul(RawCameraColor camera)
    {
        var preMul = camera.PreMul;
        if (preMul is null || preMul.Length < 3)
            return (1f, 1f, 1f);

        float r = preMul[0];
        float g = preMul[1];
        float b = preMul[2];
        if (!IsUsableNeutral(r) || !IsUsableNeutral(g) || !IsUsableNeutral(b))
            return (1f, 1f, 1f);

        return (r / g, 1f, b / g);
    }

    private static bool IsUsableNeutral(float c) => c > 0f && float.IsFinite(c);

    // Internal rather than private: TheLoopIterates_WhenTheMatrixDependsOnTemperature names this
    // constant directly as the runaway signal below, rather than repeating 30 as a magic number that
    // could silently drift out of sync with it.
    internal const int MaxReadingPasses = 30;
    private const double ReadingToleranceRmk = 0.05;

    /// <summary>
    /// The neutral read back as a temperature and tint. A fixed-point iteration because a camera
    /// profile's matrices are interpolated BY the temperature being solved for (doc 15 §DCP, step 2),
    /// so the matrix and the answer determine each other. With a temperature-independent matrix it
    /// settles on the first pass, which a test pins.
    ///
    /// <para><paramref name="passes"/> counts matrix evaluations that MOVED the answer, not raw
    /// iterations: the confirming pass that only reproduces the previous answer is not counted, so a
    /// converged read reports one less than the raw pass count (see the loop body). This is
    /// deliberate, not incidental, and a consequence a caller can rely on:
    /// <c>passes == <see cref="MaxReadingPasses"/></c> can only happen by hitting the cap, because a
    /// converged read is always decremented at least once and so can never reach it exactly. That
    /// makes the cap value a unique, checkable signal that the loop did NOT converge. A DCP profile
    /// interpolates its matrix by the very temperature being solved for and CAN oscillate between two
    /// matrices without ever settling within the cap -- proven by
    /// <c>TheLoopIterates_WhenTheMatrixDependsOnTemperature</c>'s own threshold sweep, which found a
    /// real oscillating band.</para>
    ///
    /// <para>Reaching the cap is NOT an error and never throws: it returns the average of the last two
    /// iterates, the DNG SDK's policy (see the loop body). A caller must not gate rendering on the
    /// pass count -- with a profile the rendering matrix is interpolated at this very temperature, so
    /// non-convergence reaches the PICTURE, and refusing to render would be worse than rendering at
    /// the midpoint of an oscillation. <c>v0.21</c>'s claim that non-convergence affects only the
    /// displayed reading was wrong for exactly that reason.</para>
    /// </summary>
    internal static void ReadingFor(
        Func<double, Matrix3> matrixForCct,
        (float R, float G, float B) neutral,
        out double temperatureK,
        out double tint,
        out int passes
    )
    {
        temperatureK = 6504;
        tint = 0;
        double previousRmk = double.MaxValue;
        double previousTint = 0;
        // Detecting "no change" needs two samples at minimum, so the pass that only CONFIRMS the
        // previous answer -- rather than moving it -- adds no information and must not be counted as
        // work the loop did. Without this, every input costs at least 2 passes to report, and a
        // temperature-independent matrix could never show 1.
        bool convergedByRepeat = false;
        for (passes = 1; passes <= MaxReadingPasses; passes++)
        {
            var toCamera = matrixForCct(temperatureK);
            // The neutral is a camera response; carry it back to XYZ to ask the locus what lit it.
            toCamera
                .Inverse()
                .Apply(
                    1f / neutral.R,
                    1f / neutral.G,
                    1f / neutral.B,
                    out float x,
                    out float y,
                    out float z
                );
            WhiteBalanceMath.XyToUv(x / (x + y + z), y / (x + y + z), out double u, out double v);
            RobertsonLocus.TemperatureTintFor(u, v, out temperatureK, out tint);

            double rmk = 1_000_000.0 / temperatureK;
            if (Math.Abs(rmk - previousRmk) < ReadingToleranceRmk)
            {
                convergedByRepeat = true;
                break;
            }

            if (passes == MaxReadingPasses)
            {
                // The DNG SDK's dng_color_spec::NeutralToXY does the same: on exhausting the cap it
                // averages the last two iterates rather than returning whichever the loop happened to
                // end on, because a non-converged case is almost always a two-value oscillation and
                // the midpoint is the best available answer. Deterministic, and never an exception --
                // rendering must not depend on convergence.
                //
                // Averaged in RECIPROCAL temperature, not in kelvin: that is the metric this loop's
                // own tolerance is written in, and it is the axis a DCP interpolates its matrices
                // along, so the midpoint here is the midpoint of the interpolation weight that is
                // actually oscillating.
                temperatureK = 2_000_000.0 / (rmk + previousRmk);
                tint = (tint + previousTint) * 0.5;
            }
            previousRmk = rmk;
            previousTint = tint;
        }
        passes = Math.Min(passes, MaxReadingPasses);
        if (convergedByRepeat && passes > 1)
            passes--;
    }

    /// <summary>
    /// The camera's own as-shot balance, read as a temperature and tint. Discards the pass count with
    /// <c>out _</c>, so if this particular call ever failed to converge, that fact would be silent
    /// here too -- see the fixed-point overload above for what non-convergence means and how a caller
    /// can detect it. Silence is safe today only because this call's matrix is temperature-independent
    /// and always converges; it stops being safe the moment a camera profile makes it oscillate.
    /// </summary>
    internal static (double TemperatureK, double Tint) ReadingFor(RawCameraColor camera)
    {
        var m = XyzToCamera(camera);
        ReadingFor(_ => m, AsShotGains(camera), out double k, out double tint, out _);
        return (k, tint);
    }
}
