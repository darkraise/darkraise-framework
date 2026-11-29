using System.Runtime.Intrinsics;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// The fused per-pixel develop program (spec §3.1). Stage order is pinned: into linear ProPhoto,
/// white balance and exposure in LINEAR, encode the transfer, tone, curves, HSL and presence DISPLAY-REFERRED, then
/// back to the document space. v0.22's DCP tone curve rides on the last linear moment that ordering
/// offers: with a profile active the curve runs on the LINEAR value and the document transfer encodes
/// its output, so nothing downstream moves.
/// <para>Internal, not public: <c>Compile</c> takes a <c>Matrix3</c>, which is internal, and C# forbids
/// a public signature over an internal type. Tests reach it through InternalsVisibleTo.</para>
/// </summary>
internal sealed class CompiledDevelopPlan
{
    private readonly bool _is16;
    private readonly Matrix3 _toWorking;
    private readonly Matrix3 _fromWorking;
    private readonly float _exposureScale;
    private readonly Matrix3? _whiteBalance;
    private readonly (float R, float G, float B)? _cameraGains;
    private readonly (double TemperatureK, double Tint)? _cameraNeutral;
    private readonly Matrix3? _cameraToWorking;
    private const int ToneLutSize = 1024;
    private readonly float[] _toneLut;

    // v0.30 curve stages, each null when its curve is identity so the row loop skips it outright; that
    // skip is what keeps every existing document rendering byte-for-byte as it did.
    private readonly float[]? _redCurveLut;
    private readonly float[]? _greenCurveLut;
    private readonly float[]? _blueCurveLut;
    private readonly float[]? _masterCurveLut;
    private readonly HslStage? _hsl;
    private readonly VignetteStage? _vignette;

    // 8192 intervals, matching TabulatedToneCurve.Samples so every table in the colour path is read at
    // the same resolution; BuildToneLut returns one more entry than that, the curve's value at 1.0.
    private const int ProfileToneCurveSamples = TabulatedToneCurve.Samples;
    private readonly float[]? _profileToneLut;

    // Resolved ONCE per compile, never per pixel: the HueSatMap blend allocates about 32 KB for a
    // real Adobe profile, which is nothing per compile and ruinous per sample.
    private readonly DcpColorTable? _hueSatMap;
    private readonly DcpColorTable? _lookTable;
    private readonly float _vibrance;
    private readonly float _saturation;
    private readonly bool _hasPresence;

    /// <summary>Test-only: evaluate the transfer from <see cref="Srgb"/> rather than the tables, so a
    /// reference plan can be compiled beside a tabled one and the two compared end to end. It is an
    /// immutable field on the instance rather than a global switch precisely so that compiling a
    /// reference plan cannot alter what any other plan, on any other thread, computes.</summary>
    private readonly bool _exactTransfer;

    public bool IsPassthrough { get; }
    public DevelopParameters Parameters { get; }
    public PixelDepth Depth { get; }
    public SharpeningPreview Preview => Spatial.Preview;

    /// <summary>The v0.35 neighbourhood controls. When <see cref="HasSpatial"/> is false every path
    /// renders through <see cref="ProcessRow(ReadOnlySpan{byte}, Span{byte})"/> exactly as v0.34 did.</summary>
    internal SpatialSettings Spatial { get; }

    internal bool HasSpatial => Spatial.Any;

    internal bool HasVignette => _vignette is not null;

    /// <summary>Test-only seam onto the compiled white-balance matrix, so its presence or absence can
    /// be asserted directly rather than inferred from pixels.</summary>
    internal Matrix3? WhiteBalanceMatrixForTests => _whiteBalance;

    /// <summary>Test-only seam onto the camera gains, so the As-Shot invariant can be asserted against
    /// the file's recorded multipliers directly rather than inferred from a rendered pixel -- the two
    /// paths differ by about 1.5e-4, far below what a probe can see.</summary>
    internal (float R, float G, float B)? CameraGainsForTests => _cameraGains;

    /// <summary>Test-only seam onto the profile's linear-light tone table, so "this profile carried no
    /// curve" can be asserted as the absence of a table rather than guessed at from a pixel that a
    /// gentle curve would leave almost where it was.</summary>
    internal float[]? ProfileToneLutForTests => _profileToneLut;

    /// <summary>Test-only seams onto the resolved tables, so "this source carries no table" can be
    /// asserted as an absence rather than guessed at from a pixel a gentle table would barely move.</summary>
    internal DcpColorTable? HueSatMapForTests => _hueSatMap;
    internal DcpColorTable? LookTableForTests => _lookTable;

    /// <summary>
    /// The illuminant this plan's camera colour was resolved at: the neutral read back through the
    /// active source's own matrices at As-Shot, and the slider's resolved pair otherwise. Null for a
    /// rendered source.
    ///
    /// <para>NOTHING IN src READS THIS. Spec §1.4 asked for one computation fed to both the renderer
    /// and the panel; what shipped is two. <c>DevelopState.CameraReading</c> solves the same fixed
    /// point again, through the same source and the same gains, so the two agree because
    /// <c>RawColorMath.ReadingFor</c> is a pure function of inputs that are identical on both sides --
    /// not because this value is the one being displayed. That is a weaker guarantee than a single
    /// computation would be, and it is the guarantee that actually holds today: the day either caller's
    /// inputs stop being identical, they will disagree with nothing to catch it. Wiring
    /// <c>CameraReading</c> to this value is v0.23 work; until then this is a compile-time record of
    /// the illuminant, kept because it is exactly what a test needs to assert the render was
    /// interpolated where it claims.</para>
    /// </summary>
    internal (double TemperatureK, double Tint)? CameraNeutral => _cameraNeutral;

