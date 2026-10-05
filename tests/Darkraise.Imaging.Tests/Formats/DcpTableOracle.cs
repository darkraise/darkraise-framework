using System;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// An independent implementation of DNG 1.6 Chapter 6, "Applying the Hue/Saturation/Value Mapping
/// Table", derived from the specification text alone. It exists so that the engine's own table code
/// is checked against a second reading of the specification rather than against itself, and so it
/// deliberately shares no code with the engine: it parses the TIFF IFD of a .dcp byte array here
/// rather than calling DcpReader.
///
/// Line references in the comments below are into the `pdftotext -layout` extraction of the DNG
/// 1.6.0.0 specification used while writing this file; the quoted sentences identify them.
/// </summary>
internal static class DcpTableOracle
{
    /// <summary>
    /// Reads a dimension tag (LONG, count 3) as (HueDivisions, SaturationDivisions, ValueDivisions).
    /// "Count 3 / Value HueDivisions, SaturationDivisions, ValueDivisions" -- ProfileHueSatMapDims
    /// and ProfileLookTableDims share this shape.
    /// </summary>
    internal static (int H, int S, int V) Dims(byte[] profileBytes, ushort dimsTag)
    {
        uint[] dims = ReadLongTag(profileBytes, dimsTag);
        if (dims.Length != 3)
        {
            throw new InvalidOperationException($"Tag {dimsTag} is not a count-3 LONG tag.");
        }
        return ((int)dims[0], (int)dims[1], (int)dims[2]);
    }

    /// <summary>
    /// Reads a table data tag (FLOAT, count HueDivisions * SaturationDivisions * ValueDivisions * 3).
    /// </summary>
    internal static float[] Data(byte[] profileBytes, ushort dataTag) =>
        ReadFloatTag(profileBytes, dataTag);

