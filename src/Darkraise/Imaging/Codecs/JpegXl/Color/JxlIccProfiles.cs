// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/cms/jxl_cms_internal.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Imaging.Codecs.JpegXl.Color;

// libjxl's MaybeCreateProfile and ColorEncodingDescription, with 3D tone mapping on as libjxl's decoder builds it:
// the ICC profile libjxl synthesises for an enumerated colour encoding.
internal static class JxlIccProfiles
{
    private const int LutDim = 9;
    private const int TableCurveSize = 64;
    private const float PqIntensityTarget = 10000;
    private const float DefaultIntensityTarget = 255;

    private static ReadOnlySpan<float> Bradford =>
        [0.8951f, 0.2664f, -0.1614f, -0.7502f, 1.7135f, 0.0367f, 0.0389f, -0.0685f, 1.0296f];

    private static ReadOnlySpan<float> BradfordInv =>
        [0.9869929f, -0.1470543f, 0.1599627f, 0.4323053f, 0.5183603f, 0.0492912f, -0.0085287f, 0.0400428f, 0.9684867f];

    // The profile libjxl writes, or null where MaybeCreateProfile writes none: an encoding described by its ICC
    // profile, an unknown colour space or transfer function, or invalid chromaticities. XYB is null too: libjxl
    // writes a scaled-XYB profile only for its own colour transforms, never for a decoder's output.
    public static byte[]? Create(JxlColorEncoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        if (encoding.WantIcc || encoding.ColorSpace is not (JxlColorSpace.Rgb or JxlColorSpace.Gray))
            return null;
        if (encoding.Transfer == JxlTransfer.Unknown)
            return null;

        var header = new List<byte>(128);
        CreateHeader(encoding, header);
        var tagTable = new List<byte>();
        var tags = new List<byte>();
        var offsets = new List<int>();
        WriteUint32(0, tagTable.Count, tagTable);
        int tagOffset = 0;
        int tagSize = 0;

        CreateMlucTag(Description(encoding), tags);
        FinalizeTag(tags, ref tagOffset, ref tagSize);
        AddToTagTable("desc", tagOffset, tagSize, tagTable, offsets);

        CreateMlucTag("CC0", tags);
        FinalizeTag(tags, ref tagOffset, ref tagSize);
        AddToTagTable("cprt", tagOffset, tagSize, tagTable, offsets);

        (double wx, double wy) = encoding.WhitePointXy;
        if (encoding.ColorSpace == JxlColorSpace.Gray)
        {
            // libjxl's own TODO doubts this: a gray profile's wtpt is its white point, not D50.
            if (!CieXyzFromWhiteCieXy(wx, wy, out float[] wtpt) || !CreateXyzTag(wtpt, tags))
                return null;
        }
        else if (!CreateXyzTag([0.964203f, 1.0f, 0.824905f], tags))
        {
            return null;
        }
        FinalizeTag(tags, ref tagOffset, ref tagSize);
        AddToTagTable("wtpt", tagOffset, tagSize, tagTable, offsets);

        if (encoding.ColorSpace != JxlColorSpace.Gray)
        {
            if (wy == 0 || !AdaptToXyzD50((float)wx, (float)wy, out float[] chad) || !CreateChadTag(chad, tags))
                return null;
            FinalizeTag(tags, ref tagOffset, ref tagSize);
            AddToTagTable("chad", tagOffset, tagSize, tagTable, offsets);
        }

        if (encoding.ColorSpace == JxlColorSpace.Rgb)
        {
            MaybeCreateCicpTag(encoding, tags, ref tagOffset, ref tagSize, tagTable, offsets);
            var (r, g, b) = encoding.PrimariesXy;
            if (
                !PrimariesToXyzD50(
                    (float)r.X,
                    (float)r.Y,
                    (float)g.X,
                    (float)g.Y,
                    (float)b.X,
                    (float)b.Y,
                    (float)wx,
                    (float)wy,
                    out float[] m
                )
            )
                return null;
            string[] names = ["rXYZ", "gXYZ", "bXYZ"];
            for (int i = 0; i < 3; i++)
            {
                if (!CreateXyzTag([m[i], m[3 + i], m[6 + i]], tags))
                    return null;
                FinalizeTag(tags, ref tagOffset, ref tagSize);
                AddToTagTable(names[i], tagOffset, tagSize, tagTable, offsets);
            }
        }

        if (CanToneMap(encoding))
        {
            if (!CreateLutAtoBTagForHdr(encoding, tags))
                return null;
            FinalizeTag(tags, ref tagOffset, ref tagSize);
            AddToTagTable("A2B0", tagOffset, tagSize, tagTable, offsets);
            CreateNoOpBToATag(tags);
            FinalizeTag(tags, ref tagOffset, ref tagSize);
            AddToTagTable("B2A0", tagOffset, tagSize, tagTable, offsets);
        }
        else
        {
            if (!CreateTrc(encoding, tags))
                return null;
            FinalizeTag(tags, ref tagOffset, ref tagSize);
            if (encoding.ColorSpace == JxlColorSpace.Gray)
            {
                AddToTagTable("kTRC", tagOffset, tagSize, tagTable, offsets);
            }
            else
            {
                AddToTagTable("rTRC", tagOffset, tagSize, tagTable, offsets);
                AddToTagTable("gTRC", tagOffset, tagSize, tagTable, offsets);
                AddToTagTable("bTRC", tagOffset, tagSize, tagTable, offsets);
            }
        }

        WriteUint32((uint)offsets.Count, 0, tagTable);
        for (int i = 0; i < offsets.Count; i++)
            WriteUint32((uint)(offsets[i] + header.Count + tagTable.Count), 4 + (12 * i) + 4, tagTable);
        WriteUint32((uint)(header.Count + tagTable.Count + tags.Count), 0, header);

        byte[] icc = [.. header, .. tagTable, .. tags];
        byte[] sum = (byte[])icc.Clone();
        sum.AsSpan(44, 4).Clear();
        sum.AsSpan(64, 4).Clear();
        Md5(sum).CopyTo(icc.AsSpan(84));
        return icc;
    }

