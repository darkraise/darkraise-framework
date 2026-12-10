using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// ICC profile bytes built by hand, so a test states the profile it reads and nothing native makes it. The tables
/// hold a simple model of the device (sRGB's primaries and curve, or an ink model without dot gain), exact enough to
/// compare a conversion with the formulas of the model.
/// </summary>
public sealed class IccProfileBuilder
{
    private const int HeaderBytes = 128;

    private static readonly (double X, double Y, double Z) D50 = (0.9642, 1.0, 0.8249);

    // sRGB's primaries adapted to D50, as its ICC profiles store them.
    private static readonly double[] SrgbToXyzD50 =
    [
        0.4360747,
        0.3850649,
        0.1430804,
        0.2225045,
        0.7168786,
        0.0606169,
        0.0139322,
        0.0971045,
        0.7141733,
    ];

    private static readonly double[] XyzD50ToSrgb =
    [
        3.1338561,
        -1.6168667,
        -0.4906146,
        -0.9787684,
        1.9161415,
        0.0334540,
        0.0719453,
        -0.2289914,
        1.4052427,
    ];

    private readonly byte[] _header = new byte[HeaderBytes];
    private readonly List<Entry> _tags = [];

    private IccProfileBuilder(int version, string deviceClass, string colorSpace, string connectionSpace)
    {
        _header[8] = (byte)version;
        _header[9] = (byte)(version == 2 ? 0x10 : 0x40);
        WriteSignature(_header.AsSpan(12), deviceClass);
        WriteSignature(_header.AsSpan(16), colorSpace);
        WriteSignature(_header.AsSpan(20), connectionSpace);
        WriteSignature(_header.AsSpan(36), "acsp");
        WriteS15Fixed16(_header.AsSpan(68), D50.X);
        WriteS15Fixed16(_header.AsSpan(72), D50.Y);
        WriteS15Fixed16(_header.AsSpan(76), D50.Z);
        Version = version;
    }

    private int Version { get; }

    /// <summary>A v4 gray display profile whose <c>kTRC</c> is a pure power curve.</summary>
    public static IccProfileBuilder Gray(double gamma) =>
        new IccProfileBuilder(4, "mntr", "GRAY", "XYZ ")
            .Described("hand-built gray")
            .WithTag("wtpt", XyzTag(D50.X, D50.Y, D50.Z))
            .WithTag("kTRC", GammaCurveTag(gamma));

    /// <summary>A Lab colour-space profile (class <c>spac</c>) whose tables are the identity.</summary>
    public static IccProfileBuilder Lab(int version)
    {
        var builder = new IccProfileBuilder(version, "spac", "Lab ", "Lab ")
            .Described("hand-built Lab")
            .WithTag("wtpt", XyzTag(D50.X, D50.Y, D50.Z));
        return version == 2
            ? builder.WithTag("A2B0", Lut16Tag(3, 3, 2, v => v)).WithTag("B2A0", Lut16Tag(3, 3, 2, v => v))
            : builder.WithTag("A2B0", LutAToBTag(3, 3, 0, null)).WithTag("B2A0", LutBToATag(3, 3, 0, null));
    }

    /// <summary>A v4 XYZ colour-space profile (class <c>spac</c>) whose tables are the identity.</summary>
    public static IccProfileBuilder Xyz() =>
        new IccProfileBuilder(4, "spac", "XYZ ", "XYZ ")
            .Described("hand-built XYZ")
            .WithTag("wtpt", XyzTag(D50.X, D50.Y, D50.Z))
            .WithTag("A2B0", LutAToBTag(3, 3, 0, null))
            .WithTag("B2A0", LutBToATag(3, 3, 0, null));

