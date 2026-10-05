using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// HSL per colour band, worked in sRGB COORDINATES (D67). In the ProPhoto working space the sRGB anchor
/// colours land badly spaced -- Blue and Purple 7.5° apart, Green and Aqua 93° -- so bands measured there
/// cannot mean what their names say. The stage re-expresses each pixel on the sRGB wheel, adjusts it
/// there UNCLAMPED (so a wide-gamut raw colour keeps its negative channels), and converts back.
///
/// <para>Stateless per pixel and immutable after construction, so one instance is safe under the
/// concurrent <c>ProcessRow</c> calls a shared compiled plan receives.</para>
/// </summary>
internal sealed class HslStage
{
    /// <summary>Saturation (HSV, measured on the clamped sRGB copy) at which a pixel is fully in its
    /// bands. TUNING POINT: a warm grey such as (140, 130, 120) measures about 0.09 and gets about half.</summary>
    internal const float SaturationGateKnee = 0.2f;

    /// <summary>Chroma gain per unit of positive saturation slider. TUNING POINT.</summary>
    internal const float PositiveSaturationGain = 1f;

    /// <summary>Stops of luma change at a luminance slider of ±100. TUNING POINT.</summary>
    internal const float LuminanceStopsAtFull = 0.75f;

    /// <summary>Below this measured saturation a pixel is grey and passes through untouched. Far below
    /// one 16-bit step of chroma, far above the ~1e-7 the ProPhoto-to-sRGB round-off gives a true grey.</summary>
    internal const float GreySaturation = 1e-4f;

    /// <summary>Band centres in HSV degrees, indexed by <see cref="HslBandId"/>.</summary>
    internal static readonly float[] CentresDeg = [0f, 30f, 60f, 120f, 180f, 240f, 270f, 300f];

    /// <summary>The encoded sRGB colour each band is named after, indexed by <see cref="HslBandId"/>:
    /// red, #FF8000, yellow, green, cyan, blue, #8000FF, magenta.</summary>
    internal static readonly (float R, float G, float B)[] Anchors =
    [
        (1f, 0f, 0f),
        (1f, 128f / 255f, 0f),
        (1f, 1f, 0f),
        (0f, 1f, 0f),
        (0f, 1f, 1f),
        (0f, 0f, 1f),
        (128f / 255f, 0f, 1f),
        (1f, 0f, 1f),
    ];

    // Fixed, and independent of the document's space or the source kind: that independence is what lets
    // the centres above be constants. Both primaries are D65-referenced (Matrix3.cs:80).
    private static readonly Matrix3 ProPhotoToSrgb = Matrix3
        .SRgbToXyz.Inverse()
        .Multiply(Matrix3.ProPhotoToXyz);
    private static readonly Matrix3 SrgbToProPhoto = Matrix3
        .ProPhotoToXyz.Inverse()
        .Multiply(Matrix3.SRgbToXyz);

    // Radians about the grey axis that carry band i's anchor onto the next band's anchor (Up, positive)
    // or the previous band's (Down, negative). A rotation about grey preserves the chroma radius, and the
    // HSV hue of a colour depends only on its angle in the chroma plane, so matching plane angles is
    // exactly "reaching the neighbour's centre".
    private static readonly float[] UpRadians = BuildRotations(+1);
    private static readonly float[] DownRadians = BuildRotations(-1);

    private readonly float[] _hue = new float[8];
    private readonly float[] _saturation = new float[8];
    private readonly float[] _luminance = new float[8];

