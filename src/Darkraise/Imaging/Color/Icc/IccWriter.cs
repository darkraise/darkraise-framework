using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// Writes a built-in profile as ICC v4 bytes: a display profile with its colourants and parametric curves, or the
/// D50 Lab colour-space profile with identity tables. The bytes depend on nothing but the profile, so two calls
/// return the same bytes: the creation date is fixed and the creator and profile-id fields are zero.
/// </summary>
internal static class IccWriter
{
    private const int HeaderBytes = 128;
    private const uint Version = 0x04400000;
    private const uint Copyright = 0x63707274;

    private const string CopyrightText = "No copyright, use freely";

    // The connection space's illuminant as every v4 profile's header stores it.
    private static readonly int[] D50 = [0x0000F6D6, 0x00010000, 0x0000D32D];

    /// <summary>True for a matrix profile whose tone curves <see cref="Write"/> can store: sRGB's or a gamma.</summary>
    internal static bool CanWrite(ColorProfile profile)
    {
        if (!profile.IsMatrixShaper)
            return false;
        ToneCurveSet trc = profile.Trc;
        return Writable(trc.Red) && Writable(trc.Green) && Writable(trc.Blue);

        static bool Writable(ToneCurve curve) => curve is SrgbToneCurve or GammaToneCurve;
    }

    /// <summary>The v4 bytes of a profile that has none of its own.</summary>
    /// <exception cref="InvalidOperationException">A tone curve is neither sRGB's nor a gamma.</exception>
    internal static byte[] Write(ColorProfile builtIn)
    {
        ArgumentNullException.ThrowIfNull(builtIn);
        if (builtIn.ColorSpace == ColorSpaceClass.Lab)
            return LabD50(builtIn.Description);

        // Rows of the D50 colourant matrix: each colourant is a column.
        double[] colorants = Elements(Matrix3.BradfordD50ToD65.Inverse().Multiply(builtIn.RgbToXyz));
        ToneCurveSet trc = builtIn.Trc;
        byte[] red = Curve(trc.Red);
        byte[] green = ReferenceEquals(trc.Green, trc.Red) ? red : Curve(trc.Green);
        byte[] blue = ReferenceEquals(trc.Blue, trc.Red) ? red : Curve(trc.Blue);

        return Profile(
            IccSignature.DisplayClass,
            IccSignature.Rgb,
            IccSignature.Xyz,
            [
                (IccSignature.Description, Text(builtIn.Description)),
                (Copyright, Text(CopyrightText)),
                (IccSignature.MediaWhitePoint, Xyz(D50[0], D50[1], D50[2])),
                (IccSignature.ChromaticAdaptation, FixedArray(Elements(Matrix3.BradfordD50ToD65.Inverse()))),
                (IccSignature.RedColorant, Xyz(Fixed(colorants[0]), Fixed(colorants[3]), Fixed(colorants[6]))),
                (IccSignature.GreenColorant, Xyz(Fixed(colorants[1]), Fixed(colorants[4]), Fixed(colorants[7]))),
                (IccSignature.BlueColorant, Xyz(Fixed(colorants[2]), Fixed(colorants[5]), Fixed(colorants[8]))),
                (IccSignature.RedTrc, red),
                (IccSignature.GreenTrc, green),
                (IccSignature.BlueTrc, blue),
            ]
        );
    }

    /// <summary>
    /// A v4 Lab colour-space profile over the Lab connection space. Each table is three identity curves and nothing
    /// else, so a value passes through unchanged, outside the encoding's range too.
    /// </summary>
    internal static byte[] LabD50(string description) =>
        Profile(
            IccSignature.ColorSpaceClass,
            IccSignature.Lab,
            IccSignature.Lab,
            [
                (IccSignature.Description, Text(description)),
                (Copyright, Text(CopyrightText)),
                (IccSignature.MediaWhitePoint, Xyz(D50[0], D50[1], D50[2])),
                (IccSignature.A2B0, IdentityTable(IccSignature.LutAToBType)),
                (IccSignature.B2A0, IdentityTable(IccSignature.LutBToAType)),
            ]
        );