    /// <summary>
    /// A matrix/tone-curve RGB display profile with sRGB's primaries. <paramref name="whitePoint"/> is the media white
    /// point (D50 when null); <paramref name="curve"/> is the payload of the three tone-curve tags, which share it
    /// (gamma 2.2 when null).
    /// </summary>
    public static IccProfileBuilder Matrix(int version, (double X, double Y, double Z)? whitePoint = null, byte[]? curve = null)
    {
        var white = whitePoint ?? D50;
        byte[] shared = curve ?? GammaCurveTag(2.2);
        return new IccProfileBuilder(version, "mntr", "RGB ", "XYZ ")
            .Described("hand-built matrix RGB")
            .WithTag("wtpt", XyzTag(white.X, white.Y, white.Z))
            .WithTag("rXYZ", XyzTag(SrgbToXyzD50[0], SrgbToXyzD50[3], SrgbToXyzD50[6]))
            .WithTag("gXYZ", XyzTag(SrgbToXyzD50[1], SrgbToXyzD50[4], SrgbToXyzD50[7]))
            .WithTag("bXYZ", XyzTag(SrgbToXyzD50[2], SrgbToXyzD50[5], SrgbToXyzD50[8]))
            .WithTag("rTRC", shared)
            .WithTag("gTRC", shared)
            .WithTag("bTRC", shared);
    }

    /// <summary>
    /// A table-based RGB display profile without colourants, whose tables sample sRGB: <c>lut16Type</c> for version 2,
    /// <c>lutAToBType</c> and <c>lutBToAType</c> for version 4. Its connection space is Lab. With
    /// <paramref name="swapRedAndBlue"/> its device red is sRGB blue and its device blue sRGB red, so a conversion
    /// through it to sRGB moves every pixel whose red and blue differ.
    /// </summary>
    public static IccProfileBuilder RgbTable(int version, bool swapRedAndBlue = false)
    {
        bool v2 = version == 2;
        var builder = new IccProfileBuilder(version, "mntr", "RGB ", "Lab ")
            .Described("hand-built table RGB")
            .WithTag("wtpt", XyzTag(D50.X, D50.Y, D50.Z));
        double[] Swap(double[] rgb) => swapRedAndBlue ? [rgb[2], rgb[1], rgb[0]] : rgb;
        double[] ToPcs(double[] rgb) => EncodeLab(SrgbToLab(Swap(rgb)), v2);
        double[] ToDevice(double[] pcs) => Swap(LabToSrgb(DecodeLab(pcs, v2)));
        return v2
            ? builder.WithTag("A2B0", Lut16Tag(3, 3, 17, ToPcs)).WithTag("B2A0", Lut16Tag(3, 3, 17, ToDevice))
            : builder.WithTag("A2B0", LutAToBTag(3, 3, 17, ToPcs)).WithTag("B2A0", LutBToATag(3, 3, 17, ToDevice));
    }

    /// <summary>
    /// A v2 CMYK output profile with a <c>lut16Type</c> <c>A2B0</c> table of an ink model without dot gain (each of
    /// R, G, B is one minus its ink, times one minus black, as an sRGB value), and the matching <c>B2A0</c> on request.
    /// </summary>
    public static IccProfileBuilder CmykTable(bool withB2A)
    {
        var builder = new IccProfileBuilder(2, "prtr", "CMYK", "Lab ")
            .Described("hand-built table CMYK")
            .WithTag("wtpt", XyzTag(D50.X, D50.Y, D50.Z))
            .WithTag("A2B0", Lut16Tag(4, 3, 9, cmyk => EncodeLab(SrgbToLab(InkToSrgb(cmyk)), v2: true)));
        return withB2A
            ? builder.WithTag("B2A0", Lut16Tag(3, 4, 17, pcs => SrgbToInk(LabToSrgb(DecodeLab(pcs, v2: true)))))
            : builder;
    }

    /// <summary>Writes a 32-bit value into the header at <paramref name="offset"/>.</summary>
    public IccProfileBuilder WithHeader(int offset, uint value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(_header.AsSpan(offset), value);
        return this;
    }

    /// <summary>Writes a four-character signature into the header at <paramref name="offset"/>.</summary>
    public IccProfileBuilder WithHeader(int offset, string signature)
    {
        WriteSignature(_header.AsSpan(offset), signature);
        return this;
    }

    /// <summary>
    /// Adds the tag, or replaces the one with the same signature. Tags given the same array share one place in the
    /// profile.
    /// </summary>
    public IccProfileBuilder WithTag(string signature, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Set(new Entry(Signature(signature), data, null));
    }

    /// <summary>Adds or replaces a tag-table entry that points wherever the caller says, with no data of its own.</summary>
    public IccProfileBuilder WithTagEntry(string signature, uint offset, uint size) =>
        Set(new Entry(Signature(signature), null, (offset, size)));