    // libjxl's description of the encoding's fields, such as "RGB_D65_SRG_Rel_Lin".
    public static string Description(JxlColorEncoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        if (encoding.ColorSpace == JxlColorSpace.Rgb && encoding.WhitePoint == JxlWhitePoint.D65)
        {
            if (encoding.RenderingIntent == JxlRenderingIntent.Perceptual && encoding.Transfer == JxlTransfer.Srgb)
            {
                if (encoding.Primaries == JxlPrimaries.Srgb)
                    return "sRGB";
                if (encoding.Primaries == JxlPrimaries.P3)
                    return "DisplayP3";
            }
            if (encoding.RenderingIntent == JxlRenderingIntent.Relative && encoding.Primaries == JxlPrimaries.Bt2100)
            {
                if (encoding.Transfer == JxlTransfer.Pq)
                    return "Rec2100PQ";
                if (encoding.Transfer == JxlTransfer.Hlg)
                    return "Rec2100HLG";
            }
        }

        var d = new StringBuilder(ToString(encoding.ColorSpace));
        bool explicitWpTf = encoding.ColorSpace != JxlColorSpace.Xyb;
        if (explicitWpTf)
        {
            d.Append('_');
            if (encoding.WhitePoint == JxlWhitePoint.Custom)
            {
                var (x, y) = encoding.WhitePointXy;
                d.Append(FormatG(x)).Append(';').Append(FormatG(y));
            }
            else
            {
                d.Append(ToString(encoding.WhitePoint));
            }
        }

        if (encoding.ColorSpace is not (JxlColorSpace.Gray or JxlColorSpace.Xyb))
        {
            d.Append('_');
            if (encoding.Primaries == JxlPrimaries.Custom)
            {
                var (r, g, b) = encoding.PrimariesXy;
                d.Append(FormatG(r.X)).Append(';').Append(FormatG(r.Y)).Append(';');
                d.Append(FormatG(g.X)).Append(';').Append(FormatG(g.Y)).Append(';');
                d.Append(FormatG(b.X)).Append(';').Append(FormatG(b.Y));
            }
            else
            {
                d.Append(ToString(encoding.Primaries));
            }
        }

        d.Append('_').Append(ToString(encoding.RenderingIntent));

        if (explicitWpTf)
        {
            d.Append('_');
            if (encoding.Transfer == JxlTransfer.Gamma)
                d.Append('g').Append(FormatG(encoding.GammaValue));
            else
                d.Append(ToString(encoding.Transfer));
        }
        return d.ToString();
    }