    private CompiledDevelopPlan(
        DevelopParameters p,
        PixelDepth depth,
        Matrix3 toWorking,
        Matrix3 fromWorking,
        bool exactTransfer,
        CameraColorSource? camera,
        SharpeningPreview preview
    )
    {
        _exactTransfer = exactTransfer;
        Parameters = p;
        Depth = depth;
        _is16 = depth == PixelDepth.Unorm16;
        _toWorking = toWorking;
        _fromWorking = fromWorking;
        _exposureScale = System.MathF.Pow(2f, (float)p.Tone.ExposureEv);
        _whiteBalance = BuildWhiteBalance(p.WhiteBalance, camera);
        if (camera is { } source)
        {
            // Doc 15 §White balance duality, RAW half. As-Shot renders through the file's OWN recorded
            // multipliers -- never through the derived reading pushed back through the model, because a
            // rounding error in that inverse would change how every raw file opens. A profile changes
            // the MATRIX below and nothing here: the gains are the file's, whatever colour it is
            // rendered through.
            (float R, float G, float B) gains;
            double kelvin;
            double tint;
            if (p.WhiteBalance.Mode == WhiteBalanceMode.AsShot)
            {
                gains = RawColorMath.AsShotGains(source.Camera);
                // The only defensible illuminant for As-Shot is the file's own neutral read back
                // through the ACTIVE source's matrices: with a profile the rendering matrix is
                // interpolated at a temperature, and the recorded multipliers name one only through
                // this inverse. v0.21 recorded that non-convergence here reaches the display alone;
                // that was wrong, and RawColorMath.ReadingFor's cap policy is what makes it safe.
                RawColorMath.ReadingFor(source.XyzToCameraAt, gains, out kelvin, out tint, out _);
            }
            else
            {
                kelvin = p.WhiteBalance.ResolvedTemperatureK;
                tint = p.WhiteBalance.ResolvedTint;
                gains = RawColorMath.GainsFor(source.XyzToCameraAt(kelvin), kelvin, tint);
            }
            _cameraGains = gains;
            _cameraNeutral = (kelvin, tint);
            // Same three-hop shape RawColorMath.CameraToWorking composes, with the source standing in
            // for the embedded camera-to-XYZ matrix. The source returns BALANCED camera to XYZ, which
            // is what Transform needs: it has already multiplied the gains by the time it applies this.
            _cameraToWorking = Matrix3.ProPhotoToXyz.Inverse().Multiply(source.CameraToXyzAt(kelvin, gains));
        }
        if (camera is ProfileCameraColor profiled)
        {
            var lut = DcpToneCurve.BuildToneLut(profiled.Profile.ToneCurve, ProfileToneCurveSamples);
            _profileToneLut = lut.Length == 0 ? null : lut;
            // Blended at the SAME temperature the matrices were interpolated at, which is the
            // _cameraNeutral this constructor already resolved -- never a second, independently
            // derived one.
            _hueSatMap = profiled.Profile.HueSatMapAt(_cameraNeutral!.Value.TemperatureK);
            _lookTable = profiled.Profile.LookTable;
        }
        _toneLut = BuildToneRangeLut(p.Tone);
        _redCurveLut = ChannelCurveLut(p.ToneCurve.Red);
        _greenCurveLut = ChannelCurveLut(p.ToneCurve.Green);
        _blueCurveLut = ChannelCurveLut(p.ToneCurve.Blue);
        _masterCurveLut = ParametricCurve.BuildMaster(p.ToneCurve, ToneLutSize);
        _hsl = p.Hsl.IsIdentity ? null : new HslStage(p.Hsl);
        _vignette = p.Effects.IsIdentity ? null : new VignetteStage(p.Effects.Vignette);
        _vibrance = (float)p.Presence.Vibrance / 100f;
        _saturation = (float)p.Presence.Saturation / 100f;
        // Vibrance and saturation only: Clarity and Dehaze now live in PresenceSettings too, but they
        // run in the spatial stage, and either alone must not switch this per-pixel stage on.
        _hasPresence = p.Presence.Vibrance != 0 || p.Presence.Saturation != 0;
        Spatial = SpatialSettings.From(p, preview);
        // Camera colour is work the identity parameters do NOT describe: a raw capture at default
        // sliders still has to be neutralised and carried out of camera primaries. Copying its bytes
        // through would ship the sensor's own unbalanced dump as the picture.
        IsPassthrough = p.IsIdentity && camera is null;
    }

    public static CompiledDevelopPlan Compile(
        DevelopParameters parameters,
        PixelDepth depth,
        Matrix3 documentRgbToXyz,
        bool exactTransfer = false,
        CameraColorSource? camera = null,
        SharpeningPreview preview = SharpeningPreview.None
    )
    {
        parameters.Validate();
        // A switched-off section (spec §7.2) compiles as its defaults, here and nowhere else, so the
        // preview, the commit bake and the thumbnails cannot disagree about what "off" renders.
        parameters = parameters.WithoutDisabledSections();
        // Both matrices are D65-referenced (Matrix3.cs:80), so they compose without adaptation here.
        var toWorking = Matrix3.ProPhotoToXyz.Inverse().Multiply(documentRgbToXyz);
        var fromWorking = documentRgbToXyz.Inverse().Multiply(Matrix3.ProPhotoToXyz);
        return new CompiledDevelopPlan(parameters, depth, toWorking, fromWorking, exactTransfer, camera, preview);
    }

    /// <summary>
    /// The rendered-source half of doc 15's duality: a Bradford adaptation in the linear working space.
    ///
    /// <para>Null for a RAW source unconditionally. Its neutralisation IS the camera-space gains, and
    /// compiling an adaptation beside them would balance the picture twice -- the defect v0.20 shipped
    /// and fixed. Null for As-Shot on any source, which the row loop skips entirely.</para>
    /// </summary>
    private static Matrix3? BuildWhiteBalance(WhiteBalanceSettings wb, CameraColorSource? camera)
    {
        if (camera is not null || wb.Mode == WhiteBalanceMode.AsShot)
            return null;

        // The slider states the illuminant the scene was lit by; the correction adapts FROM that
        // illuminant TO the working space's D65 white. That is why a HIGHER temperature warms the
        // picture: a bluer stated illuminant needs a warmer correction.
        return WhiteBalanceMath.AdaptationFor(wb.ResolvedTemperatureK, wb.ResolvedTint);
    }

    public void ProcessRow(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        if (IsPassthrough)
        {
            source.CopyTo(destination);
            return;
        }
        ProcessRows(source, destination, null, 0, 0);
    }

    /// <summary>The vignette's mask for level-<paramref name="placement"/>.Level pixel
    /// (<paramref name="x"/>, <paramref name="y"/>), whose centre is full-resolution
    /// <c>(x + 0.5)·2^L</c>.</summary>
    internal float VignetteMask(in VignettePlacement placement, int x, int y)
    {
        double k = 1 << placement.Level;
        var p = placement.SourceToDocument.Transform(new PointD((x + 0.5) * k, (y + 0.5) * k));
        return _vignette!.Mask(p.X, p.Y, placement.Frame);
    }

    /// <summary><see cref="ProcessRow(ReadOnlySpan{byte}, Span{byte})"/> for a row that starts at
    /// level pixel (<paramref name="x0"/>, <paramref name="y"/>), so the vignette knows where each
    /// pixel is. Without a vignette it is exactly the positionless row loop.</summary>
    public void ProcessRow(ReadOnlySpan<byte> source, Span<byte> destination, in VignettePlacement placement, int x0, int y)
    {
        if (_vignette is null)
        {
            ProcessRow(source, destination);
            return;
        }
        ProcessRows(source, destination, placement, x0, y);
    }

    private const int RowChunk = 256;

    // The per-pixel loop's unpack and pack around the row forms, a chunk of pixels at a time. The unpack
    // divides by 255 and 65535 as the loop did; Depth8.ToUnit's reciprocal multiply would move some values.
    private void ProcessRows(ReadOnlySpan<byte> source, Span<byte> destination, VignettePlacement? placement, int x0, int y)
    {
        var s16 = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(source);
        var d16 = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(destination);
        int pixels = _is16 ? s16.Length / 4 : source.Length / 4;
        // Sized to the row, not to RowChunk: a one-pixel call must not zero four full-size buffers.
        int capacity = Math.Min(RowChunk, pixels);
        Span<float> r = stackalloc float[capacity];
        Span<float> g = stackalloc float[capacity];
        Span<float> b = stackalloc float[capacity];
        Span<float> mask = stackalloc float[capacity];
        for (int start = 0; start < pixels; start += RowChunk)
        {
            int n = Math.Min(RowChunk, pixels - start);
            var cr = r[..n];
            var cg = g[..n];
            var cb = b[..n];
            for (int k = 0; k < n; k++)
            {
                int i = (start + k) * 4;
                if (_is16)
                {
                    cb[k] = s16[i] / 65535f;
                    cg[k] = s16[i + 1] / 65535f;
                    cr[k] = s16[i + 2] / 65535f;
                }
                else
                {
                    cb[k] = source[i] / 255f;
                    cg[k] = source[i + 1] / 255f;
                    cr[k] = source[i + 2] / 255f;
                }
            }
            FrontRow(cr, cg, cb);
            if (placement is { } p)
                for (int k = 0; k < n; k++)
                    mask[k] = VignetteMask(p, x0 + start + k, y);
            BackRow(cr, cg, cb, placement is null ? ReadOnlySpan<float>.Empty : mask[..n]);
            for (int k = 0; k < n; k++)
            {
                int i = (start + k) * 4;
                if (_is16)
                {
                    d16[i] = Depth16.FromUnit(cb[k]);
                    d16[i + 1] = Depth16.FromUnit(cg[k]);
                    d16[i + 2] = Depth16.FromUnit(cr[k]);
                    d16[i + 3] = s16[i + 3];
                }
                else
                {
                    destination[i] = Depth8.FromUnit(cb[k]);
                    destination[i + 1] = Depth8.FromUnit(cg[k]);
                    destination[i + 2] = Depth8.FromUnit(cr[k]);
                    destination[i + 3] = source[i + 3];
                }
            }
        }
    }