    /// <summary>
    /// Applies one hue/saturation/value mapping table to a linear ProPhoto RGB triple, following
    /// Chapter 6 steps 2 through 8. Steps 1 and the final XYZ conversion are the caller's business:
    /// this entry point takes and returns the linear RGB of step 2 and step 8.
    ///
    /// A <paramref name="secondDataTag"/> of 0 means the table has no second variant, in which case
    /// <paramref name="weight"/> is ignored. Zero is not a valid TIFF tag number, so it is a safe
    /// sentinel, and the LookTable genuinely has no second variant in the specification.
    ///
    /// <paramref name="clipValueAtOne"/> defaults to true, which is Chapter 6 step 7 taken
    /// literally: the scaled value is clipped to no more than 1.0. The engine deliberately departs
    /// from that (decision D53) because it runs the HueSatMap ahead of exposure, where linear values
    /// legitimately exceed 1.0 and clipping would destroy the highlight headroom the exposure slider
    /// exists to recover. Passing false applies the value scale with no upper clip, so that a gate
    /// comparing the engine against this oracle at sample points above 1.0 compares like with like.
    /// The default stays true so the oracle remains faithful to the specification's literal text and
    /// the departure has to be spelled at the one call site that takes it.
    /// </summary>
    internal static void Apply(
        byte[] profileBytes,
        ushort dimsTag,
        ushort dataTag,
        double weight,
        ushort secondDataTag,
        ref float r,
        ref float g,
        ref float b,
        bool clipValueAtOne = true
    )
    {
        var (hueDivisions, satDivisions, valDivisions) = Dims(profileBytes, dimsTag);
        float[] table = ReadFloatTag(profileBytes, dataTag);

        int expected = hueDivisions * satDivisions * valDivisions * 3;
        if (table.Length != expected)
        {
            throw new InvalidOperationException(
                $"Tag {dataTag} holds {table.Length} floats, expected {expected}."
            );
        }

        // "If there are two or three Hue/Saturation/Value mapping tables, then they are interpolated
        // in the same way that color calibration tags are interpolated." Calibration-tag
        // interpolation is "linear interpolation using inverse correlated color temperature": the
        // temperature arithmetic produces a scalar weighting factor, and the tag sets are then
        // blended linearly with it. The caller has already done the temperature arithmetic, so all
        // that remains here is the entrywise linear blend. Weight 1.0 means table one alone.
        if (secondDataTag != 0)
        {
            float[] second = ReadFloatTag(profileBytes, secondDataTag);
            if (second.Length != table.Length)
            {
                throw new InvalidOperationException(
                    $"Tag {secondDataTag} holds {second.Length} floats, expected {table.Length}."
                );
            }
            float w = (float)weight;
            float[] blended = new float[table.Length];
            for (int i = 0; i < blended.Length; i++)
            {
                blended[i] = (w * table[i]) + ((1.0f - w) * second[i]);
            }
            table = blended;
        }

        // Step 2: "The linear RGB coordinates are converted to HSV coordinates."
        var (hue, sat, val) = RgbToHsv(r, g, b);

        // Step 3: "The HSV coordinates are used to index the mapping table using tri-linear
        // interpolation... If the division count in a dimension is 1, then the table is constant for
        // that dimension."
        //
        // Step 4 fixes the hue axis: "Hue is indexed using wrap-around math. For example, if
        // HueDivisions is equal to 3, then the table samples are at 0 degrees (red), 120 degrees
        // (green), and 240 degrees (blue)." So the samples are spaced 360/HueDivisions apart with no
        // shared endpoint, and the coordinate is hue * HueDivisions / 360 taken modulo HueDivisions.
        double hueCoord = hue * hueDivisions / 360.0;
        hueCoord -= Math.Floor(hueCoord / hueDivisions) * hueDivisions;
        int hue0 = (int)Math.Floor(hueCoord);
        if (hue0 >= hueDivisions)
        {
            hue0 = hueDivisions - 1;
        }
        double hueFraction = hueCoord - hue0;
        int hue1 = (hue0 + 1) % hueDivisions; // The wrap of step 4.

        // Saturation does not wrap: it is a bounded 0..1 coordinate, and "All zero input saturation
        // entries are required to have a value scale factor of 1.0" pins index 0 to saturation 0.
        // The endpoint is therefore shared, so the coordinate is sat * (SaturationDivisions - 1),
        // clamped rather than wrapped. SaturationDivisions >= 2 is guaranteed by the tag definition.
        double satCoord = Math.Clamp(sat, 0.0, 1.0) * (satDivisions - 1);
        int sat0 = Math.Clamp((int)Math.Floor(satCoord), 0, satDivisions - 1);
        int sat1 = Math.Min(sat0 + 1, satDivisions - 1);
        double satFraction = satCoord - sat0;

        // Value is the same shape as saturation, with the degenerate case called out by step 3.
        // Values above 1.0 are possible in a scene-referred pipeline, so the index is clamped to the
        // last division rather than left to run off the end of the table.
        int val0;
        int val1;
        double valFraction;
        if (valDivisions == 1)
        {
            val0 = 0;
            val1 = 0;
            valFraction = 0.0;
        }
        else
        {
            double valCoord = Math.Clamp(val, 0.0, 1.0) * (valDivisions - 1);
            val0 = Math.Clamp((int)Math.Floor(valCoord), 0, valDivisions - 1);
            val1 = Math.Min(val0 + 1, valDivisions - 1);
            valFraction = valCoord - val0;
        }

        // "The table entries are stored in the tag in nested loop order, with the value divisions in
        // the outer loop, the hue divisions in the middle loop, and the saturation divisions in the
        // inner loop."
        double hueShift = 0.0;
        double satScale = 0.0;
        double valScale = 0.0;
        for (int vi = 0; vi < 2; vi++)
        {
            int v = vi == 0 ? val0 : val1;
            double vw = vi == 0 ? 1.0 - valFraction : valFraction;
            if (vw == 0.0)
            {
                continue;
            }
            for (int hi = 0; hi < 2; hi++)
            {
                int h = hi == 0 ? hue0 : hue1;
                double hw = hi == 0 ? 1.0 - hueFraction : hueFraction;
                if (hw == 0.0)
                {
                    continue;
                }
                for (int si = 0; si < 2; si++)
                {
                    int s = si == 0 ? sat0 : sat1;
                    double sw = si == 0 ? 1.0 - satFraction : satFraction;
                    if (sw == 0.0)
                    {
                        continue;
                    }
                    int index = (((v * hueDivisions) + h) * satDivisions + s) * 3;
                    double w = vw * hw * sw;
                    hueShift += w * table[index];
                    satScale += w * table[index + 1];
                    valScale += w * table[index + 2];
                }
            }
        }

        // Step 5: "The hue coordinate is modified by adding the hue shift." The shift is in degrees
        // and may carry the hue outside 0..360, so it is folded back onto the circle.
        hue += hueShift;
        hue -= Math.Floor(hue / 360.0) * 360.0;

        // Step 6: "The saturation coordinate is modified by multiplying by the saturation scale
        // factor, and then clipping to no more than 1.0." Only an upper clip is stated; the lower
        // bound of 0 follows from saturation and the scale factor both being non-negative, and is
        // applied defensively.
        sat = Math.Clamp(sat * satScale, 0.0, 1.0);

        // Step 7: "The value coordinate is modified by multiplying by the value scale factor, and
        // then clipping to no more than 1.0." The clip is conditional here; see clipValueAtOne.
        val *= valScale;
        if (clipValueAtOne)
        {
            val = Math.Min(val, 1.0);
        }

        // Step 8: "The HSV coordinates are converted to linear RGB coordinates."
        var (nr, ng, nb) = HsvToRgb(hue, sat, val);
        r = (float)nr;
        g = (float)ng;
        b = (float)nb;
    }