    // C's printf("%g") as glibc prints it: six significant digits rounded half to even on the double's exact binary
    // value, trailing zeros removed, and an exponent of at least two digits.
    internal static string FormatG(double value)
    {
        if (double.IsNaN(value))
            return double.IsNegative(value) ? "-nan" : "nan";
        if (double.IsInfinity(value))
            return value < 0 ? "-inf" : "inf";
        string sign = double.IsNegative(value) ? "-" : "";
        if (value == 0)
            return sign + "0";

        long bits = BitConverter.DoubleToInt64Bits(Math.Abs(value));
        int exponent = (int)((bits >> 52) & 0x7FF);
        long mantissa = bits & 0xF_FFFF_FFFF_FFFF;
        if (exponent == 0)
            exponent = 1;
        else
            mantissa |= 1L << 52;
        exponent -= 1075;

        // The exact decimal digits of mantissa * 2^exponent, with `scale` of them after the point.
        BigInteger exact = exponent >= 0 ? new BigInteger(mantissa) << exponent : mantissa * BigInteger.Pow(5, -exponent);
        int scale = exponent >= 0 ? 0 : -exponent;
        string digits = exact.ToString(System.Globalization.CultureInfo.InvariantCulture);
        int decimalExponent = digits.Length - 1 - scale;

        const int Precision = 6;
        if (digits.Length > Precision)
        {
            var head = BigInteger.Parse(digits.AsSpan(0, Precision), provider: System.Globalization.CultureInfo.InvariantCulture);
            ReadOnlySpan<char> tail = digits.AsSpan(Precision);
            int compare =
                tail[0] > '5' ? 1
                : tail[0] < '5' ? -1
                : tail[1..].TrimEnd('0').IsEmpty ? 0
                : 1;
            if (compare > 0 || (compare == 0 && !head.IsEven))
                head += 1;
            digits = head.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (digits.Length > Precision)
            {
                digits = digits[..Precision];
                decimalExponent++;
            }
        }
        digits = digits.TrimEnd('0');

        if (decimalExponent < -4 || decimalExponent >= Precision)
        {
            string mantissaText = digits.Length > 1 ? $"{digits[0]}.{digits[1..]}" : digits;
            string exponentText = Math.Abs(decimalExponent).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
            return $"{sign}{mantissaText}e{(decimalExponent < 0 ? '-' : '+')}{exponentText}";
        }
        if (decimalExponent < 0)
            return $"{sign}0.{new string('0', -decimalExponent - 1)}{digits}";
        if (digits.Length <= decimalExponent + 1)
            return sign + digits.PadRight(decimalExponent + 1, '0');
        return $"{sign}{digits[..(decimalExponent + 1)]}.{digits[(decimalExponent + 1)..]}";
    }

    // Whether the profile carries a 3D LUT to CIELAB for tone mapping: only where a cicp tag identifies the space.
    private static bool CanToneMap(JxlColorEncoding c)
    {
        JxlPrimaries p = c.Primaries;
        JxlWhitePoint wp = c.WhitePoint;
        return c.ColorSpace == JxlColorSpace.Rgb
            && c.Transfer is JxlTransfer.Pq or JxlTransfer.Hlg
            && (
                (p == JxlPrimaries.P3 && wp is JxlWhitePoint.D65 or JxlWhitePoint.Dci)
                || (p != JxlPrimaries.Custom && wp == JxlWhitePoint.D65)
            );
    }