    /// <summary>Test-only: the per-pixel row loop the row forms replaced, kept as the reference
    /// <see cref="ProcessRow(ReadOnlySpan{byte}, Span{byte})"/> is tested against.</summary>
    internal void ProcessRowReferenceForTests(
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        VignettePlacement? placement = null,
        int x0 = 0,
        int y = 0
    )
    {
        if (IsPassthrough)
        {
            source.CopyTo(destination);
            return;
        }
        bool vignetted = placement is not null && _vignette is not null;
        if (!_is16)
            for (int i = 0, x = x0; i < source.Length; i += 4, x++)
            {
                float b = source[i] / 255f,
                    g = source[i + 1] / 255f,
                    r = source[i + 2] / 255f;
                if (vignetted)
                {
                    Front(ref r, ref g, ref b);
                    Back(ref r, ref g, ref b, VignetteMask(placement!.Value, x, y));
                }
                else
                    Transform(ref r, ref g, ref b);
                destination[i] = Depth8.FromUnit(b);
                destination[i + 1] = Depth8.FromUnit(g);
                destination[i + 2] = Depth8.FromUnit(r);
                destination[i + 3] = source[i + 3];
            }
        else
        {
            var s = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(source);
            var d = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(destination);
            for (int i = 0, x = x0; i < s.Length; i += 4, x++)
            {
                float b = s[i] / 65535f,
                    g = s[i + 1] / 65535f,
                    r = s[i + 2] / 65535f;
                if (vignetted)
                {
                    Front(ref r, ref g, ref b);
                    Back(ref r, ref g, ref b, VignetteMask(placement!.Value, x, y));
                }
                else
                    Transform(ref r, ref g, ref b);
                d[i] = Depth16.FromUnit(b);
                d[i + 1] = Depth16.FromUnit(g);
                d[i + 2] = Depth16.FromUnit(r);
                d[i + 3] = s[i + 3];
            }
        }
    }

    private float Decode(float e) => _exactTransfer ? Srgb.Decode(e) : SrgbTransfer.Decode(e);

    private float Encode(float l) => _exactTransfer ? Srgb.Encode(l) : SrgbTransfer.Encode(l);

    /// <summary>
    /// Stage 4: the profile's tone curve on the LINEAR value where there is one, then the document
    /// transfer either way.
    ///
    /// <para>The curve runs BEFORE the encode, never in place of it. DNG tag <c>0xC6FC</c>
    /// <c>ProfileToneCurve</c> is defined over values "in linear gamma" -- linear in, linear out --
    /// and Adobe's renderer applies the output colour space's transfer afterwards. v0.22 shipped the
    /// substitution instead, on spec §3.4's instruction, and it crushed everything below linear 0.05:
    /// a real profile curve has a near-unit slope through its toe, so reading it as though it were
    /// already display-encoded darkened exactly the tones an encode exists to lift. See spec §3.4 and
    /// <c>docs/v0.22-deferred-findings.md</c>.</para>
    ///
    /// <para>⚠ DORMANT ON THE SHIPPED CORPUS. Adobe Standard profiles for this body carry no
    /// <c>ProfileToneCurve</c> tag at all, so this branch NOT being taken is the normal case rather
    /// than an edge one -- <c>DcpReaderTests.AProfileWithoutAToneCurve_CarriesAnEmptyOne</c> and
    /// <c>CompiledDevelopPlanTests.TheShippedProfile_CarriesNoToneCurve_AndKeepsTheDocumentTransfer</c>
    /// pin that fact from both ends. Adobe's own renderer substitutes a DEFAULT base curve where a
    /// profile omits the tag -- the DNG SDK publishes it in <c>dng_render.cpp</c> as
    /// <c>dng_tone_curve_acr3_default</c>, selected whenever the profile has no valid
    /// <c>ProfileToneCurve</c>, under Adobe's SDK licence rather than the GPL. This version does not
    /// apply it; whether to is a v0.26 decision, recorded in <c>docs/v0.25-deferred-findings.md</c>
    /// finding 5. Until it is made, a render of a curveless profile differs from Lightroom's most
    /// visibly in CONTRAST, not colour.</para>
    ///
    /// <para>APPROXIMATION, named rather than hidden: Adobe applies the curve hue-preservingly
    /// (<c>RefBaselineRGBTone</c>, which drives the curve off the channel extremes and carries the
    /// other two along) where this applies it per channel, which desaturates a strong colour the curve
    /// lifts. It is a first approximation on the right stage, not Adobe's exact operator; the HueSatMap
    /// this release also leaves unread is the larger of the two gaps.</para>
    ///
    /// <para>The curve touches stage 4 alone. Stage 7's <c>Decode</c> and final <c>Encode</c> stay the
    /// DOCUMENT's transfer -- the file being written is sRGB whatever profile the picture was rendered
    /// through -- and applying the curve there as well would push the picture through it twice.</para>
    /// </summary>
    private float EncodeToDisplay(float l) => _profileToneLut is { } lut ? Encode(SampleProfileLut(lut, l)) : Encode(l);

    // Clamped, not extrapolated, for the same reason SampleToneLut is: a strong +EV pixel arrives well
    // above 1.0 and saturates at the curve's white-point response rather than running off its knots.
    //
    // ⚠ DIVERGENCE, deliberately left standing and REACHABLE by any curve-bearing profile:
    // SrgbTransfer.Encode has no upper clamp, so the no-curve branch carries a pixel above 1.0 into
    // the display-referred stages and they get a chance to bring it back, while a curve discards that
    // headroom at the table's edge. Extrapolating a spline fitted to 128 knots past its last knot is
    // the worse of the two failures, so the clamp stays until there is a measured highlight-recovery
    // requirement to shape it against. Carried as a named item in docs/v0.22-deferred-findings.md.
    private static float SampleProfileLut(float[] lut, float v)
    {
        float x = System.Math.Clamp(v, 0f, 1f) * ProfileToneCurveSamples;
        int i = (int)x;
        if (i >= ProfileToneCurveSamples)
            return lut[ProfileToneCurveSamples];
        return lut[i] + (lut[i + 1] - lut[i]) * (x - i);
    }

    private void Transform(ref float r, ref float g, ref float b) => Transform(ref r, ref g, ref b, out _, out _, out _);

