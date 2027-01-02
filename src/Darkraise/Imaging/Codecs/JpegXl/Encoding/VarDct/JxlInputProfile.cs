// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/cms/jxl_cms.cc, color_encoding_cms.h, transfer_functions-inl.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// The colour space of a lossy picture's samples, on its way to linear light.
internal sealed class JxlInputProfile
{
    private const int Lanes = 8;

    // libjxl takes two chromaticities or exponents for the same at this distance (ApproxEq).
    private const double Tolerance = 1e-3;

    private const double MaxGamma = 8192;

    // Null when the samples are sRGB's or linear light with its primaries, which need no profile.
    private readonly Colorimetry? _colorimetry;

    // Linear samples to linear light with sRGB primaries, row by row; empty when the two are the same.
    private readonly float[] _toSrgb;

    private JxlInputProfile(JxlColorEncoding encoding, Colorimetry? colorimetry)
    {
        Encoding = encoding;
        bool srgbColours =
            !encoding.WantIcc
            && encoding.WhitePoint == JxlWhitePoint.D65
            && (!encoding.HasPrimaries || encoding.Primaries == JxlPrimaries.Srgb);
        bool known = srgbColours && encoding.Transfer is JxlTransfer.Srgb or JxlTransfer.Linear;
        _colorimetry = known ? null : colorimetry;
        _toSrgb = _colorimetry?.Matrix is { } matrix ? ToSrgb(matrix) : [];
    }

    // What the file states: the enumerated or custom primaries, white point and transfer function when they describe the
    // profile, as libjxl finds them, else an encoding with WantIcc and the profile follows. A decoder without colour
    // management gives the picture back in a stated space, but in linear sRGB when it finds a profile.
    public JxlColorEncoding Encoding { get; }

    // The transfer functions a profile is compared with, in libjxl's order.
    private static ReadOnlySpan<JxlTransfer> Transfers =>
        [JxlTransfer.Bt709, JxlTransfer.Linear, JxlTransfer.Srgb, JxlTransfer.Pq, JxlTransfer.Dci, JxlTransfer.Hlg];

    private static ReadOnlySpan<float> D50 => [0.96420288f, 1.0f, 0.82490540f];

    private static ReadOnlySpan<float> LmsFromXyz =>
        [0.8951f, 0.2664f, -0.1614f, -0.7502f, 1.7135f, 0.0367f, 0.0389f, -0.0685f, 1.0296f];

    private static ReadOnlySpan<float> XyzFromLms =>
        [0.9869929f, -0.1470543f, 0.1599627f, 0.4323053f, 0.5183603f, 0.0492912f, -0.0085287f, 0.0400428f, 0.9684867f];

    public static JxlInputProfile Srgb(bool gray) =>
        new(JxlColorEncoding.Srgb with { ColorSpace = gray ? JxlColorSpace.Gray : JxlColorSpace.Rgb }, null);

    // A gray profile with a curve or an RGB one with a matrix and curves; null for every other profile, one with a lookup
    // table beside them included, and for PQ and HLG, whether a cicp tag or the curves say so. A damaged profile gives
    // null too.
    public static JxlInputProfile? Read(ReadOnlySpan<byte> icc)
    {
        if (
            Colorimetry.Read(icc) is not { } colorimetry
            || Describe(colorimetry) is not { Transfer: not (JxlTransfer.Pq or JxlTransfer.Hlg) } encoding
        )
        {
            return null;
        }

        // The samples of a stated space follow the statement, not the file's own rounding of it: libjxl converts from the
        // profile it writes for the encoding.
        return encoding.WantIcc
            ? new JxlInputProfile(encoding, colorimetry)
            : new JxlInputProfile(encoding, Colorimetry.Read(JxlIccProfiles.Create(encoding))!);
    }