    // Tags in the order given, each on a four-byte boundary; an element listed twice is stored once.
    private static byte[] Profile(uint deviceClass, uint colorSpace, uint connectionSpace, (uint Signature, byte[] Data)[] tags)
    {
        var offsets = new int[tags.Length];
        int size = HeaderBytes + 4 + (tags.Length * 12);
        for (int i = 0; i < tags.Length; i++)
        {
            int first = 0;
            while (!ReferenceEquals(tags[first].Data, tags[i].Data))
                first++;
            if (first < i)
            {
                offsets[i] = offsets[first];
                continue;
            }
            offsets[i] = size;
            size += (tags[i].Data.Length + 3) & ~3;
        }

        var icc = new byte[size];
        Span<byte> header = icc;
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)size);
        BinaryPrimitives.WriteUInt32BigEndian(header[8..], Version);
        BinaryPrimitives.WriteUInt32BigEndian(header[12..], deviceClass);
        BinaryPrimitives.WriteUInt32BigEndian(header[16..], colorSpace);
        BinaryPrimitives.WriteUInt32BigEndian(header[20..], connectionSpace);

        // 2026-01-01 00:00:00: year, month and day, then the time, which stays zero.
        BinaryPrimitives.WriteUInt16BigEndian(header[24..], 2026);
        BinaryPrimitives.WriteUInt16BigEndian(header[26..], 1);
        BinaryPrimitives.WriteUInt16BigEndian(header[28..], 1);
        BinaryPrimitives.WriteUInt32BigEndian(header[36..], IccSignature.Acsp);
        for (int i = 0; i < 3; i++)
            BinaryPrimitives.WriteInt32BigEndian(header[(68 + (i * 4))..], D50[i]);

        BinaryPrimitives.WriteUInt32BigEndian(header[HeaderBytes..], (uint)tags.Length);
        for (int i = 0; i < tags.Length; i++)
        {
            Span<byte> entry = header.Slice(HeaderBytes + 4 + (i * 12), 12);
            BinaryPrimitives.WriteUInt32BigEndian(entry, tags[i].Signature);
            BinaryPrimitives.WriteUInt32BigEndian(entry[4..], (uint)offsets[i]);
            BinaryPrimitives.WriteUInt32BigEndian(entry[8..], (uint)tags[i].Data.Length);
            tags[i].Data.CopyTo(header[offsets[i]..]);
        }
        return icc;
    }

    // multiLocalizedUnicodeType with one en-US record.
    private static byte[] Text(string text)
    {
        var tag = new byte[28 + (text.Length * 2)];
        BinaryPrimitives.WriteUInt32BigEndian(tag, IccSignature.MultiLocalizedUnicodeType);
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(12), 12);
        "enUS"u8.CopyTo(tag.AsSpan(16));
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(20), (uint)(text.Length * 2));
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(24), 28);
        Encoding.BigEndianUnicode.GetBytes(text, tag.AsSpan(28));
        return tag;
    }

    private static byte[] Xyz(int x, int y, int z)
    {
        var tag = new byte[20];
        BinaryPrimitives.WriteUInt32BigEndian(tag, IccSignature.XyzType);
        BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(8), x);
        BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(12), y);
        BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(16), z);
        return tag;
    }

    private static byte[] FixedArray(double[] values)
    {
        var tag = new byte[8 + (values.Length * 4)];
        BinaryPrimitives.WriteUInt32BigEndian(tag, IccSignature.S15Fixed16ArrayType);
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(8 + (i * 4)), Fixed(values[i]));
        return tag;
    }

    // sRGB's curve is parametric function 3, (a·x + b)^g from d upwards and c·x below it; a gamma is function 0.
    private static byte[] Curve(ToneCurve curve) =>
        curve switch
        {
            SrgbToneCurve => Parametric(3, [2.4, 1 / 1.055, 0.055 / 1.055, 1 / 12.92, 0.04045]),
            GammaToneCurve gamma => Parametric(0, [gamma.Gamma]),
            _ => throw new InvalidOperationException("Only a profile whose tone curves are sRGB's or a gamma can be written."),
        };

    private static byte[] Parametric(ushort function, double[] parameters)
    {
        var tag = new byte[12 + (parameters.Length * 4)];
        BinaryPrimitives.WriteUInt32BigEndian(tag, IccSignature.ParametricCurveType);
        BinaryPrimitives.WriteUInt16BigEndian(tag.AsSpan(8), function);
        for (int i = 0; i < parameters.Length; i++)
            BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(12 + (i * 4)), Fixed(parameters[i]));
        return tag;
    }

    // lutAToBType or lutBToAType holding only its B curves, each a curveType of no entries: the identity.
    private static byte[] IdentityTable(uint type)
    {
        const int Header = 32;
        const int CurveBytes = 12;
        var tag = new byte[Header + (3 * CurveBytes)];
        BinaryPrimitives.WriteUInt32BigEndian(tag, type);
        tag[8] = 3;
        tag[9] = 3;
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(12), Header);
        for (int i = 0; i < 3; i++)
            BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(Header + (i * CurveBytes)), IccSignature.CurveType);
        return tag;
    }

    /// <summary>The primaries as a written profile holds them: D50 colourants rounded to s15Fixed16, adapted back.</summary>
    internal static Matrix3 AsStored(Matrix3 rgbToXyz)
    {
        float[] stored =
        [
            .. Elements(Matrix3.BradfordD50ToD65.Inverse().Multiply(rgbToXyz)).Select(v => (float)(Fixed(v) / 65536.0)),
        ];
        return Matrix3.BradfordD50ToD65.Multiply(
            new Matrix3(stored[0], stored[1], stored[2], stored[3], stored[4], stored[5], stored[6], stored[7], stored[8])
        );
    }

    private static int Fixed(double value) => (int)Math.Floor((value * 65536.0) + 0.5);

    private static double[] Elements(Matrix3 matrix)
    {
        var values = new double[9];
        for (int column = 0; column < 3; column++)
        {
            matrix.Apply(
                column == 0 ? 1f : 0f,
                column == 1 ? 1f : 0f,
                column == 2 ? 1f : 0f,
                out float x,
                out float y,
                out float z
            );
            values[column] = x;
            values[3 + column] = y;
            values[6 + column] = z;
        }
        return values;
    }
}
