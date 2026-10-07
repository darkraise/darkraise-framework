using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Imaging.Color;

/// <summary>
/// Reads the parts of an ICC profile <see cref="ColorEngine"/> uses: the colour-space class, the
/// description, the three colourants and the three tone curves (D-IM5). It reproduces LittleCMS
/// 2.19.1's answers, which an oracle confirmed before LittleCMS was removed: a header it cannot
/// read is malformed, a tag-table entry it cannot use is skipped, a missing colourant is
/// unsupported, and a missing or unreadable curve falls back to sRGB's.
/// </summary>
internal static class IccProfileReader
{
    private const int HeaderBytes = 128;
    private const int MaxTags = 100;
    private const uint Acsp = 0x61637370;
    private const uint SpaceRgb = 0x52474220;
    private const uint SpaceGray = 0x47524159;
    private const uint SpaceCmyk = 0x434D594B;
    private const uint TagDescription = 0x64657363;
    private const uint TagRedColorant = 0x7258595A;
    private const uint TagGreenColorant = 0x6758595A;
    private const uint TagBlueColorant = 0x6258595A;
    private const uint TagRedTrc = 0x72545243;
    private const uint TagGreenTrc = 0x67545243;
    private const uint TagBlueTrc = 0x62545243;
    private const uint TypeXyz = 0x58595A20;
    private const uint TypeCurve = 0x63757276;
    private const uint TypeParametric = 0x70617261;
    private const uint TypeTextDescription = 0x64657363;
    private const uint TypeMultiLocalized = 0x6D6C7563;

    // ColorEngine read the description into 256 bytes, terminator included.
    private const int DescriptionBytes = 255;

    private static readonly int[] ParametricCounts = [1, 3, 4, 5, 7];