    internal static bool PrimariesToXyz(
        float rx,
        float ry,
        float gx,
        float gy,
        float bx,
        float by,
        float wx,
        float wy,
        out float[] matrix
    )
    {
        matrix = [];
        if (!(wx >= 0 && wx <= 1 && wy > 0 && wy <= 1))
            return false;
        float[] primaries = [rx, gx, bx, ry, gy, by, 1.0f - rx - ry, 1.0f - gx - gy, 1.0f - bx - by];
        float[] primariesInv = (float[])primaries.Clone();
        if (!JxlMatrix.Inv3x3Matrix(primariesInv))
            return false;
        float[] w = [wx / wy, 1.0f, (1.0f - wx - wy) / wy];
        if (!float.IsFinite(w[0]) || !float.IsFinite(w[2]))
            return false;
        float[] xyz = JxlMatrix.Mul3x3Vector(primariesInv, w);
        matrix = JxlMatrix.Mul3x3Matrix(primaries, [xyz[0], 0, 0, 0, xyz[1], 0, 0, 0, xyz[2]]);
        return true;
    }

    // The Bradford adaptation of white point (wx, wy) to D50.
    internal static bool AdaptToXyzD50(float wx, float wy, out float[] matrix)
    {
        matrix = [];
        if (!(wx >= 0 && wx <= 1 && wy > 0 && wy <= 1))
            return false;
        float[] w = [wx / wy, 1.0f, (1.0f - wx - wy) / wy];
        if (!float.IsFinite(w[0]) || !float.IsFinite(w[2]))
            return false;
        float[] lms = JxlMatrix.Mul3x3Vector(Bradford, w);
        float[] lms50 = JxlMatrix.Mul3x3Vector(Bradford, [0.96422f, 1.0f, 0.82521f]);
        if (lms[0] == 0 || lms[1] == 0 || lms[2] == 0)
            return false;
        float[] a = [lms50[0] / lms[0], 0, 0, 0, lms50[1] / lms[1], 0, 0, 0, lms50[2] / lms[2]];
        if (!float.IsFinite(a[0]) || !float.IsFinite(a[4]) || !float.IsFinite(a[8]))
            return false;
        matrix = JxlMatrix.Mul3x3Matrix(BradfordInv, JxlMatrix.Mul3x3Matrix(a, Bradford));
        return true;
    }

    internal static bool PrimariesToXyzD50(
        float rx,
        float ry,
        float gx,
        float gy,
        float bx,
        float by,
        float wx,
        float wy,
        out float[] matrix
    )
    {
        matrix = [];
        if (!PrimariesToXyz(rx, ry, gx, gy, bx, by, wx, wy, out float[] toXyz) || !AdaptToXyzD50(wx, wy, out float[] d50))
            return false;
        matrix = JxlMatrix.Mul3x3Matrix(d50, toXyz);
        return true;
    }

    // One grid point of the HDR A2B LUT: tone maps encoded RGB to 250 nits (PQ) or 80 (HLG) and returns 8-bit Lab.
    private static bool ToneMapPixel(JxlColorEncoding c, ReadOnlySpan<float> input, Span<byte> pcsLabOut)
    {
        var (r, g, b) = c.PrimariesXy;
        var (wx, wy) = c.WhitePointXy;
        if (
            !PrimariesToXyz(
                (float)r.X,
                (float)r.Y,
                (float)g.X,
                (float)g.Y,
                (float)b.X,
                (float)b.Y,
                (float)wx,
                (float)wy,
                out float[] primariesXyz
            )
        )
            return false;
        ReadOnlySpan<float> luminances = primariesXyz.AsSpan(3, 3);
        Span<float> linear = stackalloc float[3];
        for (int i = 0; i < 3; i++)
        {
            linear[i] =
                c.Transfer == JxlTransfer.Pq
                    ? (float)JxlTransferFunctions.PqDisplayFromEncoded(10000.0f, input[i])
                    : (float)JxlTransferFunctions.HlgDisplayFromEncoded(input[i]);
        }
        if (c.Transfer == JxlTransfer.Pq)
            new JxlToneMapping.Rec2408ToneMapper((0.0f, 10000.0f), (0.0f, 250.0f), luminances).ToneMap(linear);
        else
            new JxlToneMapping.HlgOotf(300, 80, luminances).Apply(linear);
        JxlToneMapping.GamutMapScalar(linear, luminances, 0.3f);

        if (!AdaptToXyzD50((float)wx, (float)wy, out float[] chad))
            return false;
        float[] toXyzD50 = JxlMatrix.Mul3x3Matrix(chad, primariesXyz);
        Span<float> xyz = stackalloc float[3];
        for (int xyzC = 0; xyzC < 3; xyzC++)
        {
            for (int rgbC = 0; rgbC < 3; rgbC++)
                xyz[xyzC] += linear[rgbC] * toXyzD50[(xyzC * 3) + rgbC];
        }

        const float Xn = 0.964212f;
        const float Yn = 1;
        const float Zn = 0.825188f;
        float fX = LabF(xyz[0] / Xn);
        float fY = LabF(xyz[1] / Yn);
        float fZ = LabF(xyz[2] / Zn);
        pcsLabOut[0] = (byte)RoundF(255.0f * JxlToneMapping.Clamp((1.16f * fY) - .16f, 0.0f, 1.0f));
        pcsLabOut[1] = (byte)RoundF(128.0f + JxlToneMapping.Clamp(500 * (fX - fY), -128.0f, 127.0f));
        pcsLabOut[2] = (byte)RoundF(128.0f + JxlToneMapping.Clamp(200 * (fY - fZ), -128.0f, 127.0f));
        return true;
    }