    /// <summary>
    /// The standard hexcone HSV conversion. The specification names HSV without defining it, so the
    /// conventional definition is used: hue in degrees on 0..360, saturation and value on 0..1 with
    /// value the channel maximum. Hue is 0 for an achromatic input.
    /// </summary>
    private static (double Hue, double Sat, double Val) RgbToHsv(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double chroma = max - min;

        double hue;
        if (chroma == 0.0)
        {
            hue = 0.0;
        }
        else if (max == r)
        {
            hue = 60.0 * (((g - b) / chroma) % 6.0);
        }
        else if (max == g)
        {
            hue = 60.0 * (((b - r) / chroma) + 2.0);
        }
        else
        {
            hue = 60.0 * (((r - g) / chroma) + 4.0);
        }
        if (hue < 0.0)
        {
            hue += 360.0;
        }

        // Value is the channel maximum; a negative maximum cannot yield a meaningful saturation, so
        // saturation is 0 there. Value itself is left unclamped above 1.0 so that a scene-referred
        // highlight keeps its magnitude through the round trip.
        double sat = max > 0.0 ? chroma / max : 0.0;
        return (hue, sat, max);
    }

    private static (double R, double G, double B) HsvToRgb(double hue, double sat, double val)
    {
        double chroma = val * sat;
        double sector = hue / 60.0;
        double x = chroma * (1.0 - Math.Abs((sector % 2.0) - 1.0));
        double m = val - chroma;

        double r;
        double g;
        double b;
        switch ((int)Math.Floor(sector))
        {
            case 0:
                (r, g, b) = (chroma, x, 0.0);
                break;
            case 1:
                (r, g, b) = (x, chroma, 0.0);
                break;
            case 2:
                (r, g, b) = (0.0, chroma, x);
                break;
            case 3:
                (r, g, b) = (0.0, x, chroma);
                break;
            case 4:
                (r, g, b) = (x, 0.0, chroma);
                break;
            default:
                (r, g, b) = (chroma, 0.0, x);
                break;
        }
        return (r + m, g + m, b + m);
    }

