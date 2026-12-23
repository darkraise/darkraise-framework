using System.Buffers.Binary;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// Compares a synthesised ICC profile with one libjxl wrote (plan decision D6). Profiles built from constants are
// equal byte for byte, but PQ, HLG and tone-mapped curves come from pow, exp and log, whose last bit differs between C
// runtimes: each stored curv, para, mft1, mft2, mAB or mBA curve or LUT entry may differ by 1 in its fixed-point unit.
public static class JxlProfileComparison
{
    private const int HeaderSize = 128;
    private const int ProfileIdStart = 84;
    private const int ProfileIdEnd = 100;

    // Null when the profiles are equal under D6, else the first difference. The headers must be identical but for the
    // profile ID (bytes 84-99, the MD5 of the rest), and so must the tag tables and every byte outside a curve or LUT
    // entry.
    public static string? Compare(byte[] actual, byte[] expected)
    {
        ArgumentNullException.ThrowIfNull(actual);
        ArgumentNullException.ThrowIfNull(expected);
        if (actual.AsSpan().SequenceEqual(expected))
            return null;
        if (actual.Length != expected.Length)
            return $"size {actual.Length}, expected {expected.Length}";
        if (!TryReadTags(expected, out List<Tag> tags))
            return "the expected profile's tag table is malformed";

        var tolerant = new List<Entries>();
        foreach (Tag tag in tags)
            AddCurveEntries(expected, tag.Offset, tag.Length, tolerant);
        var covered = new bool[expected.Length];
        foreach (Entries entries in tolerant)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                int at = entries.Start + (i * entries.Unit);
                Array.Fill(covered, true, at, entries.Unit);
                long a = ReadEntry(actual, at, entries);
                long e = ReadEntry(expected, at, entries);
                if (Math.Abs(a - e) > 1)
                    return $"{Where(tags, at)}: entry {a}, expected {e}";
            }
        }
        for (int i = 0; i < expected.Length; i++)
        {
            if (i is >= ProfileIdStart and < ProfileIdEnd || covered[i] || actual[i] == expected[i])
                continue;
            return $"{Where(tags, i)}: 0x{actual[i]:x2}, expected 0x{expected[i]:x2}";
        }
        return null;
    }

    // Null when `actual` carries what `expected`, a profile an older libjxl synthesised, describes. The suite rows'
    // references were written before 0.11: ICC version 4.3 rather than 4.4, a 256-byte cprt, no cicp tag, chad entries
    // rounded one unit apart, and a pure gamma stored as a type-3 para (g, 1, 0, 1, 0) where 0.11.2 writes type 0 (g).
    // So the header must match but for the size, CMM, version, creation date and profile ID; every tag of `expected`
    // but cprt must be in `actual` and no other tag but cprt and cicp; tag data compares under D6's curve tolerance,
    // XYZ and sf32 numbers may differ by 1 too, and para curves compare as the function they describe on [0, 1].
    public static string? CompareTagByTag(byte[] actual, byte[] expected)
    {
        ArgumentNullException.ThrowIfNull(actual);
        ArgumentNullException.ThrowIfNull(expected);
        if (!TryReadTags(actual, out List<Tag> actualTags))
            return "the actual profile's tag table is malformed";
        if (!TryReadTags(expected, out List<Tag> expectedTags))
            return "the expected profile's tag table is malformed";

        for (int i = 0; i < HeaderSize; i++)
        {
            bool ignored = i is < 12 or (>= 24 and < 36) or (>= ProfileIdStart and < ProfileIdEnd);
            if (!ignored && actual[i] != expected[i])
                return $"header byte {i}: 0x{actual[i]:x2}, expected 0x{expected[i]:x2}";
        }

        var actualBySignature = new Dictionary<string, Tag>();
        foreach (Tag tag in actualTags)
            actualBySignature.TryAdd(tag.Signature, tag);
        var expectedSignatures = expectedTags.Select(t => t.Signature).ToHashSet();
        foreach (Tag tag in actualTags)
        {
            if (tag.Signature is not ("cprt" or "cicp") && !expectedSignatures.Contains(tag.Signature))
                return $"tag '{tag.Signature}' is not in the expected profile";
        }
        foreach (Tag tag in expectedTags)
        {
            if (tag.Signature is "cprt" or "cicp")
                continue;
            if (!actualBySignature.TryGetValue(tag.Signature, out Tag mine))
                return $"tag '{tag.Signature}' is missing";
            string? difference = CompareTagData(actual.AsSpan(mine.Offset, mine.Length), expected.AsSpan(tag.Offset, tag.Length));
            if (difference is not null)
                return $"tag '{tag.Signature}': {difference}";
        }
        return null;
    }

    // Whether libjxl 0.11.2 synthesised the profile: CMM "jxl ", ICC version 4.4 and a cprt reading "CC0". The suite
    // rows' older references have the same CMM but version 4.3 and a 256-byte cprt with Google's notice.
    public static bool WrittenByLibjxl0112(byte[] profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!TryReadTags(profile, out List<Tag> tags))
            return false;
        if (
            !profile.AsSpan(4, 4).SequenceEqual("jxl "u8)
            || BinaryPrimitives.ReadUInt32BigEndian(profile.AsSpan(8)) != 0x04400000
        )
            return false;
        int copyright = tags.FindIndex(t => t.Signature == "cprt");
        return copyright >= 0 && MlucText(profile.AsSpan(tags[copyright].Offset, tags[copyright].Length)) == "CC0";
    }

    private static string? CompareTagData(ReadOnlySpan<byte> actual, ReadOnlySpan<byte> expected)
    {
        if (expected.Length >= 4 && expected[..4].SequenceEqual("para"u8))
            return ComparePara(actual, expected);
        if (actual.Length != expected.Length)
            return $"{actual.Length} bytes, expected {expected.Length}";

        var tolerant = new List<Entries>();
        AddCurveEntries(expected, 0, expected.Length, tolerant);
        if (expected.Length >= 8 && (expected[..4].SequenceEqual("XYZ "u8) || expected[..4].SequenceEqual("sf32"u8)))
            tolerant.Add(new Entries(8, (expected.Length - 8) / 4, 4, true));
        var covered = new bool[expected.Length];
        foreach (Entries entries in tolerant)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                int at = entries.Start + (i * entries.Unit);
                covered.AsSpan(at, entries.Unit).Fill(true);
                long a = ReadEntry(actual, at, entries);
                long e = ReadEntry(expected, at, entries);
                if (Math.Abs(a - e) > 1)
                    return $"entry at byte {at}: {a}, expected {e}";
            }
        }
        for (int i = 0; i < expected.Length; i++)
        {
            if (!covered[i] && actual[i] != expected[i])
                return $"byte {i}: 0x{actual[i]:x2}, expected 0x{expected[i]:x2}";
        }
        return null;
    }

    private static string? ComparePara(ReadOnlySpan<byte> actual, ReadOnlySpan<byte> expected)
    {
        if (!TryReadPara(actual, out int actualType, out int[] a))
            return "the actual para curve is malformed";
        if (!TryReadPara(expected, out int expectedType, out int[] e))
            return "the expected para curve is malformed";
        (actualType, a) = Simplify(actualType, a);
        (expectedType, e) = Simplify(expectedType, e);
        if (actualType != expectedType)
            return $"para function type {actualType}, expected {expectedType}";
        for (int i = 0; i < e.Length; i++)
        {
            if (Math.Abs((long)a[i] - e[i]) > 1)
                return $"para parameter {i}: {a[i]}, expected {e[i]}";
        }
        return null;
    }

    // The simplest para function type equal to this one on [0, 1]: type 3 with d = 0 is (aX + b)^g there, type 1 when
    // b >= 0 and a > 0; type 1 with a = 1 and b = 0 is X^g, type 0.
    private static (int Type, int[] Parameters) Simplify(int type, int[] p)
    {
        const int One = 0x10000;
        if (type == 3 && p[4] == 0 && p[1] > 0 && p[2] >= 0)
            (type, p) = (1, p[..3]);
        if (type == 1 && p[1] == One && p[2] == 0)
            (type, p) = (0, p[..1]);
        return (type, p);
    }

    private static bool TryReadPara(ReadOnlySpan<byte> data, out int type, out int[] parameters)
    {
        type = 0;
        parameters = [];
        if (data.Length < 12 || !data[..4].SequenceEqual("para"u8))
            return false;
        type = BinaryPrimitives.ReadUInt16BigEndian(data[8..]);
        int count = ParaParameterCount(type);
        if (count == 0 || data.Length < 12 + (4 * count))
            return false;
        parameters = new int[count];
        for (int i = 0; i < count; i++)
            parameters[i] = BinaryPrimitives.ReadInt32BigEndian(data[(12 + (4 * i))..]);
        return true;
    }

    private static int ParaParameterCount(int type) =>
        type switch
        {
            0 => 1,
            1 => 3,
            2 => 4,
            3 => 5,
            4 => 7,
            _ => 0,
        };

    // The curve and LUT entries of the tag at [offset, offset + length) of `profile`, where D6 allows a difference of 1.
    private static void AddCurveEntries(ReadOnlySpan<byte> profile, int offset, int length, List<Entries> entries)
    {
        ReadOnlySpan<byte> tag = profile.Slice(offset, length);
        if (tag.Length < 12)
            return;
        string type = System.Text.Encoding.ASCII.GetString(tag[..4]);
        switch (type)
        {
            case "curv":
            case "para":
                AddCurve(tag, 0, offset, entries);
                break;
            case "mft1" when tag.Length >= 48:
                entries.Add(new Entries(offset + 48, length - 48, 1, false));
                break;
            case "mft2" when tag.Length >= 52:
                entries.Add(new Entries(offset + 52, (length - 52) / 2, 2, false));
                break;
            case "mAB " or "mBA " when tag.Length >= 32:
                AddLutAToB(tag, offset, type == "mAB ", entries);
                break;
        }
    }

    // A curv or para curve at `pos` of `tag`, which starts at `offset` of the profile; returns the position after it.
    private static int AddCurve(ReadOnlySpan<byte> tag, int pos, int offset, List<Entries> entries)
    {
        if (pos + 12 > tag.Length)
            return tag.Length;
        if (tag.Slice(pos, 4).SequenceEqual("curv"u8))
        {
            int count = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(tag[(pos + 8)..]), (uint)(tag.Length - pos - 12) / 2);
            entries.Add(new Entries(offset + pos + 12, count, 2, false));
            return Align4(pos + 12 + (2 * count));
        }
        if (tag.Slice(pos, 4).SequenceEqual("para"u8))
        {
            int count = Math.Min(
                ParaParameterCount(BinaryPrimitives.ReadUInt16BigEndian(tag[(pos + 8)..])),
                (tag.Length - pos - 12) / 4
            );
            entries.Add(new Entries(offset + pos + 12, count, 4, true));
            return pos + 12 + (4 * count);
        }
        return tag.Length;
    }

    // lutAToBType and lutBToAType: the B, M and A curves and the CLUT entries; the matrix stays exact.
    private static void AddLutAToB(ReadOnlySpan<byte> tag, int offset, bool aToB, List<Entries> entries)
    {
        int inputs = tag[8];
        int outputs = tag[9];
        int bCurves = (int)BinaryPrimitives.ReadUInt32BigEndian(tag[12..]);
        int mCurves = (int)BinaryPrimitives.ReadUInt32BigEndian(tag[20..]);
        int clut = (int)BinaryPrimitives.ReadUInt32BigEndian(tag[24..]);
        int aCurves = (int)BinaryPrimitives.ReadUInt32BigEndian(tag[28..]);
        AddCurves(tag, bCurves, aToB ? outputs : inputs, offset, entries);
        AddCurves(tag, mCurves, aToB ? outputs : inputs, offset, entries);
        AddCurves(tag, aCurves, aToB ? inputs : outputs, offset, entries);
        if (clut <= 0 || clut + 20 > tag.Length)
            return;
        int points = 1;
        for (int i = 0; i < inputs; i++)
            points *= tag[clut + i];
        int precision = tag[clut + 16];
        if (precision is not (1 or 2))
            return;
        int count = Math.Min(points * outputs, (tag.Length - clut - 20) / precision);
        entries.Add(new Entries(offset + clut + 20, count, precision, false));
    }

    private static void AddCurves(ReadOnlySpan<byte> tag, int pos, int count, int offset, List<Entries> entries)
    {
        if (pos <= 0)
            return;
        for (int i = 0; i < count && pos < tag.Length; i++)
            pos = Align4(AddCurve(tag, pos, offset, entries));
    }

    private static int Align4(int value) => (value + 3) & ~3;

    private static long ReadEntry(ReadOnlySpan<byte> data, int at, Entries entries) =>
        entries.Unit switch
        {
            1 => data[at],
            2 => BinaryPrimitives.ReadUInt16BigEndian(data[at..]),
            _ => entries.Signed
                ? BinaryPrimitives.ReadInt32BigEndian(data[at..])
                : BinaryPrimitives.ReadUInt32BigEndian(data[at..]),
        };

    private static string Where(List<Tag> tags, int position)
    {
        if (position < HeaderSize)
            return $"header byte {position}";
        foreach (Tag tag in tags)
        {
            if (position >= tag.Offset && position < tag.Offset + tag.Length)
                return $"tag '{tag.Signature}' byte {position - tag.Offset}";
        }
        return $"byte {position}";
    }

    private static string? MlucText(ReadOnlySpan<byte> data)
    {
        if (data.Length < 28 || !data[..4].SequenceEqual("mluc"u8))
            return null;
        int length = (int)BinaryPrimitives.ReadUInt32BigEndian(data[20..]);
        int start = (int)BinaryPrimitives.ReadUInt32BigEndian(data[24..]);
        if (start < 0 || length < 0 || start + length > data.Length)
            return null;
        return System.Text.Encoding.BigEndianUnicode.GetString(data.Slice(start, length));
    }

    private static bool TryReadTags(byte[] profile, out List<Tag> tags)
    {
        tags = [];
        if (profile.Length < HeaderSize + 4)
            return false;
        uint count = BinaryPrimitives.ReadUInt32BigEndian(profile.AsSpan(HeaderSize));
        if (count > (profile.Length - HeaderSize - 4) / 12)
            return false;
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> entry = profile.AsSpan(HeaderSize + 4 + (12 * i), 12);
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
            uint length = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
            if (offset > profile.Length || length > profile.Length - offset)
                return false;
            tags.Add(new Tag(System.Text.Encoding.ASCII.GetString(entry[..4]), (int)offset, (int)length));
        }
        return true;
    }

    private readonly record struct Tag(string Signature, int Offset, int Length);

    // `Count` big-endian integers of `Unit` bytes from `Start`.
    private readonly record struct Entries(int Start, int Count, int Unit, bool Signed);
}