    private static float LabF(float x)
    {
        const float Delta = (float)(6.0 / 29);
        return x <= Delta * Delta * Delta ? (x * (1 / (3 * Delta * Delta))) + (4.0f / 29) : MathF.Cbrt(x);
    }

    // C's lroundf and roundf: halves away from zero.
    private static float RoundF(float value) => MathF.Round(value, MidpointRounding.AwayFromZero);

    // CreateTableCurve<64, kPQ or kHLG>: the EOTF in 16 bits, tone mapped to 255 nits for PQ when asked.
    private static ushort[] CreateTableCurve(bool hlg, bool toneMap)
    {
        float third = 1.0f / 3;
        var toneMapper = new JxlToneMapping.Rec2408ToneMapper(
            (0.0f, PqIntensityTarget),
            (0.0f, DefaultIntensityTarget),
            [third, third, third]
        );
        var table = new ushort[TableCurveSize];
        Span<float> gray = stackalloc float[3];
        for (int i = 0; i < TableCurveSize; i++)
        {
            float x = (float)i / (TableCurveSize - 1);
            double dx = x;
            double y = hlg
                ? JxlTransferFunctions.HlgDisplayFromEncoded(dx)
                : JxlTransferFunctions.PqDisplayFromEncoded(PqIntensityTarget, dx);
            if (toneMap && !hlg && PqIntensityTarget > DefaultIntensityTarget)
            {
                float l = (float)(y * 10000 / PqIntensityTarget);
                gray[0] = gray[1] = gray[2] = l;
                toneMapper.ToneMap(gray);
                y = gray[0];
            }
            y =
                y < 0.0 ? 0.0
                : y > 1.0 ? 1.0
                : y;
            table[i] = (ushort)RoundF((float)(y * 65535.0));
        }
        return table;
    }