    /// <summary>Removes the tag.</summary>
    public IccProfileBuilder WithoutTag(string signature)
    {
        uint value = Signature(signature);
        _tags.RemoveAll(t => t.Signature == value);
        return this;
    }

    /// <summary>The profile's bytes: the header, the tag table, then each tag's data on a four-byte boundary.</summary>
    public byte[] Build()
    {
        int position = HeaderBytes + 4 + (_tags.Count * 12);
        var places = new List<(byte[] Data, int Offset)>();
        var entries = new (uint Signature, uint Offset, uint Size)[_tags.Count];
        for (int i = 0; i < _tags.Count; i++)
        {
            Entry tag = _tags[i];
            if (tag.Place is { } place)
            {
                entries[i] = (tag.Signature, place.Offset, place.Size);
                continue;
            }

            byte[] data = tag.Data!;
            int at = places.FindIndex(p => ReferenceEquals(p.Data, data));
            if (at < 0)
            {
                places.Add((data, position));
                at = places.Count - 1;
                position += (data.Length + 3) & ~3;
            }
            entries[i] = (tag.Signature, (uint)places[at].Offset, (uint)data.Length);
        }

        var profile = new byte[position];
        _header.CopyTo(profile, 0);
        BinaryPrimitives.WriteUInt32BigEndian(profile, (uint)position);
        BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(HeaderBytes), (uint)entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            Span<byte> entry = profile.AsSpan(HeaderBytes + 4 + (i * 12), 12);
            BinaryPrimitives.WriteUInt32BigEndian(entry, entries[i].Signature);
            BinaryPrimitives.WriteUInt32BigEndian(entry[4..], entries[i].Offset);
            BinaryPrimitives.WriteUInt32BigEndian(entry[8..], entries[i].Size);
        }
        foreach (var (data, offset) in places)
            data.CopyTo(profile, offset);
        return profile;
    }

    /// <summary>The first <paramref name="length"/> bytes of the profile; its header keeps the full size.</summary>
    public byte[] Truncate(int length) => Build()[..length];

    /// <summary>An <c>XYZType</c> tag.</summary>
    public static byte[] XyzTag(double x, double y, double z)
    {
        var tag = TagOf("XYZ ", 12);
        WriteS15Fixed16(tag.AsSpan(8), x);
        WriteS15Fixed16(tag.AsSpan(12), y);
        WriteS15Fixed16(tag.AsSpan(16), z);
        return tag;
    }

    /// <summary>An <c>s15Fixed16ArrayType</c> tag.</summary>
    public static byte[] S15Fixed16ArrayTag(params double[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var tag = TagOf("sf32", values.Length * 4);
        for (int i = 0; i < values.Length; i++)
            WriteS15Fixed16(tag.AsSpan(8 + (i * 4)), values[i]);
        return tag;
    }

    /// <summary>A <c>curveType</c> tag: no entry is the identity, one is a gamma as u8Fixed8, more are a table.</summary>
    public static byte[] CurveTag(params ushort[] entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var tag = TagOf("curv", 4 + (entries.Length * 2));
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(8), (uint)entries.Length);
        for (int i = 0; i < entries.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(tag.AsSpan(12 + (i * 2)), entries[i]);
        return tag;
    }

    /// <summary>A <c>curveType</c> tag of one entry: the gamma, rounded to u8Fixed8.</summary>
    public static byte[] GammaCurveTag(double gamma) => CurveTag((ushort)Math.Round(gamma * 256.0));

    /// <summary>A <c>parametricCurveType</c> tag: the function type, then its parameters g, a, b, c, d, e, f.</summary>
    public static byte[] ParametricCurveTag(int function, params double[] parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var tag = TagOf("para", 4 + (parameters.Length * 4));
        BinaryPrimitives.WriteUInt16BigEndian(tag.AsSpan(8), (ushort)function);
        for (int i = 0; i < parameters.Length; i++)
            WriteS15Fixed16(tag.AsSpan(12 + (i * 4)), parameters[i]);
        return tag;
    }

    /// <summary>A <c>textDescriptionType</c> tag (ICC v2) with its ASCII part only.</summary>
    public static byte[] TextDescriptionTag(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        byte[] ascii = Encoding.ASCII.GetBytes(text);
        var tag = TagOf("desc", 4 + ascii.Length + 1 + 4 + 4 + 2 + 1 + 67);
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(8), (uint)(ascii.Length + 1));
        ascii.CopyTo(tag, 12);
        return tag;
    }

    /// <summary>A <c>multiLocalizedUnicodeType</c> tag (ICC v4) with one record.</summary>
    public static byte[] MultiLocalizedTag(string text, string language = "en", string country = "US")
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(language);
        ArgumentNullException.ThrowIfNull(country);
        byte[] utf16 = Encoding.BigEndianUnicode.GetBytes(text);
        var tag = TagOf("mluc", 8 + 12 + utf16.Length);
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(12), 12);
        Encoding.ASCII.GetBytes(language, tag.AsSpan(16, 2));
        Encoding.ASCII.GetBytes(country, tag.AsSpan(18, 2));
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(20), (uint)utf16.Length);
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(24), 28);
        utf16.CopyTo(tag, 28);
        return tag;
    }

    /// <summary>
    /// A <c>lut8Type</c> tag: an identity matrix, identity curves and a grid of <paramref name="grid"/> points per
    /// input holding <paramref name="map"/> of each node. The map takes and returns values in 0..1.
    /// </summary>
    public static byte[] Lut8Tag(int inputs, int outputs, int grid, Func<double[], double[]> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        double[] nodes = Sample(inputs, outputs, grid, map);
        var tag = TagOf("mft1", 40 + (inputs * 256) + nodes.Length + (outputs * 256));
        WriteLutHeader(tag, inputs, outputs, grid);
        int at = 48;
        for (int i = 0; i < inputs * 256; i++)
            tag[at++] = (byte)(i % 256);
        foreach (double node in nodes)
            tag[at++] = (byte)Math.Round(Math.Clamp(node, 0.0, 1.0) * 255.0);
        for (int i = 0; i < outputs * 256; i++)
            tag[at++] = (byte)(i % 256);
        return tag;
    }

    /// <summary>
    /// A <c>lut16Type</c> tag: an identity matrix, identity curves of <paramref name="curveEntries"/> entries and a grid
    /// of <paramref name="grid"/> points per input holding <paramref name="map"/> of each node. The map takes and
    /// returns values in 0..1.
    /// </summary>
    public static byte[] Lut16Tag(int inputs, int outputs, int grid, Func<double[], double[]> map, int curveEntries = 2)
    {
        ArgumentNullException.ThrowIfNull(map);
        double[] nodes = Sample(inputs, outputs, grid, map);
        var tag = TagOf("mft2", 44 + (2 * ((inputs * curveEntries) + nodes.Length + (outputs * curveEntries))));
        WriteLutHeader(tag, inputs, outputs, grid);
        BinaryPrimitives.WriteUInt16BigEndian(tag.AsSpan(48), (ushort)curveEntries);
        BinaryPrimitives.WriteUInt16BigEndian(tag.AsSpan(50), (ushort)curveEntries);
        int at = 52;
        void Curves(int channels)
        {
            for (int c = 0; c < channels; c++)
            for (int i = 0; i < curveEntries; i++)
            {
                BinaryPrimitives.WriteUInt16BigEndian(tag.AsSpan(at), Word((double)i / (curveEntries - 1)));
                at += 2;
            }
        }

        Curves(inputs);
        foreach (double node in nodes)
        {
            BinaryPrimitives.WriteUInt16BigEndian(tag.AsSpan(at), Word(node));
            at += 2;
        }
        Curves(outputs);
        return tag;
    }

    /// <summary>
    /// A <c>lutAToBType</c> tag: identity A curves, a 16-bit grid of <paramref name="grid"/> points per input holding
    /// <paramref name="map"/> of each node, and identity B curves. With a grid of 0 it holds the B curves alone.
    /// </summary>
    public static byte[] LutAToBTag(int inputs, int outputs, int grid, Func<double[], double[]>? map) =>
        LutAbTag("mAB ", inputs, outputs, grid, map, aFirst: true);

    /// <summary>
    /// A <c>lutBToAType</c> tag: identity B curves, a 16-bit grid of <paramref name="grid"/> points per input holding
    /// <paramref name="map"/> of each node, and identity A curves. With a grid of 0 it holds the B curves alone.
    /// </summary>
    public static byte[] LutBToATag(int inputs, int outputs, int grid, Func<double[], double[]>? map) =>
        LutAbTag("mBA ", inputs, outputs, grid, map, aFirst: false);

    // The header's five offsets are B, matrix, M, grid and A. A lutAToBType runs A, grid, B and a lutBToAType runs B,
    // grid, A, so the set before the grid (one curve per input) is A in the first and B in the second.
    private static byte[] LutAbTag(string type, int inputs, int outputs, int grid, Func<double[], double[]>? map, bool aFirst)
    {
        byte[] identity = CurveTag();
        if (grid == 0)
        {
            var bOnly = TagOf(type, 24 + (identity.Length * outputs));
            bOnly[8] = (byte)inputs;
            bOnly[9] = (byte)outputs;
            BinaryPrimitives.WriteUInt32BigEndian(bOnly.AsSpan(12), 32);
            for (int i = 0; i < outputs; i++)
                identity.CopyTo(bOnly, 32 + (i * identity.Length));
            return bOnly;
        }

        ArgumentNullException.ThrowIfNull(map);
        double[] nodes = Sample(inputs, outputs, grid, map);
        int before = 32;
        int clut = before + (identity.Length * inputs);
        int after = (clut + 20 + (nodes.Length * 2) + 3) & ~3;
        var tag = TagOf(type, after + (identity.Length * outputs) - 8);
        tag[8] = (byte)inputs;
        tag[9] = (byte)outputs;
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(12), (uint)(aFirst ? after : before));
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(24), (uint)clut);
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(28), (uint)(aFirst ? before : after));
        for (int i = 0; i < inputs; i++)
            identity.CopyTo(tag, before + (i * identity.Length));
        for (int i = 0; i < inputs; i++)
            tag[clut + i] = (byte)grid;
        tag[clut + 16] = 2;
        for (int i = 0; i < nodes.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(tag.AsSpan(clut + 20 + (i * 2)), Word(nodes[i]));
        for (int i = 0; i < outputs; i++)
            identity.CopyTo(tag, after + (i * identity.Length));
        return tag;
    }

    private IccProfileBuilder Described(string text) =>
        WithTag("desc", Version == 2 ? TextDescriptionTag(text) : MultiLocalizedTag(text));

    private IccProfileBuilder Set(Entry entry)
    {
        int at = _tags.FindIndex(t => t.Signature == entry.Signature);
        if (at < 0)
            _tags.Add(entry);
        else
            _tags[at] = entry;
        return this;
    }

    // The grid's nodes in ICC order: the first input varies slowest.
    private static double[] Sample(int inputs, int outputs, int grid, Func<double[], double[]> map)
    {
        int count = 1;
        for (int i = 0; i < inputs; i++)
            count *= grid;
        var nodes = new double[count * outputs];
        var input = new double[inputs];
        for (int node = 0; node < count; node++)
        {
            int rest = node;
            for (int i = inputs - 1; i >= 0; i--)
            {
                input[i] = (double)(rest % grid) / (grid - 1);
                rest /= grid;
            }
            double[] output = map(input);
            if (output.Length != outputs)
                throw new ArgumentException($"The map returned {output.Length} values for {outputs} outputs.", nameof(map));
            output.CopyTo(nodes, node * outputs);
        }
        return nodes;
    }

    private static void WriteLutHeader(byte[] tag, int inputs, int outputs, int grid)
    {
        tag[8] = (byte)inputs;
        tag[9] = (byte)outputs;
        tag[10] = (byte)grid;
        for (int i = 0; i < 9; i++)
            WriteS15Fixed16(tag.AsSpan(12 + (i * 4)), i % 4 == 0 ? 1.0 : 0.0);
    }

    private static double[] InkToSrgb(double[] cmyk) =>
        [(1 - cmyk[0]) * (1 - cmyk[3]), (1 - cmyk[1]) * (1 - cmyk[3]), (1 - cmyk[2]) * (1 - cmyk[3])];

    private static double[] SrgbToInk(double[] rgb)
    {
        double black = 1 - Math.Max(rgb[0], Math.Max(rgb[1], rgb[2]));
        if (black >= 1)
            return [0, 0, 0, 1];
        return
        [
            (1 - rgb[0] - black) / (1 - black),
            (1 - rgb[1] - black) / (1 - black),
            (1 - rgb[2] - black) / (1 - black),
            black,
        ];
    }

    private static double[] SrgbToLab(double[] rgb)
    {
        double r = SrgbDecode(rgb[0]),
            g = SrgbDecode(rgb[1]),
            b = SrgbDecode(rgb[2]);
        double x = (SrgbToXyzD50[0] * r) + (SrgbToXyzD50[1] * g) + (SrgbToXyzD50[2] * b);
        double y = (SrgbToXyzD50[3] * r) + (SrgbToXyzD50[4] * g) + (SrgbToXyzD50[5] * b);
        double z = (SrgbToXyzD50[6] * r) + (SrgbToXyzD50[7] * g) + (SrgbToXyzD50[8] * b);
        double fx = LabF(x / D50.X),
            fy = LabF(y / D50.Y),
            fz = LabF(z / D50.Z);
        return [(116 * fy) - 16, 500 * (fx - fy), 200 * (fy - fz)];
    }

    private static double[] LabToSrgb(double[] lab)
    {
        double fy = (lab[0] + 16) / 116;
        double x = D50.X * LabFInverse(fy + (lab[1] / 500));
        double y = D50.Y * LabFInverse(fy);
        double z = D50.Z * LabFInverse(fy - (lab[2] / 200));
        return
        [
            SrgbEncode((XyzD50ToSrgb[0] * x) + (XyzD50ToSrgb[1] * y) + (XyzD50ToSrgb[2] * z)),
            SrgbEncode((XyzD50ToSrgb[3] * x) + (XyzD50ToSrgb[4] * y) + (XyzD50ToSrgb[5] * z)),
            SrgbEncode((XyzD50ToSrgb[6] * x) + (XyzD50ToSrgb[7] * y) + (XyzD50ToSrgb[8] * z)),
        ];
    }

    // Lab as a table stores it, in 0..1: L over 100 and a, b offset by 128 over 255, which in the v2 16-bit encoding
    // tops out at 0xFF00 rather than 0xFFFF.
    private static double[] EncodeLab(double[] lab, bool v2)
    {
        double scale = v2 ? 65280.0 / 65535.0 : 1.0;
        return [lab[0] / 100 * scale, (lab[1] + 128) / 255 * scale, (lab[2] + 128) / 255 * scale];
    }

    private static double[] DecodeLab(double[] pcs, bool v2)
    {
        double scale = v2 ? 65535.0 / 65280.0 : 1.0;
        return [pcs[0] * scale * 100, (pcs[1] * scale * 255) - 128, (pcs[2] * scale * 255) - 128];
    }

    private static double LabF(double t) => t > 216.0 / 24389.0 ? Math.Cbrt(t) : ((24389.0 / 27.0 * t) + 16) / 116;

    private static double LabFInverse(double f) => f > 6.0 / 29.0 ? f * f * f : ((116 * f) - 16) * 27.0 / 24389.0;

    private static double SrgbDecode(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);

    private static double SrgbEncode(double v)
    {
        v = Math.Clamp(v, 0.0, 1.0);
        return v <= 0.0031308 ? v * 12.92 : (1.055 * Math.Pow(v, 1 / 2.4)) - 0.055;
    }

    private static ushort Word(double value) => (ushort)Math.Round(Math.Clamp(value, 0.0, 1.0) * 65535.0);

    private static byte[] TagOf(string type, int payloadBytes)
    {
        var tag = new byte[8 + payloadBytes];
        WriteSignature(tag, type);
        return tag;
    }

    private static uint Signature(string signature)
    {
        ArgumentNullException.ThrowIfNull(signature);
        if (signature.Length != 4)
            throw new ArgumentException("An ICC signature has four characters.", nameof(signature));
        Span<byte> bytes = stackalloc byte[4];
        WriteSignature(bytes, signature);
        return BinaryPrimitives.ReadUInt32BigEndian(bytes);
    }

    private static void WriteSignature(Span<byte> destination, string signature) =>
        Encoding.ASCII.GetBytes(signature, destination[..4]);

    private static void WriteS15Fixed16(Span<byte> destination, double value) =>
        BinaryPrimitives.WriteInt32BigEndian(destination, (int)Math.Round(value * 65536.0));

    private sealed record Entry(uint Signature, byte[]? Data, (uint Offset, uint Size)? Place);
}