    /// <summary>
    /// Test-only overload of <see cref="Transform(ref float, ref float, ref float)"/> that also hands
    /// back the working-space value immediately before <see cref="EncodeToDisplay"/>, via
    /// <paramref name="preEncodeR"/>/<paramref name="preEncodeG"/>/<paramref name="preEncodeB"/>
    /// -- the seam D53's headroom claim needs, since the display-referred clamp a few lines below
    /// would otherwise erase the very headroom the assertion is about before a full render could see
    /// it. Returned through <c>out</c> parameters rather than a field: <c>ProcessRow</c> can run
    /// concurrently across tiles on ONE shared compiled plan (<c>RenderDirector</c>'s parallel
    /// composite), and a field written on every pixel would be a data race the production path has no
    /// other reason to pay for. The three-parameter overload above discards them, so the hot path pays
    /// only for three extra stack stores.
    /// </summary>
    private void Transform(
        ref float r,
        ref float g,
        ref float b,
        out float preEncodeR,
        out float preEncodeG,
        out float preEncodeB
    )
    {
        Front(ref r, ref g, ref b);
        Back(ref r, ref g, ref b, 0f, out preEncodeR, out preEncodeG, out preEncodeB);
    }

    /// <summary>
    /// Steps 1-3: the source pixel into linear ProPhoto, through white balance, exposure and the
    /// LookTable. The v0.35 spatial stage runs between this and
    /// <see cref="Back(ref float, ref float, ref float)"/> (D104), on values that are still scene-linear and
    /// unclamped.
    /// </summary>
    internal void Front(ref float r, ref float g, ref float b)
    {
        // 1. into the linear ProPhoto working space. A raw source REPLACES this step rather than
        // following it: its pixels are already linear camera-space samples, so the sRGB decode would
        // apply a transfer they never had, and _toWorking is the document's primaries, not the
        // camera's. The gains and the camera matrix stand in for both.
        float wr,
            wg,
            wb;
        if (_cameraGains is { } gains && _cameraToWorking is { } cameraToWorking)
        {
            wr = r * gains.R;
            wg = g * gains.G;
            wb = b * gains.B;
            cameraToWorking.Apply(wr, wg, wb, out wr, out wg, out wb);

            // D54. The pin is not a tidy-up: HSV over a negative channel silently CHANGES HUE,
            // and stage 4's Math.Max below would have zeroed these channels anyway, so pinning
            // here is byte-identical for every pixel that meets no table while making saturation
            // <= 1 true by construction for every pixel that does. It runs for every camera pixel,
            // not only ahead of a HueSatMap: a profile may carry a LookTable alone, and nothing
            // between here and that table would pin the pixel for it -- BuildWhiteBalance returns
            // null for a camera source, and the exposure scale is positive.
            wr = ColorRows.MaxScalar(0f, wr);
            wg = ColorRows.MaxScalar(0f, wg);
            wb = ColorRows.MaxScalar(0f, wb);

            if (_hueSatMap is { } hueSatMap)
                hueSatMap.Apply(ref wr, ref wg, ref wb);
        }
        else
        {
            // v0.18 LIMIT (Ruling 3): the transfer is still assumed sRGB - it is now evaluated from a
            // table rather than a pow, which moves the result by at most a 16-bit LSB. Documents
            // default to sRGB across the shipped app; an Adobe RGB or P3 document decodes slightly
            // wrong here. v0.19's DCP work forces a real transfer abstraction onto ColorProfile and
            // this becomes a query.
            float lr = Decode(r),
                lg = Decode(g),
                lb = Decode(b);
            _toWorking.Apply(lr, lg, lb, out wr, out wg, out wb);
        }

        // 2-3. white balance and exposure, both LINEAR operations (spec §3.1)
        ApplyWhiteBalanceLinear(ref wr, ref wg, ref wb);
        wr *= _exposureScale;
        wg *= _exposureScale;
        wb *= _exposureScale;

        // The specification places the look table "after any exposure compensation and/or fill light
        // stages, but before any tone curve stage" -- and EncodeToDisplay below is where the profile
        // tone curve runs. Channels are non-negative here on the only path that carries a table:
        // the D54 pin above runs for every camera pixel whether or not a HueSatMap is present,
        // ApplyWhiteBalanceLinear is a no-op for a camera source, and the exposure scale is positive.
        if (_lookTable is { } lookTable)
            lookTable.Apply(ref wr, ref wg, ref wb);

        r = wr;
        g = wg;
        b = wb;
    }

    /// <summary><see cref="Front"/> over a row of planar pixels, in place.</summary>
    internal void FrontRow(Span<float> r, Span<float> g, Span<float> b) => FrontRow(r, g, b, SimdSupport.Detected);

