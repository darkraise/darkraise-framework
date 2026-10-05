using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Formats.Dcp;

/// <summary>How a table's value coordinate is encoded for indexing. DNG tags 0xC7A3 and 0xC7A4.</summary>
public enum DcpTableEncoding
{
    Linear = 0,
    Srgb = 1,
}

/// <summary>
/// One of a camera profile's hue/saturation/value tables: the HueSatMap, which is camera calibration,
/// or the LookTable, which is the profile's taste. ONE type serves both on the specification's own
/// authority — ProfileLookTableData "uses the same format as the tables stored in the
/// ProfileHueSatMapData1 and ProfileHueSatMapData2 tags and is applied in the same color space".
/// Only their pipeline POSITION differs, and that is the caller's business, not this type's.
/// </summary>
/// <remarks>
/// ⚠ <paramref name="Entries"/> is exposed as the reader built it, with NO defensive copy, and a
/// caller MUST NOT mutate it — the same rule <see cref="DcpProfile"/>'s matrices carry, for the same
/// reason: one parsed profile is handed to several consumers and a write through this array would
/// change what every other one renders.
///
/// <para>Layout is the specification's, unreshaped: value divisions in the OUTER loop, hue divisions
/// in the MIDDLE loop, saturation divisions in the INNER loop, three floats per entry — hue shift in
/// degrees, saturation scale, value scale. Reshaping it into something more natural for indexing
/// would put a transposition between the file and the renderer that no colour test could see.</para>
///
/// <para>PUBLIC, matching <see cref="DcpProfile"/>, which carries these as positional members: C#
/// forbids a public signature over an internal type, so an internal table would force the profile's
/// own members internal too. <c>Apply</c> and <c>Blend</c> stay internal because only the develop
/// pipeline has any business calling them.</para>
/// </remarks>
public sealed record DcpColorTable(
    int HueDivisions,
    int SaturationDivisions,
    int ValueDivisions,
    DcpTableEncoding Encoding,
    float[] Entries
)
{
    /// <summary>
    /// Whether every entry at saturation index 0 carries a value scale of exactly 1.0 — which the
    /// specification REQUIRES ("All zero input saturation entries are required to have a value scale
    /// factor of 1.0") but which this type records rather than enforces, so a profile that breaks the
    /// convention still renders correctly and merely forgoes <see cref="Apply"/>'s shortcut.
    /// </summary>
    public bool ZeroSaturationIsIdentity { get; } =
        ComputeZeroSaturationIsIdentity(HueDivisions, SaturationDivisions, ValueDivisions, Entries);

    private static bool ComputeZeroSaturationIsIdentity(
        int hueDivisions,
        int saturationDivisions,
        int valueDivisions,
        float[] entries
    )
    {
        for (int v = 0; v < valueDivisions; v++)
        {
            for (int h = 0; h < hueDivisions; h++)
            {
                int i = ((((v * hueDivisions) + h) * saturationDivisions) + 0) * 3;
                if (entries[i + 2] != 1f)
                    return false;
            }
        }
        return true;
    }

    /// <summary>
    /// The two tables of a dual-illuminant profile, blended entrywise.
    /// <paramref name="weightForA"/> runs from 1 at illuminant 1 to 0 at illuminant 2, which is what
    /// <c>DcpProfile.WeightAt</c> produces, so the tables and the matrices interpolate on one weight.
    ///
    /// <para>Hue shift is blended as a RAW DEGREE VALUE, not as an angle: lerping +179 and -179 gives
    /// 0 rather than 180. That is a real hazard in general and simply does not arise for Adobe's
    /// tables, whose hue shifts span about two degrees. The specification says only that the tables
    /// interpolate "in the same way that color calibration tags are interpolated" and does not name a
    /// treatment for the wrap, so this follows the matrices' plain linear form.</para>
    ///
    /// <para>Built through the primary constructor rather than a <c>with</c> expression: the
    /// record's copy constructor would carry table 1's <see cref="ZeroSaturationIsIdentity"/>
    /// across, and the flag is a reading of the entries, which are new.</para>
    /// </summary>
    internal static DcpColorTable Blend(DcpColorTable a, DcpColorTable b, double weightForA)
    {
        var entries = new float[a.Entries.Length];
        for (int i = 0; i < entries.Length; i++)
        {
            entries[i] = (float)((weightForA * a.Entries[i]) + ((1.0 - weightForA) * b.Entries[i]));
        }
        return new DcpColorTable(
            a.HueDivisions,
            a.SaturationDivisions,
            a.ValueDivisions,
            a.Encoding,
            entries
        );
    }

    /// <summary>
    /// Apply the table to one linear working-space pixel, in place.
    ///
    /// <para>Preconditions the CALLER owns, not this method: the pixel is in linear ProPhoto RGB, and
    /// its channels are non-negative. <c>CompiledDevelopPlan</c> pins the channels at zero
    /// immediately before the first table (spec D54) because a negative channel does not merely make
    /// saturation undefined — it silently CHANGES HUE through the round trip, turning a pixel the
    /// old pipeline delivered as pure red into an orange.</para>
    /// </summary>
    internal void Apply(ref float r, ref float g, ref float b)
    {
        // D55. Saturation divides by the maximum channel, and a NaN from that division survives every
        // Math.Clamp downstream. A black pixel is unchanged by any table anyway.
        if (!(MathF.Max(r, MathF.Max(g, b)) > 0f))
            return;

        HsvMath.RgbToHsv(r, g, b, out float h, out float s, out float v);

        // satScale * 0 == 0, so saturation stays zero and the hue shift cannot matter however large
        // it is -- the shipped Adobe tables DO carry non-zero hue shifts here. Only the value scale
        // can move such a pixel, and the flag says it does not.
        if (s == 0f && ZeroSaturationIsIdentity)
            return;

        bool encodeValue = Encoding == DcpTableEncoding.Srgb && ValueDivisions > 1;
        float vCoordinate = encodeValue ? SrgbTransfer.Encode(v) : v;

        Sample(h, s, vCoordinate, out float hueShift, out float satScale, out float valScale);

        h += hueShift;
        h -= 360f * MathF.Floor(h / 360f);
        s = Math.Clamp(s * satScale, 0f, 1f);
        // D53: the value scale is applied with NO ceiling. Under sRGB encoding the specification
        // applies the scale to the ENCODED value and decodes the result.
        v = encodeValue ? SrgbTransfer.Decode(vCoordinate * valScale) : v * valScale;

        HsvMath.HsvToRgb(h, s, v, out r, out g, out b);
    }

    private void Sample(
        float h,
        float s,
        float v,
        out float hueShift,
        out float satScale,
        out float valScale
    )
    {
        // Hue is indexed with WRAP-AROUND math: with three divisions the samples sit at 0, 120 and
        // 240 degrees and the interval above 240 interpolates back to the one at 0. A clamp here
        // would flatten every colour in that last interval onto the final entry.
        float hCoordinate = h / 360f * HueDivisions;
        hCoordinate -= HueDivisions * MathF.Floor(hCoordinate / HueDivisions);
        int h0 = (int)hCoordinate;
        if (h0 >= HueDivisions)
            h0 = HueDivisions - 1;
        int h1 = h0 + 1 == HueDivisions ? 0 : h0 + 1;
        float hf = hCoordinate - h0;

        // D56: the CONTINUOUS coordinate is clamped before it is scaled to a cell. Clamping the
        // integer cell alone and keeping the fraction -- which is what the DNG SDK does, safely,
        // because its inputs are already pinned to [0,1] -- would EXTRAPOLATE along the last
        // interval here, inventing a scale and a hue shift Adobe never fitted.
        Split(s, SaturationDivisions, out int s0, out int s1, out float sf);
        Split(v, ValueDivisions, out int v0, out int v1, out float vf);

        Entry(v0, h0, s0, out float e000h, out float e000s, out float e000v);
        Entry(v0, h0, s1, out float e001h, out float e001s, out float e001v);
        Entry(v0, h1, s0, out float e010h, out float e010s, out float e010v);
        Entry(v0, h1, s1, out float e011h, out float e011s, out float e011v);
        Entry(v1, h0, s0, out float e100h, out float e100s, out float e100v);
        Entry(v1, h0, s1, out float e101h, out float e101s, out float e101v);
        Entry(v1, h1, s0, out float e110h, out float e110s, out float e110v);
        Entry(v1, h1, s1, out float e111h, out float e111s, out float e111v);

        hueShift = Trilinear(e000h, e001h, e010h, e011h, e100h, e101h, e110h, e111h, hf, sf, vf);
        satScale = Trilinear(e000s, e001s, e010s, e011s, e100s, e101s, e110s, e111s, hf, sf, vf);
        valScale = Trilinear(e000v, e001v, e010v, e011v, e100v, e101v, e110v, e111v, hf, sf, vf);
    }

    /// <summary>
    /// The two bracketing cells and the fraction between them, for a coordinate that clamps rather
    /// than wraps. A single division collapses to cell 0 with no interpolation, which is the
    /// specification's "If the division count in a dimension is 1, then the table is constant for
    /// that dimension" — the shipped HueSatMap's value axis is exactly this.
    /// </summary>
    private static void Split(float coordinate, int divisions, out int i0, out int i1, out float f)
    {
        if (divisions == 1)
        {
            i0 = 0;
            i1 = 0;
            f = 0f;
            return;
        }

        float scaled = Math.Clamp(coordinate, 0f, 1f) * (divisions - 1);
        i0 = (int)scaled;
        if (i0 >= divisions - 1)
            i0 = divisions - 2;
        i1 = i0 + 1;
        f = scaled - i0;
    }

    private void Entry(
        int v,
        int h,
        int s,
        out float hueShift,
        out float satScale,
        out float valScale
    )
    {
        int i = ((((v * HueDivisions) + h) * SaturationDivisions) + s) * 3;
        hueShift = Entries[i];
        satScale = Entries[i + 1];
        valScale = Entries[i + 2];
    }

    private static float Trilinear(
        float e000,
        float e001,
        float e010,
        float e011,
        float e100,
        float e101,
        float e110,
        float e111,
        float hf,
        float sf,
        float vf
    )
    {
        float a = Lerp(Lerp(e000, e001, sf), Lerp(e010, e011, sf), hf);
        float b = Lerp(Lerp(e100, e101, sf), Lerp(e110, e111, sf), hf);
        return Lerp(a, b, vf);
    }

    private static float Lerp(float a, float b, float t) => a + ((b - a) * t);
}