    // One row of samples, 0 to maxValue, to linear light with sRGB primaries: 1.0 is the profile's white and values
    // outside 0 to 1 are kept. A gray picture passes the same row three times.
    public void Linearize(
        ReadOnlySpan<ushort> red,
        ReadOnlySpan<ushort> green,
        ReadOnlySpan<ushort> blue,
        int maxValue,
        Span<float> linearRed,
        Span<float> linearGreen,
        Span<float> linearBlue
    )
    {
        if (Encoding.ColorSpace == JxlColorSpace.Gray)
        {
            Linearize(red, 0, maxValue, linearRed);
            linearRed[..red.Length].CopyTo(linearGreen);
            linearRed[..red.Length].CopyTo(linearBlue);
            return;
        }

        Linearize(red, 0, maxValue, linearRed);
        Linearize(green, 1, maxValue, linearGreen);
        Linearize(blue, 2, maxValue, linearBlue);
        if (_toSrgb.Length > 0)
        {
            ToSrgb(linearRed[..red.Length], linearGreen[..red.Length], linearBlue[..red.Length]);
        }
    }

    private void Linearize(ReadOnlySpan<ushort> samples, int channel, int maxValue, Span<float> linear)
    {
        linear = linear[..samples.Length];
        if (_colorimetry is not null)
        {
            float[] table = _colorimetry.Curves[channel].Table(maxValue);
            for (int i = 0; i < samples.Length; i++)
            {
                linear[i] = table[samples[i]];
            }
        }
        else if (Encoding.Transfer == JxlTransfer.Linear)
        {
            float scale = 1.0f / maxValue;
            for (int i = 0; i < samples.Length; i++)
            {
                linear[i] = samples[i] * scale;
            }
        }
        else
        {
            FromSrgb(samples, 1.0f / maxValue, linear);
        }
    }

    // The encoding that states the profile (JxlCmsSetFieldsFromICC, then DecideIfWantICC); null when libjxl refuses the
    // profile.
    private static JxlColorEncoding? Describe(Colorimetry colorimetry)
    {
        JxlColorEncoding encoding = JxlColorEncoding.Srgb with
        {
            ColorSpace = colorimetry.Matrix is null ? JxlColorSpace.Gray : JxlColorSpace.Rgb,
            RenderingIntent = colorimetry.Intent,
        };
        if (colorimetry.CodingPoints is { } points)
        {
            encoding = encoding with { Transfer = (JxlTransfer)points.Transfer };
            if (encoding.Transfer is JxlTransfer.Pq or JxlTransfer.Hlg)
            {
                return encoding;
            }

            if (colorimetry.Matrix is not null && WithCodingPoints(encoding, points) is { } stated)
            {
                return stated;
            }
        }

        (double X, double Y)? white = UnadaptedWhitePoint(colorimetry);
        if (white is null || WithWhitePoint(encoding, white.Value) is not { } withWhite)
        {
            return null;
        }

        JxlColorEncoding? space = withWhite.HasPrimaries ? IdentifyPrimaries(colorimetry, white.Value, withWhite) : withWhite;
        return space is null ? null : DetectTransferFunction(colorimetry, space);
    }

    // ApplyCICP: H.273's code points when the format has them, null otherwise.
    private static JxlColorEncoding? WithCodingPoints(
        JxlColorEncoding encoding,
        (byte Primaries, byte Transfer, byte Matrix, byte FullRange) points
    )
    {
        const byte p3D65 = 12;
        if (
            points is not { Matrix: 0, FullRange: 1 }
            || encoding.Transfer is not (JxlTransfer.Bt709 or JxlTransfer.Linear or JxlTransfer.Srgb or JxlTransfer.Dci)
        )
        {
            return null;
        }

        return points.Primaries switch
        {
            (byte)JxlPrimaries.Srgb or (byte)JxlPrimaries.Bt2100 => encoding with { Primaries = (JxlPrimaries)points.Primaries },
            (byte)JxlPrimaries.P3 => encoding with { WhitePoint = JxlWhitePoint.Dci, Primaries = JxlPrimaries.P3 },
            p3D65 => encoding with { Primaries = JxlPrimaries.P3 },
            _ => null,
        };
    }

    // The white point the profile was made for: the media white point, before its adaptation to D50.
    private static (double X, double Y)? UnadaptedWhitePoint(Colorimetry colorimetry)
    {
        if (colorimetry.Adaptation is not { } adaptation)
        {
            return Chromaticity(colorimetry.White);
        }

        float[] inverse = [.. adaptation];
        return JxlMatrix.Inv3x3Matrix(inverse) ? Chromaticity(JxlMatrix.Mul3x3Vector(inverse, colorimetry.White)) : null;
    }