    internal static ColorProfile Read(ReadOnlyMemory<byte> iccBytes)
    {
        if (iccBytes.IsEmpty)
            throw new MalformedFileException("An empty buffer is not an ICC profile.");

        ReadOnlySpan<byte> bytes = iccBytes.Span;
        var tags = ReadTagTable(bytes) ?? throw new MalformedFileException("The bytes are not a readable ICC profile.");

        uint space = BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]);
        var colorSpace = space switch
        {
            SpaceRgb => ColorSpaceClass.Rgb,
            SpaceGray => ColorSpaceClass.Gray,
            SpaceCmyk => ColorSpaceClass.Cmyk,
            _ => throw new UnsupportedFormatException($"ICC colour space 0x{space:X8} is not supported."),
        };

        string description = ReadDescription(bytes, tags);
        var rgbToXyz = colorSpace == ColorSpaceClass.Rgb ? ReadAdaptedPrimaries(bytes, tags) : Matrix3.SRgbToXyz;
        var trc =
            colorSpace == ColorSpaceClass.Rgb
                ? new ToneCurveSet(
                    ReadToneCurve(bytes, tags, TagRedTrc),
                    ReadToneCurve(bytes, tags, TagGreenTrc),
                    ReadToneCurve(bytes, tags, TagBlueTrc)
                )
                : ToneCurveSet.Srgb;

        return new ColorProfile(new ColorProfileId(ContentId(bytes)), description, colorSpace, rgbToXyz, iccBytes, trc);
    }

    // Entries a reader cannot use are skipped rather than fatal, so one bad tag costs that tag alone.
    private static Dictionary<uint, (int Offset, int Size)>? ReadTagTable(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderBytes + 4)
            return null;
        if (BinaryPrimitives.ReadUInt32BigEndian(bytes[36..]) != Acsp)
            return null;

        long declared = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        long end = Math.Min(declared, bytes.Length);
        uint count = BinaryPrimitives.ReadUInt32BigEndian(bytes[HeaderBytes..]);
        if (count > MaxTags || HeaderBytes + 4 + (count * 12L) > bytes.Length)
            return null;

        var tags = new Dictionary<uint, (int, int)>();
        for (int i = 0; i < count; i++)
        {
            var entry = bytes.Slice(HeaderBytes + 4 + (i * 12), 12);
            uint signature = BinaryPrimitives.ReadUInt32BigEndian(entry);
            long offset = BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
            long size = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
            if (size == 0 || offset == 0 || offset + size > end)
                continue;
            tags.TryAdd(signature, ((int)offset, (int)size));
        }
        return tags;
    }

    private static ReadOnlySpan<byte> Tag(
        ReadOnlySpan<byte> bytes,
        Dictionary<uint, (int Offset, int Size)> tags,
        uint signature
    ) => tags.TryGetValue(signature, out var t) ? bytes.Slice(t.Offset, t.Size) : default;

    private static uint TypeOf(ReadOnlySpan<byte> tag) => tag.Length >= 8 ? BinaryPrimitives.ReadUInt32BigEndian(tag) : 0;

    private static double S15Fixed16(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadInt32BigEndian(b) / 65536.0;

    // ICC stores colorants adapted to the D50 connection space; every built-in matrix here is D65.
    private static Matrix3 ReadAdaptedPrimaries(ReadOnlySpan<byte> bytes, Dictionary<uint, (int, int)> tags)
    {
        var r = ReadXyz(Tag(bytes, tags, TagRedColorant));
        var g = ReadXyz(Tag(bytes, tags, TagGreenColorant));
        var b = ReadXyz(Tag(bytes, tags, TagBlueColorant));
        var d50 = new Matrix3(
            (float)r.X,
            (float)g.X,
            (float)b.X,
            (float)r.Y,
            (float)g.Y,
            (float)b.Y,
            (float)r.Z,
            (float)g.Z,
            (float)b.Z
        );
        return Matrix3.BradfordD50ToD65.Multiply(d50);
    }

    private static (double X, double Y, double Z) ReadXyz(ReadOnlySpan<byte> tag)
    {
        if (TypeOf(tag) != TypeXyz || tag.Length < 20)
            throw new UnsupportedFormatException(
                "The ICC profile has no colorant tags; LUT-based profiles are not supported yet."
            );
        return (S15Fixed16(tag[8..]), S15Fixed16(tag[12..]), S15Fixed16(tag[16..]));
    }

    private static ToneCurve ReadToneCurve(ReadOnlySpan<byte> bytes, Dictionary<uint, (int, int)> tags, uint signature)
    {
        var evaluate = CurveOf(Tag(bytes, tags, signature));
        if (evaluate is null)
            return SrgbToneCurve.Instance;

        var samples = new float[TabulatedToneCurve.Samples + 1];
        for (int i = 0; i < samples.Length; i++)
        {
            float sample = (float)evaluate((float)i / TabulatedToneCurve.Samples);
            // A hostile parametric curve (a negative exponent, or one large enough to overflow) yields an
            // infinite sample and then NaN pixels. The profile is malformed, as an unreadable header is:
            // both embedded-profile readers catch that and open the document as sRGB.
            if (!float.IsFinite(sample))
                throw new MalformedFileException("An ICC tone curve evaluates to a non-finite value.");
            samples[i] = sample;
        }
        return new TabulatedToneCurve(samples);
    }

    private static Func<double, double>? CurveOf(ReadOnlySpan<byte> tag)
    {
        uint type = TypeOf(tag);
        if (type == TypeCurve && tag.Length >= 12)
        {
            long count = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
            if (12 + (count * 2) > tag.Length)
                return null;
            if (count == 0)
                return x => x;
            if (count == 1)
            {
                double gamma = BinaryPrimitives.ReadUInt16BigEndian(tag[12..]) / 256.0;
                return x => Math.Pow(x, gamma);
            }
            var table = new ushort[count];
            for (int i = 0; i < count; i++)
                table[i] = BinaryPrimitives.ReadUInt16BigEndian(tag[(12 + (i * 2))..]);
            return x => Tabulated(table, x);
        }

        if (type == TypeParametric && tag.Length >= 12)
        {
            int function = BinaryPrimitives.ReadUInt16BigEndian(tag[8..]);
            if (function >= ParametricCounts.Length)
                return null;
            int n = ParametricCounts[function];
            if (12 + (n * 4) > tag.Length)
                return null;
            var p = new double[7];
            for (int i = 0; i < n; i++)
                p[i] = S15Fixed16(tag[(12 + (i * 4))..]);
            return x => Parametric(function, p, x);
        }

        return null;
    }

    // LittleCMS evaluates a tabulated curve in 16 bits: the input is rounded to a 16-bit word, the
    // table is interpolated linearly, and the result is rounded to a word again.
    private static double Tabulated(ushort[] table, double x)
    {
        int input = SaturateWord(x * 65535.0);
        int last = table.Length - 1;
        if (input == 0xFFFF)
            return table[last] / 65535.0;
        double position = last * (input / 65535.0);
        int cell0 = (int)Math.Floor(position);
        int cell1 = (int)Math.Ceiling(position);
        double rest = position - cell0;
        double value = table[cell0] + ((table[cell1] - table[cell0]) * rest);
        return SaturateWord(value) / 65535.0;
    }

    private static int SaturateWord(double d)
    {
        d += 0.5;
        if (d <= 0)
            return 0;
        if (d >= 65535.0)
            return 0xFFFF;
        return (int)Math.Floor(d);
    }

    // ICC.1 parametricCurveType functions 0 to 4, parameters g, a, b, c, d, e, f in that order.
    private static double Parametric(int function, double[] p, double x)
    {
        double g = p[0],
            a = p[1],
            b = p[2],
            c = p[3],
            d = p[4],
            e = p[5],
            f = p[6];
        double Power(double v) => v > 0 ? Math.Pow(v, g) : 0;
        return function switch
        {
            0 => x >= 0 ? Math.Pow(x, g) : 0,
            1 => a != 0 && x >= -b / a ? Power((a * x) + b) : 0,
            2 => a != 0 && x >= -b / a ? Power((a * x) + b) + c : c,
            3 => x >= d ? Power((a * x) + b) : c * x,
            _ => x >= d ? Power((a * x) + b) + e : (c * x) + f,
        };
    }

    private static string ReadDescription(ReadOnlySpan<byte> bytes, Dictionary<uint, (int, int)> tags)
    {
        var tag = Tag(bytes, tags, TagDescription);
        string? text = TypeOf(tag) switch
        {
            TypeTextDescription => ReadTextDescription(tag),
            TypeMultiLocalized => ReadMultiLocalized(tag),
            _ => null,
        };
        return text is null ? "Embedded ICC profile" : ToAscii(text);
    }

    private static string? ReadTextDescription(ReadOnlySpan<byte> tag)
    {
        if (tag.Length < 12)
            return null;
        long count = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
        if (12 + count > tag.Length)
            return null;
        var ascii = tag.Slice(12, (int)count);
        int nul = ascii.IndexOf((byte)0);
        return Encoding.Latin1.GetString(nul >= 0 ? ascii[..nul] : ascii);
    }

    // The record LittleCMS picks for "en"/"US": an exact match, else the first "en", else the first.
    private static string? ReadMultiLocalized(ReadOnlySpan<byte> tag)
    {
        if (tag.Length < 16)
            return null;
        long count = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
        long recordSize = BinaryPrimitives.ReadUInt32BigEndian(tag[12..]);
        if (count == 0 || recordSize < 12 || count > (tag.Length - 16) / recordSize)
            return null;

        int best = -1;
        for (int i = 0; i < count; i++)
        {
            var record = tag.Slice(16 + (int)(i * recordSize), 12);
            bool en = record[0] == (byte)'e' && record[1] == (byte)'n';
            bool us = record[2] == (byte)'U' && record[3] == (byte)'S';
            if (en && us)
            {
                best = i;
                break;
            }
            if (en && best < 0)
                best = i;
        }
        if (best < 0)
            best = 0;

        var chosen = tag.Slice(16 + (int)(best * recordSize), 12);
        long length = BinaryPrimitives.ReadUInt32BigEndian(chosen[4..]);
        long offset = BinaryPrimitives.ReadUInt32BigEndian(chosen[8..]);
        if (offset + length > tag.Length)
            return null;
        return Encoding.BigEndianUnicode.GetString(tag.Slice((int)offset, (int)length));
    }

    // LittleCMS's ASCII fold keeps a UTF-16 unit below 0xFF as one byte and writes '?' for any
    // other, and ColorEngine decoded the result as UTF-8.
    private static string ToAscii(string text)
    {
        int length = Math.Min(text.Length, DescriptionBytes);
        var buffer = new byte[length];
        for (int i = 0; i < length; i++)
            buffer[i] = text[i] < 0xFF ? (byte)text[i] : (byte)'?';
        int end = length;
        while (end > 0 && buffer[end - 1] == 0)
            end--;
        return Encoding.UTF8.GetString(buffer, 0, end);
    }

    private static string ContentId(ReadOnlySpan<byte> iccBytes)
    {
        Span<byte> digest = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(iccBytes, digest);
        return "icc:" + Convert.ToHexString(digest[..16]).ToLowerInvariant();
    }
}