    private static bool CieXyzFromWhiteCieXy(double wx, double wy, out float[] xyz)
    {
        xyz = [];
        if (Math.Abs(wy) < 1e-12)
            return false;
        float factor = (float)(1 / wy);
        xyz = [(float)(wx * factor), 1, (float)((1 - wx - wy) * factor)];
        return true;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "ICC.1 defines the profile ID as the MD5 of the profile; it is a check, not security."
    )]
    private static byte[] Md5(byte[] data) => MD5.HashData(data);

    private static void EnsureSize(List<byte> bytes, int size)
    {
        while (bytes.Count < size)
            bytes.Add(0);
    }

    private static void WriteUint32(uint value, int pos, List<byte> icc)
    {
        EnsureSize(icc, pos + 4);
        icc[pos] = (byte)(value >> 24);
        icc[pos + 1] = (byte)(value >> 16);
        icc[pos + 2] = (byte)(value >> 8);
        icc[pos + 3] = (byte)value;
    }

    private static void WriteUint16(ushort value, int pos, List<byte> icc)
    {
        EnsureSize(icc, pos + 2);
        icc[pos] = (byte)(value >> 8);
        icc[pos + 1] = (byte)value;
    }

    private static void WriteUint8(byte value, int pos, List<byte> icc)
    {
        EnsureSize(icc, pos + 1);
        icc[pos] = value;
    }

    private static void WriteTag(string value, int pos, List<byte> icc)
    {
        EnsureSize(icc, pos + 4);
        for (int i = 0; i < 4; i++)
            icc[pos + i] = (byte)value[i];
    }

    private static bool WriteS15Fixed16(float value, int pos, List<byte> icc)
    {
        if (!(-32767.995f <= value && value <= 32767.995f))
            return false;
        int i = (int)RoundF(value * 65536.0f);
        WriteUint32(unchecked((uint)i), pos, icc);
        return true;
    }

    private static void CreateHeader(JxlColorEncoding c, List<byte> header)
    {
        const string Cmm = "jxl ";
        EnsureSize(header, 128);
        WriteUint32(0, 0, header);
        WriteTag(Cmm, 4, header);
        WriteUint32(0x04400000u, 8, header);
        WriteTag(c.ColorSpace == JxlColorSpace.Xyb ? "scnr" : "mntr", 12, header);
        WriteTag(c.ColorSpace == JxlColorSpace.Gray ? "GRAY" : "RGB ", 16, header);
        // An 8-bit 3D LUT to CIELAB is more compact than a 16-bit one to XYZ, which is linear.
        WriteTag(CanToneMap(c) ? "Lab " : "XYZ ", 20, header);

        // libjxl's placeholder date, 2019-12-01 00:00:00.
        WriteUint16(2019, 24, header);
        WriteUint16(12, 26, header);
        WriteUint16(1, 28, header);
        WriteUint16(0, 30, header);
        WriteUint16(0, 32, header);
        WriteUint16(0, 34, header);

        WriteTag("acsp", 36, header);
        WriteTag("APPL", 40, header);
        WriteUint32(0, 44, header);
        WriteUint32(0, 48, header);
        WriteUint32(0, 52, header);
        WriteUint32(0, 56, header);
        WriteUint32(0, 60, header);
        WriteUint32((uint)c.RenderingIntent, 64, header);

        WriteUint32(0x0000f6d6, 68, header);
        WriteUint32(0x00010000, 72, header);
        WriteUint32(0x0000d32d, 76, header);

        WriteTag(Cmm, 80, header);
    }

    private static void AddToTagTable(string tag, int offset, int size, List<byte> tagTable, List<int> offsets)
    {
        WriteTag(tag, tagTable.Count, tagTable);
        WriteUint32(0, tagTable.Count, tagTable);
        offsets.Add(offset);
        WriteUint32((uint)size, tagTable.Count, tagTable);
    }

    private static void FinalizeTag(List<byte> tags, ref int offset, ref int size)
    {
        while ((tags.Count & 3) != 0)
            tags.Add(0);
        offset += size;
        size = tags.Count - offset;
    }

    private static void CreateMlucTag(string text, List<byte> tags)
    {
        WriteTag("mluc", tags.Count, tags);
        WriteUint32(0, tags.Count, tags);
        WriteUint32(1, tags.Count, tags);
        WriteUint32(12, tags.Count, tags);
        WriteTag("enUS", tags.Count, tags);
        WriteUint32((uint)(text.Length * 2), tags.Count, tags);
        WriteUint32(28, tags.Count, tags);
        foreach (char ch in text)
        {
            tags.Add(0);
            tags.Add((byte)ch);
        }
    }

    private static bool CreateXyzTag(ReadOnlySpan<float> xyz, List<byte> tags)
    {
        WriteTag("XYZ ", tags.Count, tags);
        WriteUint32(0, tags.Count, tags);
        for (int i = 0; i < 3; i++)
        {
            if (!WriteS15Fixed16(xyz[i], tags.Count, tags))
                return false;
        }
        return true;
    }

    private static bool CreateChadTag(ReadOnlySpan<float> chad, List<byte> tags)
    {
        WriteTag("sf32", tags.Count, tags);
        WriteUint32(0, tags.Count, tags);
        for (int i = 0; i < 9; i++)
        {
            if (!WriteS15Fixed16(chad[i], tags.Count, tags))
                return false;
        }
        return true;
    }

    private static void MaybeCreateCicpTag(
        JxlColorEncoding c,
        List<byte> tags,
        ref int offset,
        ref int size,
        List<byte> tagTable,
        List<int> offsets
    )
    {
        if (c.ColorSpace != JxlColorSpace.Rgb)
            return;
        byte primaries;
        if (c.Primaries == JxlPrimaries.P3)
        {
            if (c.WhitePoint == JxlWhitePoint.D65)
                primaries = 12;
            else if (c.WhitePoint == JxlWhitePoint.Dci)
                primaries = 11;
            else
                return;
        }
        else if (c.Primaries != JxlPrimaries.Custom && c.WhitePoint == JxlWhitePoint.D65)
        {
            primaries = (byte)c.Primaries;
        }
        else
        {
            return;
        }
        if (c.Transfer is JxlTransfer.Unknown or JxlTransfer.Gamma)
            return;
        WriteTag("cicp", tags.Count, tags);
        WriteUint32(0, tags.Count, tags);
        WriteUint8(primaries, tags.Count, tags);
        WriteUint8((byte)c.Transfer, tags.Count, tags);
        WriteUint8(0, tags.Count, tags);
        WriteUint8(1, tags.Count, tags);
        FinalizeTag(tags, ref offset, ref size);
        AddToTagTable("cicp", offset, size, tagTable, offsets);
    }

    private static void CreateCurvTag(ReadOnlySpan<ushort> curve, List<byte> tags)
    {
        int pos = tags.Count;
        EnsureSize(tags, tags.Count + 12 + (curve.Length * 2));
        WriteTag("curv", pos, tags);
        WriteUint32(0, pos + 4, tags);
        WriteUint32((uint)curve.Length, pos + 8, tags);
        for (int i = 0; i < curve.Length; i++)
            WriteUint16(curve[i], pos + 12 + (i * 2), tags);
    }

    private static bool CreateParaTag(ReadOnlySpan<float> parameters, ushort curveType, List<byte> tags)
    {
        WriteTag("para", tags.Count, tags);
        WriteUint32(0, tags.Count, tags);
        WriteUint16(curveType, tags.Count, tags);
        WriteUint16(0, tags.Count, tags);
        foreach (float parameter in parameters)
        {
            if (!WriteS15Fixed16(parameter, tags.Count, tags))
                return false;
        }
        return true;
    }

    // The TRC of a profile without the HDR LUT; libjxl rounds each parameter from double to float.
    private static bool CreateTrc(JxlColorEncoding c, List<byte> tags)
    {
        switch (c.Transfer)
        {
            case JxlTransfer.Gamma:
                return CreateParaTag([(float)(1.0 / c.GammaValue)], 0, tags);
            case JxlTransfer.Hlg:
                CreateCurvTag(CreateTableCurve(hlg: true, CanToneMap(c)), tags);
                return true;
            case JxlTransfer.Pq:
                CreateCurvTag(CreateTableCurve(hlg: false, CanToneMap(c)), tags);
                return true;
            case JxlTransfer.Srgb:
                return CreateParaTag(
                    [(float)2.4, (float)(1.0 / 1.055), (float)(0.055 / 1.055), (float)(1.0 / 12.92), (float)0.04045],
                    3,
                    tags
                );
            case JxlTransfer.Bt709:
                return CreateParaTag(
                    [(float)(1.0 / 0.45), (float)(1.0 / 1.099), (float)(0.099 / 1.099), (float)(1.0 / 4.5), (float)0.081],
                    3,
                    tags
                );
            case JxlTransfer.Linear:
                return CreateParaTag([1.0f, 1.0f, 0.0f, 1.0f, 0.0f], 3, tags);
            case JxlTransfer.Dci:
                return CreateParaTag([(float)2.6, 1.0f, 0.0f, 1.0f, 0.0f], 3, tags);
            default:
                return false;
        }
    }

    private static bool CreateLutAtoBTagForHdr(JxlColorEncoding c, List<byte> tags)
    {
        WriteTag("mft1", tags.Count, tags);
        WriteUint32(0, tags.Count, tags);
        WriteUint8(3, tags.Count, tags);
        WriteUint8(3, tags.Count, tags);
        WriteUint8(LutDim, tags.Count, tags);
        WriteUint8(0, tags.Count, tags);

        // The matrix must be the identity when the input is not XYZ.
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
                WriteS15Fixed16(i == j ? 1.0f : 0.0f, tags.Count, tags);
        }

        for (int channel = 0; channel < 3; channel++)
        {
            for (int i = 0; i < 256; i++)
                WriteUint8((byte)i, tags.Count, tags);
        }

        Span<float> f = stackalloc float[3];
        Span<byte> pcsLabOut = stackalloc byte[3];
        for (int ix = 0; ix < LutDim; ix++)
        {
            for (int iy = 0; iy < LutDim; iy++)
            {
                for (int ib = 0; ib < LutDim; ib++)
                {
                    f[0] = ix * (1.0f / (LutDim - 1));
                    f[1] = iy * (1.0f / (LutDim - 1));
                    f[2] = ib * (1.0f / (LutDim - 1));
                    if (!ToneMapPixel(c, f, pcsLabOut))
                        return false;
                    foreach (byte val in pcsLabOut)
                        WriteUint8(val, tags.Count, tags);
                }
            }
        }

        for (int channel = 0; channel < 3; channel++)
        {
            for (int i = 0; i < 256; i++)
                WriteUint8((byte)i, tags.Count, tags);
        }
        return true;
    }

    // Some software (Apple Safari, Preview) requires a B2A tag.
    private static void CreateNoOpBToATag(List<byte> tags)
    {
        WriteTag("mBA ", tags.Count, tags);
        WriteUint32(0, tags.Count, tags);
        WriteUint8(3, tags.Count, tags);
        WriteUint8(3, tags.Count, tags);
        WriteUint16(0, tags.Count, tags);
        WriteUint32(32, tags.Count, tags);
        WriteUint32(0, tags.Count, tags);
        WriteUint32(0, tags.Count, tags);
        WriteUint32(0, tags.Count, tags);
        WriteUint32(0, tags.Count, tags);
        for (int i = 0; i < 3; i++)
            CreateParaTag([1.0f], 0, tags);
    }

    // These strings are baked into the description; libjxl forbids changing them.
    private static string ToString(JxlColorSpace colorSpace) =>
        colorSpace switch
        {
            JxlColorSpace.Rgb => "RGB",
            JxlColorSpace.Gray => "Gra",
            JxlColorSpace.Xyb => "XYB",
            JxlColorSpace.Unknown => "CS?",
            _ => "Invalid",
        };

    private static string ToString(JxlWhitePoint whitePoint) =>
        whitePoint switch
        {
            JxlWhitePoint.D65 => "D65",
            JxlWhitePoint.Custom => "Cst",
            JxlWhitePoint.E => "EER",
            JxlWhitePoint.Dci => "DCI",
            _ => "Invalid",
        };

    private static string ToString(JxlPrimaries primaries) =>
        primaries switch
        {
            JxlPrimaries.Srgb => "SRG",
            JxlPrimaries.Bt2100 => "202",
            JxlPrimaries.P3 => "DCI",
            JxlPrimaries.Custom => "Cst",
            _ => "Invalid",
        };

    private static string ToString(JxlTransfer transfer) =>
        transfer switch
        {
            JxlTransfer.Srgb => "SRG",
            JxlTransfer.Linear => "Lin",
            JxlTransfer.Bt709 => "709",
            JxlTransfer.Pq => "PeQ",
            JxlTransfer.Hlg => "HLG",
            JxlTransfer.Dci => "DCI",
            JxlTransfer.Unknown => "TF?",
            _ => "Invalid",
        };

    private static string ToString(JxlRenderingIntent renderingIntent) =>
        renderingIntent switch
        {
            JxlRenderingIntent.Perceptual => "Per",
            JxlRenderingIntent.Relative => "Rel",
            JxlRenderingIntent.Saturation => "Sat",
            JxlRenderingIntent.Absolute => "Abs",
            _ => "Invalid",
        };
}