    private static JxlColorEncoding? IdentifyPrimaries(
        Colorimetry colorimetry,
        (double X, double Y) white,
        JxlColorEncoding encoding
    )
    {
        float[] inverse;
        if (colorimetry.Adaptation is { } adaptation)
        {
            inverse = [.. adaptation];
            if (!JxlMatrix.Inv3x3Matrix(inverse))
            {
                return null;
            }
        }
        else
        {
            // Bradford's adaptation from D50 back to the white point.
            float scale = (float)(1 / white.Y);
            float[] whiteXyz = [(float)(white.X * scale), 1, (float)((1 - white.X - white.Y) * scale)];
            float[] from = JxlMatrix.Mul3x3Vector(LmsFromXyz, D50);
            float[] to = JxlMatrix.Mul3x3Vector(LmsFromXyz, whiteXyz);
            float[] gains = [to[0] / from[0], 0, 0, 0, to[1] / from[1], 0, 0, 0, to[2] / from[2]];
            inverse = JxlMatrix.Mul3x3Matrix(JxlMatrix.Mul3x3Matrix(XyzFromLms, gains), LmsFromXyz);
        }

        return WithPrimaries(
            encoding,
            Chromaticity(JxlMatrix.Mul3x3Vector(inverse, colorimetry.ToXyz(1, 0, 0))),
            Chromaticity(JxlMatrix.Mul3x3Vector(inverse, colorimetry.ToXyz(0, 1, 0))),
            Chromaticity(JxlMatrix.Mul3x3Vector(inverse, colorimetry.ToXyz(0, 0, 1)))
        );
    }

    // The first function whose profile, as libjxl writes it, gives the same colours. A sampled curve is compared with
    // the enumerated ones only.
    private static JxlColorEncoding DetectTransferFunction(Colorimetry colorimetry, JxlColorEncoding encoding)
    {
        if (
            colorimetry.Curves.All(curve => curve.Gamma is not null)
            && WithGamma(encoding, 1.0f / colorimetry.Curves[0].Gamma!.Value) is { } withGamma
            && States(withGamma, colorimetry)
        )
        {
            return withGamma;
        }

        foreach (JxlTransfer transfer in Transfers)
        {
            JxlColorEncoding candidate = encoding with { Transfer = transfer };
            if (States(ByCurves(candidate), colorimetry))
            {
                return candidate;
            }
        }

        return JxlColorEncoding.Srgb with
        {
            WantIcc = true,
            ColorSpace = encoding.ColorSpace,
        };
    }

    // The encoding as one whose profile has a matrix and curves. libjxl writes a tone-mapping table alone for PQ and HLG
    // with primaries it has a name for, which no profile's curves can equal; with the same primaries as numbers it writes
    // the function.
    private static JxlColorEncoding ByCurves(JxlColorEncoding encoding)
    {
        if (
            !encoding.HasPrimaries
            || encoding.Primaries == JxlPrimaries.Custom
            || encoding.Transfer is not (JxlTransfer.Pq or JxlTransfer.Hlg)
        )
        {
            return encoding;
        }

        var (red, green, blue) = encoding.PrimariesXy;
        return encoding with
        {
            Primaries = JxlPrimaries.Custom,
            Red = Custom(red)!.Value,
            Green = Custom(green)!.Value,
            Blue = Custom(blue)!.Value,
        };
    }

    // IsApproximatelyEqual.
    private static bool States(JxlColorEncoding encoding, Colorimetry colorimetry) =>
        JxlIccProfiles.Create(encoding) is { } icc && Colorimetry.Read(icc) is { } stated && stated.LooksLike(colorimetry);

    private static (double X, double Y) Chromaticity(float[] xyz)
    {
        float factor = 1.0f / (xyz[0] + xyz[1] + xyz[2]);
        return (xyz[0] * factor, xyz[1] * factor);
    }

    private static bool Same(double a, double b) => Math.Abs(a - b) <= Tolerance;

    private static bool Same((double X, double Y) a, (double X, double Y) b) => Same(a.X, b.X) && Same(a.Y, b.Y);