    // ---- A minimal TIFF IFD reader, deliberately private to this oracle. ----

    private static uint[] ReadLongTag(byte[] bytes, ushort tag)
    {
        var (offset, count, type, little) = FindTag(bytes, tag);
        if (type != 4)
        {
            throw new InvalidOperationException($"Tag {tag} has TIFF type {type}, expected LONG.");
        }
        uint[] values = new uint[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = ReadUInt32(bytes, offset + (i * 4), little);
        }
        return values;
    }

    private static float[] ReadFloatTag(byte[] bytes, ushort tag)
    {
        var (offset, count, type, little) = FindTag(bytes, tag);
        if (type != 11)
        {
            throw new InvalidOperationException($"Tag {tag} has TIFF type {type}, expected FLOAT.");
        }
        float[] values = new float[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = BitConverter.Int32BitsToSingle(
                unchecked((int)ReadUInt32(bytes, offset + (i * 4), little))
            );
        }
        return values;
    }

    /// <summary>
    /// Locates a tag in IFD 0 and returns the file offset of its value, its count and its type. A
    /// .dcp file is a TIFF whose version field holds the DCP magic 0x4352 rather than 42; both are
    /// accepted so the oracle can also be pointed at a plain TIFF.
    /// </summary>
    private static (long Offset, uint Count, ushort Type, bool Little) FindTag(
        byte[] bytes,
        ushort tag
    )
    {
        if (bytes.Length < 8)
        {
            throw new InvalidOperationException("Not a TIFF: fewer than 8 bytes.");
        }
        bool little = bytes[0] == 'I' && bytes[1] == 'I';
        if (!little && !(bytes[0] == 'M' && bytes[1] == 'M'))
        {
            throw new InvalidOperationException("Not a TIFF: bad byte-order mark.");
        }
        ushort magic = ReadUInt16(bytes, 2, little);
        if (magic != 42 && magic != 0x4352)
        {
            throw new InvalidOperationException($"Not a TIFF or DCP: magic {magic}.");
        }

        long ifd = ReadUInt32(bytes, 4, little);
        int entryCount = ReadUInt16(bytes, ifd, little);
        for (int i = 0; i < entryCount; i++)
        {
            long entry = ifd + 2 + (i * 12);
            if (ReadUInt16(bytes, entry, little) != tag)
            {
                continue;
            }
            ushort type = ReadUInt16(bytes, entry + 2, little);
            uint count = ReadUInt32(bytes, entry + 4, little);
            int elementSize = type switch
            {
                4 => 4,
                11 => 4,
                _ => throw new InvalidOperationException($"Unsupported TIFF type {type}."),
            };
            long byteCount = (long)count * elementSize;
            // A value of four bytes or fewer is stored inline in the entry's value field.
            long offset = byteCount <= 4 ? entry + 8 : ReadUInt32(bytes, entry + 8, little);
            if (offset < 0 || offset + byteCount > bytes.Length)
            {
                throw new InvalidOperationException($"Tag {tag} value runs past the end of file.");
            }
            return (offset, count, type, little);
        }
        throw new InvalidOperationException($"Tag {tag} is not present in IFD 0.");
    }

    private static ushort ReadUInt16(byte[] bytes, long offset, bool little) =>
        little
            ? (ushort)(bytes[offset] | (bytes[offset + 1] << 8))
            : (ushort)((bytes[offset] << 8) | bytes[offset + 1]);

    private static uint ReadUInt32(byte[] bytes, long offset, bool little) =>
        little
            ? (uint)(
                bytes[offset]
                | (bytes[offset + 1] << 8)
                | (bytes[offset + 2] << 16)
                | (bytes[offset + 3] << 24)
            )
            : (uint)(
                (bytes[offset] << 24)
                | (bytes[offset + 1] << 16)
                | (bytes[offset + 2] << 8)
                | bytes[offset + 3]
            );
}