    public HslStage(HslSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var id in Enum.GetValues<HslBandId>())
        {
            var band = settings.Band(id);
            _hue[(int)id] = (float)band.Hue / 100f;
            _saturation[(int)id] = (float)band.Saturation / 100f;
            _luminance[(int)id] = (float)band.Luminance / 100f;
        }
    }

    public void Apply(ref float r, ref float g, ref float b)
    {
        ToSrgb(r, g, b, out float sr, out float sg, out float sb);
        HsvMath.RgbToHsv(
            System.Math.Clamp(sr, 0f, 1f),
            System.Math.Clamp(sg, 0f, 1f),
            System.Math.Clamp(sb, 0f, 1f),
            out float hue,
            out float saturation,
            out _
        );
        // Returned untouched, with no round trip, so a grey leaves this stage bit-for-bit as it came.
        // Not "saturation == 0": the matrix round-off gives a true grey a saturation near 1e-7, which a
        // zero test would let through into a lossy round trip.
        if (saturation < GreySaturation)
            return;
        float gate = Smoothstep(saturation / SaturationGateKnee);

        Weigh(hue, out int lo, out int hi, out float wLo, out float wHi);
        wLo *= gate;
        wHi *= gate;
        float angle = wLo * AngleFor(lo) + wHi * AngleFor(hi);
        float sat = wLo * _saturation[lo] + wHi * _saturation[hi];
        float lum = wLo * _luminance[lo] + wHi * _luminance[hi];

        if (angle != 0f)
            RotateAboutGrey(ref sr, ref sg, ref sb, angle);
        if (sat != 0f)
        {
            float y = HslMath.Luma601(sr, sg, sb);
            float k = 1f + (sat < 0f ? sat : sat * PositiveSaturationGain);
            sr = y + (sr - y) * k;
            sg = y + (sg - y) * k;
            sb = y + (sb - y) * k;
        }
        if (lum != 0f)
        {
            float ratio = MathF.Pow(2f, lum * LuminanceStopsAtFull);
            sr *= ratio;
            sg *= ratio;
            sb *= ratio;
        }

        FromSrgb(sr, sg, sb, out r, out g, out b);
    }

    private float AngleFor(int band) =>
        _hue[band] >= 0f ? _hue[band] * UpRadians[band] : -_hue[band] * DownRadians[band];

    private static void ToSrgb(float r, float g, float b, out float sr, out float sg, out float sb)
    {
        ProPhotoToSrgb.Apply(
            SrgbTransfer.Decode(r),
            SrgbTransfer.Decode(g),
            SrgbTransfer.Decode(b),
            out sr,
            out sg,
            out sb
        );
        sr = EncodeSigned(sr);
        sg = EncodeSigned(sg);
        sb = EncodeSigned(sb);
    }

    private static void FromSrgb(
        float sr,
        float sg,
        float sb,
        out float r,
        out float g,
        out float b
    )
    {
        SrgbToProPhoto.Apply(
            DecodeSigned(sr),
            DecodeSigned(sg),
            DecodeSigned(sb),
            out r,
            out g,
            out b
        );
        // SrgbTransfer.Encode returns 0 at or below 0, so only the top needs clamping.
        r = System.Math.Clamp(SrgbTransfer.Encode(r), 0f, 1f);
        g = System.Math.Clamp(SrgbTransfer.Encode(g), 0f, 1f);
        b = System.Math.Clamp(SrgbTransfer.Encode(b), 0f, 1f);
    }

    // SrgbTransfer returns 0 for any input at or below 0 (SrgbTransfer.cs:60-80), which would clip every
    // out-of-sRGB colour; mirroring through the sign keeps the round trip lossless.
    private static float EncodeSigned(float l) =>
        l < 0f ? -SrgbTransfer.Encode(-l) : SrgbTransfer.Encode(l);

    private static float DecodeSigned(float e) =>
        e < 0f ? -SrgbTransfer.Decode(-e) : SrgbTransfer.Decode(e);

    private static float Smoothstep(float t)
    {
        t = System.Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>The two bands that share <paramref name="hueDeg"/> and their raised-cosine weights,
    /// which sum to 1: <paramref name="wLo"/> is 1 at band <paramref name="lo"/>'s centre and 0 at
    /// <paramref name="hi"/>'s.</summary>
    private static void Weigh(float hueDeg, out int lo, out int hi, out float wLo, out float wHi)
    {
        float h = ((hueDeg % 360f) + 360f) % 360f;
        lo = CentresDeg.Length - 1;
        for (int i = 0; i < CentresDeg.Length - 1; i++)
            if (h >= CentresDeg[i] && h < CentresDeg[i + 1])
            {
                lo = i;
                break;
            }
        hi = (lo + 1) % CentresDeg.Length;
        float start = CentresDeg[lo];
        float end = hi == 0 ? 360f : CentresDeg[hi];
        float t = (h - start) / (end - start);
        wHi = 0.5f - 0.5f * MathF.Cos(MathF.PI * t);
        wLo = 1f - wHi;
    }

    /// <summary>Rodrigues rotation about the grey axis (1,1,1)/√3. A positive angle cycles red toward
    /// green, the direction HSV hue increases.</summary>
    private static void RotateAboutGrey(ref float r, ref float g, ref float b, float angle)
    {
        float c = MathF.Cos(angle),
            s = MathF.Sin(angle) / MathF.Sqrt(3f),
            m = (r + g + b) / 3f * (1f - c);
        float nr = r * c + (b - g) * s + m;
        float ng = g * c + (r - b) * s + m;
        float nb = b * c + (g - r) * s + m;
        r = nr;
        g = ng;
        b = nb;
    }

    internal static float PlaneAngleDeg(float r, float g, float b)
    {
        float degrees = MathF.Atan2(MathF.Sqrt(3f) * (g - b), 2f * r - g - b) * 180f / MathF.PI;
        return degrees < 0f ? degrees + 360f : degrees;
    }

    private static float[] BuildRotations(int direction)
    {
        var result = new float[Anchors.Length];
        for (int i = 0; i < Anchors.Length; i++)
        {
            var from = Anchors[i];
            var to = Anchors[(i + direction + Anchors.Length) % Anchors.Length];
            float delta = PlaneAngleDeg(to.R, to.G, to.B) - PlaneAngleDeg(from.R, from.G, from.B);
            delta = ((delta + 540f) % 360f) - 180f; // wrap to (-180, 180]
            result[i] = delta * MathF.PI / 180f;
        }
        return result;
    }

    internal static (float R, float G, float B) ToSrgbCoordinatesForTests(float r, float g, float b)
    {
        ToSrgb(r, g, b, out float sr, out float sg, out float sb);
        return (sr, sg, sb);
    }

    internal static (float R, float G, float B) FromSrgbCoordinatesForTests(
        float sr,
        float sg,
        float sb
    )
    {
        FromSrgb(sr, sg, sb, out float r, out float g, out float b);
        return (r, g, b);
    }

    internal static void MeasureForTests(
        float r,
        float g,
        float b,
        out float hue,
        out float saturation
    )
    {
        ToSrgb(r, g, b, out float sr, out float sg, out float sb);
        HsvMath.RgbToHsv(
            System.Math.Clamp(sr, 0f, 1f),
            System.Math.Clamp(sg, 0f, 1f),
            System.Math.Clamp(sb, 0f, 1f),
            out hue,
            out saturation,
            out _
        );
    }

    internal static void WeighForTests(
        float hueDeg,
        out int lo,
        out int hi,
        out float wLo,
        out float wHi
    ) => Weigh(hueDeg, out lo, out hi, out wLo, out wHi);
}