    // Every stage is pointwise, so running each block of eight (or four) pixels through the stages in Front's
    // order gives every pixel Front's operations in Front's order; `width` exists so the checks can compare
    // the widths. The pixels after the last whole block take Front itself.
    internal void FrontRow(Span<float> r, Span<float> g, Span<float> b, SimdWidth width)
    {
        int n = r.Length;
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i + ColorRows.Lanes <= n; i += ColorRows.Lanes)
            {
                var vr = ColorRows.Load(r, i);
                var vg = ColorRows.Load(g, i);
                var vb = ColorRows.Load(b, i);
                FrontLanes(ref vr, ref vg, ref vb);
                ColorRows.Store(vr, r, i);
                ColorRows.Store(vg, g, i);
                ColorRows.Store(vb, b, i);
            }
        }
        else if (width == SimdWidth.V128)
        {
            for (; i + ColorRows.Lanes128 <= n; i += ColorRows.Lanes128)
            {
                var vr = ColorRows.Load128(r, i);
                var vg = ColorRows.Load128(g, i);
                var vb = ColorRows.Load128(b, i);
                FrontLanes(ref vr, ref vg, ref vb);
                ColorRows.Store(vr, r, i);
                ColorRows.Store(vg, g, i);
                ColorRows.Store(vb, b, i);
            }
        }
        for (; i < n; i++)
            Front(ref r[i], ref g[i], ref b[i]);
    }

    private void FrontLanes(ref Vector256<float> r, ref Vector256<float> g, ref Vector256<float> b)
    {
        Vector256<float> wr,
            wg,
            wb;
        if (_cameraGains is { } gains && _cameraToWorking is { } cameraToWorking)
        {
            cameraToWorking.Apply(
                r * Vector256.Create(gains.R),
                g * Vector256.Create(gains.G),
                b * Vector256.Create(gains.B),
                out wr,
                out wg,
                out wb
            );
            wr = ColorRows.Max(Vector256<float>.Zero, wr);
            wg = ColorRows.Max(Vector256<float>.Zero, wg);
            wb = ColorRows.Max(Vector256<float>.Zero, wb);
            if (_hueSatMap is { } hueSatMap)
                PerPixel(hueSatMap, ref wr, ref wg, ref wb);
        }
        else
        {
            _toWorking.Apply(DecodeLanes(r), DecodeLanes(g), DecodeLanes(b), out wr, out wg, out wb);
        }

        if (_whiteBalance is { } whiteBalance)
            whiteBalance.Apply(wr, wg, wb, out wr, out wg, out wb);
        var exposure = Vector256.Create(_exposureScale);
        wr *= exposure;
        wg *= exposure;
        wb *= exposure;

        if (_lookTable is { } lookTable)
            PerPixel(lookTable, ref wr, ref wg, ref wb);

        r = wr;
        g = wg;
        b = wb;
    }

    private Vector256<float> DecodeLanes(Vector256<float> e) =>
        _exactTransfer ? ColorRows.PerLane(e, Srgb.Decode) : ColorRows.Decode(e);

    private Vector256<float> EncodeLanes(Vector256<float> l) =>
        _exactTransfer ? ColorRows.PerLane(l, Srgb.Encode) : ColorRows.Encode(l);

    // The DCP tables stay scalar, conservatively: the eight lanes go out to scalars and come back.
    private static void PerPixel(DcpColorTable table, ref Vector256<float> r, ref Vector256<float> g, ref Vector256<float> b)
    {
        Span<float> lanes = stackalloc float[3 * ColorRows.Lanes];
        Spill(r, g, b, lanes);
        for (int k = 0; k < ColorRows.Lanes; k++)
            table.Apply(ref lanes[k], ref lanes[ColorRows.Lanes + k], ref lanes[2 * ColorRows.Lanes + k]);
        Reload(lanes, out r, out g, out b);
    }

    private static void Spill(Vector256<float> r, Vector256<float> g, Vector256<float> b, Span<float> lanes)
    {
        r.CopyTo(lanes);
        g.CopyTo(lanes[ColorRows.Lanes..]);
        b.CopyTo(lanes[(2 * ColorRows.Lanes)..]);
    }

    private static void Reload(ReadOnlySpan<float> lanes, out Vector256<float> r, out Vector256<float> g, out Vector256<float> b)
    {
        r = ColorRows.Load(lanes, 0);
        g = ColorRows.Load(lanes, ColorRows.Lanes);
        b = ColorRows.Load(lanes, 2 * ColorRows.Lanes);
    }

    private void FrontLanes(ref Vector128<float> r, ref Vector128<float> g, ref Vector128<float> b)
    {
        Vector128<float> wr,
            wg,
            wb;
        if (_cameraGains is { } gains && _cameraToWorking is { } cameraToWorking)
        {
            cameraToWorking.Apply(
                r * Vector128.Create(gains.R),
                g * Vector128.Create(gains.G),
                b * Vector128.Create(gains.B),
                out wr,
                out wg,
                out wb
            );
            wr = ColorRows.Max(Vector128<float>.Zero, wr);
            wg = ColorRows.Max(Vector128<float>.Zero, wg);
            wb = ColorRows.Max(Vector128<float>.Zero, wb);
            if (_hueSatMap is { } hueSatMap)
                PerPixel(hueSatMap, ref wr, ref wg, ref wb);
        }
        else
        {
            _toWorking.Apply(DecodeLanes(r), DecodeLanes(g), DecodeLanes(b), out wr, out wg, out wb);
        }

        if (_whiteBalance is { } whiteBalance)
            whiteBalance.Apply(wr, wg, wb, out wr, out wg, out wb);
        var exposure = Vector128.Create(_exposureScale);
        wr *= exposure;
        wg *= exposure;
        wb *= exposure;

        if (_lookTable is { } lookTable)
            PerPixel(lookTable, ref wr, ref wg, ref wb);

        r = wr;
        g = wg;
        b = wb;
    }

    private Vector128<float> DecodeLanes(Vector128<float> e) =>
        _exactTransfer ? ColorRows.PerLane(e, Srgb.Decode) : ColorRows.Decode(e);

    private Vector128<float> EncodeLanes(Vector128<float> l) =>
        _exactTransfer ? ColorRows.PerLane(l, Srgb.Encode) : ColorRows.Encode(l);

    private static void PerPixel(DcpColorTable table, ref Vector128<float> r, ref Vector128<float> g, ref Vector128<float> b)
    {
        Span<float> lanes = stackalloc float[3 * ColorRows.Lanes128];
        Spill(r, g, b, lanes);
        for (int k = 0; k < ColorRows.Lanes128; k++)
            table.Apply(ref lanes[k], ref lanes[ColorRows.Lanes128 + k], ref lanes[2 * ColorRows.Lanes128 + k]);
        Reload(lanes, out r, out g, out b);
    }

    private static void Spill(Vector128<float> r, Vector128<float> g, Vector128<float> b, Span<float> lanes)
    {
        r.CopyTo(lanes);
        g.CopyTo(lanes[ColorRows.Lanes128..]);
        b.CopyTo(lanes[(2 * ColorRows.Lanes128)..]);
    }

    private static void Reload(ReadOnlySpan<float> lanes, out Vector128<float> r, out Vector128<float> g, out Vector128<float> b)
    {
        r = ColorRows.Load128(lanes, 0);
        g = ColorRows.Load128(lanes, ColorRows.Lanes128);
        b = ColorRows.Load128(lanes, 2 * ColorRows.Lanes128);
    }

    /// <summary>Steps 4-7: the clamp at zero and the encode, the display-referred stages, and the
    /// conversion to the document space, ending in the [0, 1] clamp.</summary>
    internal void Back(ref float r, ref float g, ref float b) => Back(ref r, ref g, ref b, 0f, out _, out _, out _);

    /// <summary>Steps 4-7 with the vignette as the last display-referred stage (D118).</summary>
    internal void Back(ref float r, ref float g, ref float b, float vignetteMask) =>
        Back(ref r, ref g, ref b, vignetteMask, out _, out _, out _);

    private void Back(
        ref float r,
        ref float g,
        ref float b,
        float vignetteMask,
        out float preEncodeR,
        out float preEncodeG,
        out float preEncodeB
    )
    {
        // 4. encode the transfer: from here down the pipeline is display-referred
        preEncodeR = ColorRows.MaxScalar(0f, r);
        preEncodeG = ColorRows.MaxScalar(0f, g);
        preEncodeB = ColorRows.MaxScalar(0f, b);
        float dr = EncodeToDisplay(preEncodeR),
            dg = EncodeToDisplay(preEncodeG),
            db = EncodeToDisplay(preEncodeB);

        // 5-6. Task 4 inserts the tone-range and presence stages exactly here.
        ApplyDisplayReferredStages(ref dr, ref dg, ref db);
        if (_vignette is { } vignette && vignetteMask > 0)
            ApplyVignette(vignette, ref dr, ref dg, ref db, vignetteMask);

        // 7. back out to the document working space
        float br = Decode(dr),
            bg = Decode(dg),
            bb = Decode(db);
        _fromWorking.Apply(br, bg, bb, out float or_, out float og, out float ob);
        r = System.Math.Clamp(Encode(ColorRows.MaxScalar(0f, or_)), 0f, 1f);
        g = System.Math.Clamp(Encode(ColorRows.MaxScalar(0f, og)), 0f, 1f);
        b = System.Math.Clamp(Encode(ColorRows.MaxScalar(0f, ob)), 0f, 1f);
    }

    /// <summary><see cref="Back(ref float, ref float, ref float, float)"/> over a row of planar pixels, in
    /// place, pixel i taking <paramref name="vignetteMask"/>[i]; an empty mask means no vignette.</summary>
    internal void BackRow(Span<float> r, Span<float> g, Span<float> b, ReadOnlySpan<float> vignetteMask) =>
        BackRow(r, g, b, vignetteMask, SimdSupport.Detected);

    // As FrontRow: each stage runs on eight (or four) lanes in Back's order, and the stages that stay scalar
    // (HSL, the profile's tone table, the vignette) run lane by lane between the vectorised ones.
    internal void BackRow(Span<float> r, Span<float> g, Span<float> b, ReadOnlySpan<float> vignetteMask, SimdWidth width)
    {
        int n = r.Length;
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i + ColorRows.Lanes <= n; i += ColorRows.Lanes)
            {
                var vr = ColorRows.Load(r, i);
                var vg = ColorRows.Load(g, i);
                var vb = ColorRows.Load(b, i);
                BackLanes(ref vr, ref vg, ref vb, vignetteMask.IsEmpty ? default : vignetteMask.Slice(i, ColorRows.Lanes));
                ColorRows.Store(vr, r, i);
                ColorRows.Store(vg, g, i);
                ColorRows.Store(vb, b, i);
            }
        }
        else if (width == SimdWidth.V128)
        {
            for (; i + ColorRows.Lanes128 <= n; i += ColorRows.Lanes128)
            {
                var vr = ColorRows.Load128(r, i);
                var vg = ColorRows.Load128(g, i);
                var vb = ColorRows.Load128(b, i);
                BackLanes(ref vr, ref vg, ref vb, vignetteMask.IsEmpty ? default : vignetteMask.Slice(i, ColorRows.Lanes128));
                ColorRows.Store(vr, r, i);
                ColorRows.Store(vg, g, i);
                ColorRows.Store(vb, b, i);
            }
        }
        for (; i < n; i++)
            Back(ref r[i], ref g[i], ref b[i], vignetteMask.IsEmpty ? 0f : vignetteMask[i]);
    }

    private void BackLanes(ref Vector256<float> r, ref Vector256<float> g, ref Vector256<float> b, ReadOnlySpan<float> mask)
    {
        var zero = Vector256<float>.Zero;
        var one = Vector256.Create(1f);
        var dr = EncodeToDisplayLanes(ColorRows.Max(zero, r));
        var dg = EncodeToDisplayLanes(ColorRows.Max(zero, g));
        var db = EncodeToDisplayLanes(ColorRows.Max(zero, b));

        ToneLanes(ref dr, ref dg, ref db);
        if (_redCurveLut is { } redCurve)
            dr = ColorRows.SampleUnitLut(redCurve, dr);
        if (_greenCurveLut is { } greenCurve)
            dg = ColorRows.SampleUnitLut(greenCurve, dg);
        if (_blueCurveLut is { } blueCurve)
            db = ColorRows.SampleUnitLut(blueCurve, db);
        if (_masterCurveLut is { } master)
        {
            dr = ColorRows.SampleUnitLut(master, dr);
            dg = ColorRows.SampleUnitLut(master, dg);
            db = ColorRows.SampleUnitLut(master, db);
        }
        if (_hsl is { } hsl)
            PerPixel(hsl, ref dr, ref dg, ref db);
        if (_hasPresence)
            PresenceLanes(ref dr, ref dg, ref db);
        if (_vignette is { } vignette && !mask.IsEmpty)
            VignetteLanes(vignette, ref dr, ref dg, ref db, mask);

        _fromWorking.Apply(DecodeLanes(dr), DecodeLanes(dg), DecodeLanes(db), out var or_, out var og, out var ob);
        r = ColorRows.Clamp(EncodeLanes(ColorRows.Max(zero, or_)), zero, one);
        g = ColorRows.Clamp(EncodeLanes(ColorRows.Max(zero, og)), zero, one);
        b = ColorRows.Clamp(EncodeLanes(ColorRows.Max(zero, ob)), zero, one);
    }

    private Vector256<float> EncodeToDisplayLanes(Vector256<float> l)
    {
        if (_profileToneLut is null)
            return EncodeLanes(l);
        Span<float> lanes = stackalloc float[ColorRows.Lanes];
        l.CopyTo(lanes);
        for (int k = 0; k < ColorRows.Lanes; k++)
            lanes[k] = EncodeToDisplay(lanes[k]);
        return ColorRows.Load(lanes, 0);
    }

    // ApplyDisplayReferredStages' tone stage: both arms of its luma branch, selected per lane, then the clamp.
    // SampleUnitLut over the 1024-entry tone table is SampleToneLut, operation for operation.
    private void ToneLanes(ref Vector256<float> r, ref Vector256<float> g, ref Vector256<float> b)
    {
        var zero = Vector256<float>.Zero;
        var one = Vector256.Create(1f);
        var luma = Luma601(r, g, b);
        var scale = ColorRows.SampleUnitLut(_toneLut, luma) / luma;
        var lifted = Vector256.Create(SampleToneLut(0f));
        var bright = Vector256.GreaterThan(luma, Vector256.Create(1e-6f));
        r = ColorRows.Clamp(Vector256.ConditionalSelect(bright, r * scale, r + lifted), zero, one);
        g = ColorRows.Clamp(Vector256.ConditionalSelect(bright, g * scale, g + lifted), zero, one);
        b = ColorRows.Clamp(Vector256.ConditionalSelect(bright, b * scale, b + lifted), zero, one);
    }

    private void PresenceLanes(ref Vector256<float> r, ref Vector256<float> g, ref Vector256<float> b)
    {
        var zero = Vector256<float>.Zero;
        var one = Vector256.Create(1f);
        var mx = ColorRows.Max(r, ColorRows.Max(g, b));
        var mn = ColorRows.Min(r, ColorRows.Min(g, b));
        var sat = Vector256.ConditionalSelect(Vector256.LessThanOrEqual(mx, zero), zero, (mx - mn) / mx);
        var boost = Vector256.Create(_saturation) + Vector256.Create(_vibrance) * (one - sat);
        boost = ColorRows.Max(Vector256.Create(-1f), boost);
        var pl = Luma601(r, g, b);
        r = ColorRows.Clamp(pl + (r - pl) * (one + boost), zero, one);
        g = ColorRows.Clamp(pl + (g - pl) * (one + boost), zero, one);
        b = ColorRows.Clamp(pl + (b - pl) * (one + boost), zero, one);
    }

    private static Vector256<float> Luma601(Vector256<float> r, Vector256<float> g, Vector256<float> b) =>
        Vector256.Create(0.299f) * r + Vector256.Create(0.587f) * g + Vector256.Create(0.114f) * b;

    private void VignetteLanes(
        VignetteStage vignette,
        ref Vector256<float> r,
        ref Vector256<float> g,
        ref Vector256<float> b,
        ReadOnlySpan<float> mask
    )
    {
        Span<float> lanes = stackalloc float[3 * ColorRows.Lanes];
        Spill(r, g, b, lanes);
        for (int k = 0; k < ColorRows.Lanes; k++)
            if (mask[k] > 0)
                ApplyVignette(
                    vignette,
                    ref lanes[k],
                    ref lanes[ColorRows.Lanes + k],
                    ref lanes[2 * ColorRows.Lanes + k],
                    mask[k]
                );
        Reload(lanes, out r, out g, out b);
    }

    // HSL calls Cos, Sin, Sqrt and Pow per pixel, which .NET's vector maths does not promise to match.
    private static void PerPixel(HslStage hsl, ref Vector256<float> r, ref Vector256<float> g, ref Vector256<float> b)
    {
        Span<float> lanes = stackalloc float[3 * ColorRows.Lanes];
        Spill(r, g, b, lanes);
        for (int k = 0; k < ColorRows.Lanes; k++)
            hsl.Apply(ref lanes[k], ref lanes[ColorRows.Lanes + k], ref lanes[2 * ColorRows.Lanes + k]);
        Reload(lanes, out r, out g, out b);
    }

    private void BackLanes(ref Vector128<float> r, ref Vector128<float> g, ref Vector128<float> b, ReadOnlySpan<float> mask)
    {
        var zero = Vector128<float>.Zero;
        var one = Vector128.Create(1f);
        var dr = EncodeToDisplayLanes(ColorRows.Max(zero, r));
        var dg = EncodeToDisplayLanes(ColorRows.Max(zero, g));
        var db = EncodeToDisplayLanes(ColorRows.Max(zero, b));

        ToneLanes(ref dr, ref dg, ref db);
        if (_redCurveLut is { } redCurve)
            dr = ColorRows.SampleUnitLut(redCurve, dr);
        if (_greenCurveLut is { } greenCurve)
            dg = ColorRows.SampleUnitLut(greenCurve, dg);
        if (_blueCurveLut is { } blueCurve)
            db = ColorRows.SampleUnitLut(blueCurve, db);
        if (_masterCurveLut is { } master)
        {
            dr = ColorRows.SampleUnitLut(master, dr);
            dg = ColorRows.SampleUnitLut(master, dg);
            db = ColorRows.SampleUnitLut(master, db);
        }
        if (_hsl is { } hsl)
            PerPixel(hsl, ref dr, ref dg, ref db);
        if (_hasPresence)
            PresenceLanes(ref dr, ref dg, ref db);
        if (_vignette is { } vignette && !mask.IsEmpty)
            VignetteLanes(vignette, ref dr, ref dg, ref db, mask);

        _fromWorking.Apply(DecodeLanes(dr), DecodeLanes(dg), DecodeLanes(db), out var or_, out var og, out var ob);
        r = ColorRows.Clamp(EncodeLanes(ColorRows.Max(zero, or_)), zero, one);
        g = ColorRows.Clamp(EncodeLanes(ColorRows.Max(zero, og)), zero, one);
        b = ColorRows.Clamp(EncodeLanes(ColorRows.Max(zero, ob)), zero, one);
    }

    private Vector128<float> EncodeToDisplayLanes(Vector128<float> l)
    {
        if (_profileToneLut is null)
            return EncodeLanes(l);
        Span<float> lanes = stackalloc float[ColorRows.Lanes128];
        l.CopyTo(lanes);
        for (int k = 0; k < ColorRows.Lanes128; k++)
            lanes[k] = EncodeToDisplay(lanes[k]);
        return ColorRows.Load128(lanes, 0);
    }

    private void ToneLanes(ref Vector128<float> r, ref Vector128<float> g, ref Vector128<float> b)
    {
        var zero = Vector128<float>.Zero;
        var one = Vector128.Create(1f);
        var luma = Luma601(r, g, b);
        var scale = ColorRows.SampleUnitLut(_toneLut, luma) / luma;
        var lifted = Vector128.Create(SampleToneLut(0f));
        var bright = Vector128.GreaterThan(luma, Vector128.Create(1e-6f));
        r = ColorRows.Clamp(Vector128.ConditionalSelect(bright, r * scale, r + lifted), zero, one);
        g = ColorRows.Clamp(Vector128.ConditionalSelect(bright, g * scale, g + lifted), zero, one);
        b = ColorRows.Clamp(Vector128.ConditionalSelect(bright, b * scale, b + lifted), zero, one);
    }

    private void PresenceLanes(ref Vector128<float> r, ref Vector128<float> g, ref Vector128<float> b)
    {
        var zero = Vector128<float>.Zero;
        var one = Vector128.Create(1f);
        var mx = ColorRows.Max(r, ColorRows.Max(g, b));
        var mn = ColorRows.Min(r, ColorRows.Min(g, b));
        var sat = Vector128.ConditionalSelect(Vector128.LessThanOrEqual(mx, zero), zero, (mx - mn) / mx);
        var boost = Vector128.Create(_saturation) + Vector128.Create(_vibrance) * (one - sat);
        boost = ColorRows.Max(Vector128.Create(-1f), boost);
        var pl = Luma601(r, g, b);
        r = ColorRows.Clamp(pl + (r - pl) * (one + boost), zero, one);
        g = ColorRows.Clamp(pl + (g - pl) * (one + boost), zero, one);
        b = ColorRows.Clamp(pl + (b - pl) * (one + boost), zero, one);
    }

    private static Vector128<float> Luma601(Vector128<float> r, Vector128<float> g, Vector128<float> b) =>
        Vector128.Create(0.299f) * r + Vector128.Create(0.587f) * g + Vector128.Create(0.114f) * b;

    private void VignetteLanes(
        VignetteStage vignette,
        ref Vector128<float> r,
        ref Vector128<float> g,
        ref Vector128<float> b,
        ReadOnlySpan<float> mask
    )
    {
        Span<float> lanes = stackalloc float[3 * ColorRows.Lanes128];
        Spill(r, g, b, lanes);
        for (int k = 0; k < ColorRows.Lanes128; k++)
            if (mask[k] > 0)
                ApplyVignette(
                    vignette,
                    ref lanes[k],
                    ref lanes[ColorRows.Lanes128 + k],
                    ref lanes[2 * ColorRows.Lanes128 + k],
                    mask[k]
                );
        Reload(lanes, out r, out g, out b);
    }

    private static void PerPixel(HslStage hsl, ref Vector128<float> r, ref Vector128<float> g, ref Vector128<float> b)
    {
        Span<float> lanes = stackalloc float[3 * ColorRows.Lanes128];
        Spill(r, g, b, lanes);
        for (int k = 0; k < ColorRows.Lanes128; k++)
            hsl.Apply(ref lanes[k], ref lanes[ColorRows.Lanes128 + k], ref lanes[2 * ColorRows.Lanes128 + k]);
        Reload(lanes, out r, out g, out b);
    }

    private void ApplyVignette(VignetteStage v, ref float dr, ref float dg, ref float db, float mask)
    {
        if (v.Amount < 0)
        {
            float gain = 1 + v.Amount * mask;
            float luma = WorkingLuma.Of(dr, dg, db);
            float protect = v.Highlights * (float)VignetteStage.SmoothStep(0.6, 1.0, luma);
            gain += (1 - gain) * protect;
            dr = Encode(Decode(dr) * gain);
            dg = Encode(Decode(dg) * gain);
            db = Encode(Decode(db) * gain);
            return;
        }
        float lift = v.Amount * mask;
        dr += (1 - dr) * lift;
        dg += (1 - dg) * lift;
        db += (1 - db) * lift;
    }

    /// <summary>Test-only: <see cref="Transform(ref float, ref float, ref float)"/> for one pixel, exposing the
    /// working-space value immediately before <see cref="EncodeToDisplay"/> instead of only the final encoded result.
    /// See the six-parameter <see cref="Transform(ref float, ref float, ref float, out float, out
    /// float, out float)"/> overload's doc comment for why this is a method rather than a field.</summary>
    internal (float R, float G, float B) TransformBeforeEncodeForTests(float r, float g, float b)
    {
        Transform(ref r, ref g, ref b, out float preR, out float preG, out float preB);
        return (preR, preG, preB);
    }

    private void ApplyWhiteBalanceLinear(ref float r, ref float g, ref float b)
    {
        // AsShot on a RENDERED source means "leave it alone" - there is no camera neutral to
        // honour. Custom mode is a real Bradford adaptation in linear working space (spec 3.1 step 2).
        if (_whiteBalance is not { } wb)
            return;
        wb.Apply(r, g, b, out r, out g, out b);
    }

    // The five tone-range sliders fuse into ONE 1-D transfer over the luminance basis, sampled per
    // pixel and reapplied chroma-preserving. Building it once per compile is what keeps the per-pixel
    // cost at a lerp regardless of how many sliders are non-zero.
    private static float[] BuildToneRangeLut(ToneSettings t)
    {
        var lut = new float[ToneLutSize];
        float contrast = (float)t.Contrast / 100f;
        float highlights = (float)t.Highlights / 100f;
        float shadows = (float)t.Shadows / 100f;
        float whites = (float)t.Whites / 100f;
        float blacks = (float)t.Blacks / 100f;

        for (int i = 0; i < ToneLutSize; i++)
        {
            float v = i / (float)(ToneLutSize - 1);
            float o = v;

            // Tonal lobes, the FunctionalAdjustment.Shift pattern (Adjustments/FunctionalAdjustment.cs:159):
            // shadow weight peaks at black, highlight weight at white, midtone weight is the remainder.
            float wS = (1f - v) * (1f - v);
            float wH = v * v;

            // Shadows/highlights ride their own lobe; blacks and whites bite hardest at the extremes,
            // which is the squared lobe again rather than a new shape.
            o += shadows * wS * 0.5f;
            o += highlights * wH * 0.5f;
            o += blacks * wS * wS * 0.5f;
            o += whites * wH * wH * 0.5f;

            // RULING 10. The lobe terms above can push o outside [0,1], and the contrast curve below
            // is only monotone on [0,1], so clamp FIRST rather than at the end.
            o = System.Math.Clamp(o, 0f, 1f);

            // Contrast pivots on mid grey and has FIXED POINTS AT BLACK AND WHITE, so no amount of
            // contrast can push a value out of range and no part of the tonal range collapses.
            // An earlier draft used o = 0.5 + c*(1 + contrast*(1 - |c|)), which sends white to
            // 1 + 0.25*contrast: at +50 the top 11.8% of the range clamped to solid white, at +100
            // the top 20.7% did, symmetrically at black. Smoothstep is fixed at 0, 0.5 and 1, so
            // blending toward it raises mid-slope without ever moving the endpoints.
            if (contrast > 0f)
            {
                float sCurve = o * o * (3f - 2f * o);
                o += (sCurve - o) * contrast;
            }
            else if (contrast < 0f)
            {
                // Reducing contrast legitimately pulls white down and black up toward mid grey;
                // at -100 the whole range collapses to grey, which is what the slider promises.
                o = 0.5f + (o - 0.5f) * (1f + contrast);
            }

            lut[i] = System.Math.Clamp(o, 0f, 1f);
        }
        return lut;
    }

    // Srgb.Encode/Decode have no upper clamp (a strong +EV pixel can arrive well above 1.0), and this
    // deliberately does not extrapolate the curve past white: the input is clamped first, so anything
    // above white saturates at the LUT's white-point response, same as a pixel already at 1.0.
    private float SampleToneLut(float v)
    {
        float x = System.Math.Clamp(v, 0f, 1f) * (ToneLutSize - 1);
        int i = (int)x;
        if (i >= ToneLutSize - 1)
            return _toneLut[ToneLutSize - 1];
        float f = x - i;
        return _toneLut[i] + (_toneLut[i + 1] - _toneLut[i]) * f;
    }

    private static float[]? ChannelCurveLut(DevelopCurve? curve) =>
        curve is null || curve.IsIdentity ? null : CubicSpline.BuildLut(curve.Points, ToneLutSize);

    /// <summary>Linear interpolation into a table over [0,1], input clamped: nothing past white is
    /// extrapolated, the same rule <see cref="SampleToneLut"/> follows.</summary>
    internal static float SampleUnitLut(float[] lut, float v)
    {
        int last = lut.Length - 1;
        float x = System.Math.Clamp(v, 0f, 1f) * last;
        int i = (int)x;
        if (i >= last)
            return lut[last];
        return lut[i] + (lut[i + 1] - lut[i]) * (x - i);
    }

    /// <summary>Test-only: the display-referred stages alone on an already display-referred value, so a
    /// stage's semantics can be asserted without undoing the colour conversions around it.</summary>
    internal (float R, float G, float B) DisplayReferredForTests(float r, float g, float b)
    {
        ApplyDisplayReferredStages(ref r, ref g, ref b);
        return (r, g, b);
    }

    internal bool HasCurveStagesForTests =>
        _redCurveLut is not null || _greenCurveLut is not null || _blueCurveLut is not null || _masterCurveLut is not null;

    internal HslStage? HslStageForTests => _hsl;

    private void ApplyDisplayReferredStages(ref float r, ref float g, ref float b)
    {
        // Tone: sample on the luminance basis and reapply as a ratio, so hue and saturation survive a
        // tone move. A per-channel curve would desaturate every strong colour it lifted.
        float luma = HslMath.Luma601(r, g, b);
        if (luma > 1e-6f)
        {
            float scale = SampleToneLut(luma) / luma;
            r *= scale;
            g *= scale;
            b *= scale;
        }
        else
        {
            float lifted = SampleToneLut(0f);
            r += lifted;
            g += lifted;
            b += lifted;
        }

        r = System.Math.Clamp(r, 0f, 1f);
        g = System.Math.Clamp(g, 0f, 1f);
        b = System.Math.Clamp(b, 0f, 1f);

        // D65: per-channel curves first, then the parametric-plus-composite table, the editor's order
        // (LutAdjustment.Build, doc 06). Per channel on purpose, unlike the luma-ratio Tone stage above:
        // that is what a curve means in Lightroom and in the Curves layer (D64).
        if (_redCurveLut is { } redCurve)
            r = SampleUnitLut(redCurve, r);
        if (_greenCurveLut is { } greenCurve)
            g = SampleUnitLut(greenCurve, g);
        if (_blueCurveLut is { } blueCurve)
            b = SampleUnitLut(blueCurve, b);
        if (_masterCurveLut is { } master)
        {
            r = SampleUnitLut(master, r);
            g = SampleUnitLut(master, g);
            b = SampleUnitLut(master, b);
        }

        // D65: HSL after the curves, before vibrance and saturation.
        _hsl?.Apply(ref r, ref g, ref b);

        if (!_hasPresence)
            return;

        // Vibrance and saturation, the FunctionalAdjustment.Vibrance semantics: vibrance protects
        // already-saturated pixels, saturation does not.
        float mx = ColorRows.MaxScalar(r, ColorRows.MaxScalar(g, b));
        float mn = ColorRows.MinScalar(r, ColorRows.MinScalar(g, b));
        float sat = mx <= 0f ? 0f : (mx - mn) / mx;
        float boost = _saturation + _vibrance * (1f - sat);
        boost = ColorRows.MaxScalar(-1f, boost);

        float pl = HslMath.Luma601(r, g, b);
        r = System.Math.Clamp(pl + (r - pl) * (1f + boost), 0f, 1f);
        g = System.Math.Clamp(pl + (g - pl) * (1f + boost), 0f, 1f);
        b = System.Math.Clamp(pl + (b - pl) * (1f + boost), 0f, 1f);
    }
}