    private static JxlColorEncoding? WithWhitePoint(JxlColorEncoding encoding, (double X, double Y) white)
    {
        foreach (JxlWhitePoint known in (ReadOnlySpan<JxlWhitePoint>)[JxlWhitePoint.D65, JxlWhitePoint.E, JxlWhitePoint.Dci])
        {
            JxlColorEncoding candidate = encoding with { WhitePoint = known };
            if (Same(candidate.WhitePointXy, white))
            {
                return candidate;
            }
        }

        return Custom(white) is { } custom ? encoding with { WhitePoint = JxlWhitePoint.Custom, White = custom } : null;
    }

    private static JxlColorEncoding? WithPrimaries(
        JxlColorEncoding encoding,
        (double X, double Y) red,
        (double X, double Y) green,
        (double X, double Y) blue
    )
    {
        foreach (JxlPrimaries known in (ReadOnlySpan<JxlPrimaries>)[JxlPrimaries.Srgb, JxlPrimaries.Bt2100, JxlPrimaries.P3])
        {
            JxlColorEncoding candidate = encoding with { Primaries = known };
            var (knownRed, knownGreen, knownBlue) = candidate.PrimariesXy;
            if (Same(knownRed, red) && Same(knownGreen, green) && Same(knownBlue, blue))
            {
                return candidate;
            }
        }

        return Custom(red) is { } customRed && Custom(green) is { } customGreen && Custom(blue) is { } customBlue
            ? encoding with
            {
                Primaries = JxlPrimaries.Custom,
                Red = customRed,
                Green = customGreen,
                Blue = customBlue,
            }
            : null;
    }

    // Customxy::SetValue: millionths in 22 bits; null for a coordinate that is not finite, out of their range or 0, which
    // libjxl refuses in the rounded numbers too.
    private static JxlCustomXy? Custom((double X, double Y) xy)
    {
        const float min = -0x200000;
        const float max = 0x1FFFFF;
        float x = MathF.Round((float)(xy.X * 1e6), MidpointRounding.AwayFromZero);
        float y = MathF.Round((float)(xy.Y * 1e6), MidpointRounding.AwayFromZero);
        return x is >= min and <= max and not 0 && y is >= min and <= max and not 0 ? new JxlCustomXy((int)x, (int)y) : null;
    }

    // CustomTransferFunction::SetGamma; gamma is the exponent from light to samples.
    private static JxlColorEncoding? WithGamma(JxlColorEncoding encoding, double gamma)
    {
        if (gamma is not (>= 1 / MaxGamma and <= 1))
        {
            return null;
        }

        return Same(gamma, 1) ? encoding with { Transfer = JxlTransfer.Linear }
            : Same(gamma, 1 / 2.6) ? encoding with { Transfer = JxlTransfer.Dci }
            : encoding with
            {
                Transfer = JxlTransfer.Gamma,
                Gamma = (uint)MathF.Round((float)(gamma * JxlColorEncoding.GammaMul), MidpointRounding.AwayFromZero),
            };
    }

    private static float[] ToSrgb(float[] matrix)
    {
        float[] srgb = Colorimetry.Read(JxlIccProfiles.Create(JxlColorEncoding.LinearSrgb(gray: false)))!.Matrix!;
        if (matrix.AsSpan().SequenceEqual(srgb))
        {
            return [];
        }

        JxlMatrix.Inv3x3Matrix(srgb);
        return JxlMatrix.Mul3x3Matrix(srgb, matrix);
    }

    private void ToSrgb(Span<float> red, Span<float> green, Span<float> blue)
    {
        float[] m = _toSrgb;
        for (int i = 0; i < red.Length; i++)
        {
            float r = red[i];
            float g = green[i];
            float b = blue[i];
            red[i] = (m[0] * r) + (m[1] * g) + (m[2] * b);
            green[i] = (m[3] * r) + (m[4] * g) + (m[5] * b);
            blue[i] = (m[6] * r) + (m[7] * g) + (m[8] * b);
        }
    }

    // TF_SRGB::DisplayFromEncoded: a rational polynomial, not the power function. The reference's samples come from it.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void FromSrgb(ReadOnlySpan<ushort> samples, float scale, Span<float> linear)
    {
        int whole = samples.Length & ~(Lanes - 1);
        ref ushort source = ref MemoryMarshal.GetReference(samples);
        ref float target = ref MemoryMarshal.GetReference(linear);
        for (nuint i = 0; i < (nuint)whole; i += Lanes)
        {
            JxlFloat8.Store(FromSrgb(Vector128.LoadUnsafe(ref source, i), scale), ref target, i);
        }

        if (whole < samples.Length)
        {
            Span<ushort> tail = stackalloc ushort[Lanes];
            tail.Clear();
            samples[whole..].CopyTo(tail);
            Span<float> last = stackalloc float[Lanes];
            JxlFloat8.Store(FromSrgb(Vector128.Create<ushort>(tail), scale), last);
            last[..(samples.Length - whole)].CopyTo(linear[whole..]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static JxlFloat8 FromSrgb(Vector128<ushort> samples, float scale)
    {
        Vector256<uint> wide = Vector256.Create(Vector128.WidenLower(samples), Vector128.WidenUpper(samples));
        JxlFloat8 x = new JxlFloat8(Vector256.ConvertToSingle(wide.AsInt32())) * JxlFloat8.Splat(scale);
        JxlFloat8 numerator = JxlFloat8.MulAdd(JxlFloat8.Splat(8.210152774e-01f), x, JxlFloat8.Splat(7.961564959e-01f));
        numerator = JxlFloat8.MulAdd(numerator, x, JxlFloat8.Splat(1.624820318e-01f));
        numerator = JxlFloat8.MulAdd(numerator, x, JxlFloat8.Splat(1.043637593e-02f));
        numerator = JxlFloat8.MulAdd(numerator, x, JxlFloat8.Splat(2.200248328e-04f));
        JxlFloat8 denominator = JxlFloat8.MulAdd(JxlFloat8.Splat(6.521209011e-03f), x, JxlFloat8.Splat(-5.512498495e-02f));
        denominator = JxlFloat8.MulAdd(denominator, x, JxlFloat8.Splat(4.987528350e-01f));
        denominator = JxlFloat8.MulAdd(denominator, x, JxlFloat8.Splat(1.076976492e+00f));
        denominator = JxlFloat8.MulAdd(denominator, x, JxlFloat8.Splat(2.631846970e-01f));
        return JxlFloat8.IfLessOrEqual(x, JxlFloat8.Splat(0.04045f), x * JxlFloat8.Splat(1.0f / 12.92f), numerator / denominator);
    }

    // What a matrix and curves profile, or a gray one with a curve, says of its colours. The profile is untrusted: every
    // offset, size and count is checked, and a damaged one is read as none.
    private sealed class Colorimetry
    {
        private const int HeaderSize = 132;
        private const int TagEntrySize = 12;
        private const int MaxVersion = 4;

        // A curve that ends above what an s15Fixed16Number holds is damage, not a colour.
        private const float MaxLinear = 32768;

        private Colorimetry(JxlRenderingIntent intent, float[] white, float[]? adaptation, float[]? matrix, ToneCurve[] curves)
        {
            Intent = intent;
            White = white;
            Adaptation = adaptation;
            Matrix = matrix;
            Curves = curves;
        }

        public JxlRenderingIntent Intent { get; }

        // The media white point, XYZ.
        public float[] White { get; }

        // The chromatic adaptation the colorants went through, row by row; null when the profile does not say.
        public float[]? Adaptation { get; }

        // Linear samples to XYZ under D50, row by row; null for a gray profile.
        public float[]? Matrix { get; }

        // Red, green and blue; one curve for a gray profile.
        public ToneCurve[] Curves { get; }

        // The code points of the cicp tag; null without one.
        public (byte Primaries, byte Transfer, byte Matrix, byte FullRange)? CodingPoints { get; private init; }

        public static Colorimetry? Read(ReadOnlySpan<byte> icc)
        {
            if (icc.Length < HeaderSize || BinaryPrimitives.ReadUInt32BigEndian(icc) is < HeaderSize or > int.MaxValue)
            {
                return null;
            }

            int size = BinaryPrimitives.ReadInt32BigEndian(icc);
            if (size > icc.Length)
            {
                return null;
            }

            icc = icc[..size];
            uint space = BinaryPrimitives.ReadUInt32BigEndian(icc[16..]);
            bool gray = space == Signature("GRAY");
            uint connection = BinaryPrimitives.ReadUInt32BigEndian(icc[20..]);
            bool connects = connection == Signature("XYZ ") || (connection == Signature("Lab ") && !gray);

            // Some files hold the intent in little-endian order, which libjxl accepts.
            uint intent = Math.Min(
                BinaryPrimitives.ReadUInt32BigEndian(icc[64..]),
                BinaryPrimitives.ReadUInt32LittleEndian(icc[64..])
            );
            if (
                icc[8] > MaxVersion
                || (!gray && space != Signature("RGB "))
                || !connects
                || BinaryPrimitives.ReadUInt32BigEndian(icc[36..]) != Signature("acsp")
                || intent > (uint)JxlRenderingIntent.Absolute
                || !IsD50(icc[68..])
                || !HasSoundTags(icc)
            )
            {
                return null;
            }

            // The colours of a profile are its table's, whatever matrix and curves are beside it. A2B2 alone is no such
            // table: skcms reads the first two only.
            if (!Tag(icc, "A2B0").IsEmpty || !Tag(icc, "A2B1").IsEmpty || ReadXyz(icc, "wtpt") is not { } white)
            {
                return null;
            }

            float[]? adaptation = ReadAdaptation(icc);
            ReadOnlySpan<byte> cicp = Tag(icc, "cicp");
            if (!cicp.IsEmpty && (cicp.Length < 12 || !cicp.StartsWith("cicp"u8)))
            {
                return null;
            }

            (byte, byte, byte, byte)? codingPoints = cicp.IsEmpty ? null : (cicp[8], cicp[9], cicp[10], cicp[11]);
            if (gray)
            {
                return ReadCurve(icc, "kTRC") is { } curve
                    ? new Colorimetry((JxlRenderingIntent)intent, white, adaptation, null, [curve])
                    {
                        CodingPoints = codingPoints,
                    }
                    : null;
            }

            if (
                ReadXyz(icc, "rXYZ") is not { } red
                || ReadXyz(icc, "gXYZ") is not { } green
                || ReadXyz(icc, "bXYZ") is not { } blue
                || ReadCurve(icc, "rTRC") is not { } redCurve
                || ReadCurve(icc, "gTRC") is not { } greenCurve
                || ReadCurve(icc, "bTRC") is not { } blueCurve
            )
            {
                return null;
            }

            float[] matrix = [red[0], green[0], blue[0], red[1], green[1], blue[1], red[2], green[2], blue[2]];
            return new Colorimetry((JxlRenderingIntent)intent, white, adaptation, matrix, [redCurve, greenCurve, blueCurve])
            {
                CodingPoints = codingPoints,
            };
        }

        // One colour of the profile, 0 to 1 per channel, as XYZ under D50.
        public float[] ToXyz(float red, float green, float blue) =>
            Matrix is null
                ? throw new InvalidOperationException("A gray profile has no colorants.")
                : JxlMatrix.Mul3x3Vector(Matrix, [Curves[0].Evaluate(red), Curves[1].Evaluate(green), Curves[2].Evaluate(blue)]);

        // Whether both give the same colours to a step of eight bits. Every byte value is tried in every channel, in 256
        // colours that spread over the cube.
        public bool LooksLike(Colorimetry other)
        {
            if ((Matrix is null) != (other.Matrix is null))
            {
                return false;
            }

            Span<int> mine = stackalloc int[3];
            Span<int> theirs = stackalloc int[3];
            for (int i = 0; i < 256; i++)
            {
                int green = ((i * 167) + 13) & 255;
                int blue = ((i * 59) + 101) & 255;
                Quantized(i, green, blue, mine);
                other.Quantized(i, green, blue, theirs);
                for (int c = 0; c < 3; c++)
                {
                    if (Math.Abs(mine[c] - theirs[c]) > 1)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private void Quantized(int red, int green, int blue, Span<int> xyz)
        {
            const int max = byte.MaxValue;
            if (Matrix is null)
            {
                xyz.Clear();
                xyz[0] = Quantize(Curves[0].Table(max)[red]);
                return;
            }

            float r = Curves[0].Table(max)[red];
            float g = Curves[1].Table(max)[green];
            float b = Curves[2].Table(max)[blue];
            for (int i = 0; i < 3; i++)
            {
                xyz[i] = Quantize((Matrix[3 * i] * r) + (Matrix[(3 * i) + 1] * g) + (Matrix[(3 * i) + 2] * b));
            }
        }

        private static int Quantize(float value) => (int)((Math.Clamp(value, 0, 1) * byte.MaxValue) + 0.5f);

        private static uint Signature(string name) =>
            ((uint)name[0] << 24) | ((uint)name[1] << 16) | ((uint)name[2] << 8) | name[3];

        private static float Fixed(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadInt32BigEndian(bytes) * (1.0f / 65536);

        private static bool IsD50(ReadOnlySpan<byte> illuminant) =>
            Math.Abs(Fixed(illuminant) - 0.9642f) <= 0.01f
            && Math.Abs(Fixed(illuminant[4..]) - 1.0f) <= 0.01f
            && Math.Abs(Fixed(illuminant[8..]) - 0.8249f) <= 0.01f;

        private static bool HasSoundTags(ReadOnlySpan<byte> icc)
        {
            uint count = BinaryPrimitives.ReadUInt32BigEndian(icc[128..]);
            if (count > (uint)(icc.Length - HeaderSize) / TagEntrySize)
            {
                return false;
            }

            for (int i = 0; i < (int)count; i++)
            {
                ReadOnlySpan<byte> entry = icc.Slice(HeaderSize + (i * TagEntrySize), TagEntrySize);
                uint offset = BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
                uint size = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
                if (size < 4 || (ulong)offset + size > (ulong)icc.Length)
                {
                    return false;
                }
            }

            return true;
        }

        // The bytes of the first tag of that name, at least four; empty when the profile has none.
        private static ReadOnlySpan<byte> Tag(ReadOnlySpan<byte> icc, string name)
        {
            uint count = BinaryPrimitives.ReadUInt32BigEndian(icc[128..]);
            for (int i = 0; i < (int)count; i++)
            {
                ReadOnlySpan<byte> entry = icc.Slice(HeaderSize + (i * TagEntrySize), TagEntrySize);
                if (BinaryPrimitives.ReadUInt32BigEndian(entry) == Signature(name))
                {
                    return icc.Slice(
                        (int)BinaryPrimitives.ReadUInt32BigEndian(entry[4..]),
                        (int)BinaryPrimitives.ReadUInt32BigEndian(entry[8..])
                    );
                }
            }

            return default;
        }

        private static float[]? ReadXyz(ReadOnlySpan<byte> icc, string name)
        {
            ReadOnlySpan<byte> tag = Tag(icc, name);
            return tag.Length >= 20 && tag.StartsWith("XYZ "u8) ? [Fixed(tag[8..]), Fixed(tag[12..]), Fixed(tag[16..])] : null;
        }

        private static float[]? ReadAdaptation(ReadOnlySpan<byte> icc)
        {
            ReadOnlySpan<byte> tag = Tag(icc, "chad");
            if (tag.Length < 44 || !tag.StartsWith("sf32"u8))
            {
                return null;
            }

            var matrix = new float[9];
            for (int i = 0; i < matrix.Length; i++)
            {
                matrix[i] = Fixed(tag[(8 + (4 * i))..]);
            }

            return matrix;
        }

        private static ToneCurve? ReadCurve(ReadOnlySpan<byte> icc, string name)
        {
            ReadOnlySpan<byte> tag = Tag(icc, name);
            ToneCurve? curve =
                tag.Length < 12 ? null
                : tag.StartsWith("para"u8) ? ReadParametricCurve(tag)
                : tag.StartsWith("curv"u8) ? ReadSampledCurve(tag)
                : null;
            return curve is not null && Math.Abs(curve.Evaluate(0)) <= MaxLinear && Math.Abs(curve.Evaluate(1)) <= MaxLinear
                ? curve
                : null;
        }

        private static ToneCurve? ReadSampledCurve(ReadOnlySpan<byte> tag)
        {
            uint count = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
            if (count > ToneCurve.MaxSamples || tag.Length < 12 + (2 * (long)count))
            {
                return null;
            }

            if (count == 0)
            {
                return ToneCurve.Parametric(1, 1, 0, 0, 0, 0, 0);
            }

            if (count == 1)
            {
                return ToneCurve.Parametric(BinaryPrimitives.ReadUInt16BigEndian(tag[12..]) * (1.0f / 256), 1, 0, 0, 0, 0, 0);
            }

            var samples = new ushort[count];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = BinaryPrimitives.ReadUInt16BigEndian(tag[(12 + (2 * i))..]);
            }

            return ToneCurve.Sampled(samples);
        }

        private static ToneCurve? ReadParametricCurve(ReadOnlySpan<byte> tag)
        {
            ReadOnlySpan<byte> parameterCounts = [1, 3, 4, 5, 7];
            int type = BinaryPrimitives.ReadUInt16BigEndian(tag[8..]);
            if (type >= parameterCounts.Length || tag.Length < 12 + (4 * parameterCounts[type]))
            {
                return null;
            }

            Span<float> p = stackalloc float[7];
            p.Clear();
            for (int i = 0; i < parameterCounts[type]; i++)
            {
                p[i] = Fixed(tag[(12 + (4 * i))..]);
            }

            return type switch
            {
                0 => ToneCurve.Parametric(p[0], 1, 0, 0, 0, 0, 0),
                1 => ToneCurve.Parametric(p[0], p[1], p[2], 0, -p[2] / p[1], 0, 0),
                2 => ToneCurve.Parametric(p[0], p[1], p[2], 0, -p[2] / p[1], p[3], p[3]),
                _ => ToneCurve.Parametric(p[0], p[1], p[2], p[3], p[4], p[5], p[6]),
            };
        }
    }

    // A profile's curve from a sample, 0 to 1, to linear light: ICC's parametric function
    //     (a x + b)^g + e from d on, c x + f below it,
    // or samples with straight lines between them.
    private sealed class ToneCurve
    {
        public const int MaxSamples = 65536;

        private readonly float _g;
        private readonly float _a;
        private readonly float _b;
        private readonly float _c;
        private readonly float _d;
        private readonly float _e;
        private readonly float _f;
        private readonly ushort[]? _samples;
        private float[] _table = [];

        private ToneCurve(float g, float a, float b, float c, float d, float e, float f, ushort[]? samples)
        {
            _g = g;
            _a = a;
            _b = b;
            _c = c;
            _d = d;
            _e = e;
            _f = f;
            _samples = samples;
        }

        // g when the curve is x^g and nothing else.
        public float? Gamma => _samples is null && _a == 1 && _b == 0 && _d == 0 && _e == 0 && _f == 0 ? _g : null;

        // Null when the function is not one of rising light: a, c, d and g are at least 0, and so is a d + b.
        public static ToneCurve? Parametric(float g, float a, float b, float c, float d, float e, float f) =>
            float.IsFinite(d) && a >= 0 && c >= 0 && d >= 0 && g >= 0 && (a * d) + b >= 0
                ? new ToneCurve(g, a, b, c, d, e, f, null)
                : null;

        public static ToneCurve Sampled(ushort[] samples) => new(0, 0, 0, 0, 0, 0, 0, samples);

        public float Evaluate(float x)
        {
            if (_samples is not null)
            {
                float position = x * (_samples.Length - 1);
                int low = (int)position;
                int high = Math.Min(low + 1, _samples.Length - 1);
                float first = _samples[low] * (1.0f / ushort.MaxValue);
                float second = _samples[high] * (1.0f / ushort.MaxValue);
                return first + ((second - first) * (position - low));
            }

            if (x < _d)
            {
                return (_c * x) + _f;
            }

            float power = (_a * x) + _b;
            return (power <= 0 ? 0 : (float)Math.Pow(power, _g)) + _e;
        }

        // The curve at every integer sample 0 to maxValue; kept until another maxValue is asked for.
        public float[] Table(int maxValue)
        {
            float[] table = _table;
            if (table.Length != maxValue + 1)
            {
                float scale = 1.0f / maxValue;
                table = new float[maxValue + 1];
                for (int i = 0; i < table.Length; i++)
                {
                    table[i] = Evaluate(i * scale);
                }

                _table = table;
            }

            return table;
        }
    }
}
