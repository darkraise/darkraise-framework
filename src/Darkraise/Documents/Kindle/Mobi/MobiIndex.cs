using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>An entry of an index: its name, and numbers under the numbers of what they tell.</summary>
internal sealed record MobiIndexEntry(string Name, Dictionary<int, int[]> Tags)
{
    /// <summary>A number of the entry; null when it is not there.</summary>
    internal int? Value(int tag, int place = 0) =>
        Tags.TryGetValue(tag, out int[]? values) && place < values.Length ? values[place] : null;
}

/// <summary>
/// An index of a book, which is several records (INDX): of its table of contents, or of the parts of its text. After
/// foliate-js (MIT; John Factotum).
/// </summary>
internal sealed class MobiIndex
{
    private const int HeaderBytes = 56;
    private const int MaxTableBytes = 1024;
    private const int MaxEntries = 1 << 18;
    private const int MaxValues = 1 << 21;
    private const int MaxLabelBytes = 1 << 24;

    private readonly List<byte[]> _texts = [];
    private readonly Encoding _encoding;
    private int _values;
    private int _labelBytes;

    internal MobiIndex(PalmDatabase database, int start, uint place, Encoding encoding)
    {
        _encoding = encoding;
        if (place >= database.Count)
            throw Damaged();
        int first = start + (int)place;
        byte[] record = database.Record(first);
        CheckHeader(record);
        uint length = Number(record, 4),
            records = Number(record, 24),
            texts = Number(record, 52);
        if (length > record.Length - 12 || records > database.Count || texts > database.Count)
            throw Damaged();
        ReadOnlySpan<byte> table = record.AsSpan((int)length);
        uint tableBytes = Number(record, (int)length + 4),
            controls = Number(record, (int)length + 8);
        if (
            !table.StartsWith("TAGX"u8)
            || tableBytes < 12
            || tableBytes > table.Length
            || tableBytes > MaxTableBytes
            || controls > 64
        )
            throw Damaged();
        table = table[12..(int)tableBytes];

        for (int i = 0; i < records; i++)
            ReadEntries(database.Record(first + 1 + i), table, (int)controls);
        for (int i = 0; i < texts; i++)
            _texts.Add(database.Record(first + 1 + (int)records + i));
    }

    internal List<MobiIndexEntry> Entries { get; } = [];

    /// <summary>A text that an entry names by its place; null when there is none.</summary>
    internal string? Text(int? place)
    {
        if (place is not { } at || at >> 16 >= _texts.Count)
            return null;
        ReadOnlySpan<byte> record = _texts[at >> 16].AsSpan(Math.Min(at & 0xFFFF, _texts[at >> 16].Length));
        if (record.IsEmpty)
            return null;
        int length = Next(ref record);
        length = Math.Min(length, record.Length);
        // Many entries may name the same long text.
        _labelBytes += length;
        if (_labelBytes > MaxLabelBytes)
            throw new LimitExceededException("The names in an index of the book are too long.");
        return _encoding.GetString(record[..length]);
    }

    private static MalformedFileException Damaged() => PalmDatabase.Damaged("an index is not valid");

    private static uint Number(byte[] record, int at) => BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(at));

    private static void CheckHeader(byte[] record)
    {
        if (record.Length < HeaderBytes || !record.AsSpan().StartsWith("INDX"u8))
            throw Damaged();
    }

    // Seven bits a byte, the last one with the highest bit set.
    private static int Next(ref ReadOnlySpan<byte> bytes)
    {
        int value = 0;
        for (int i = 0; i < 4; i++)
        {
            if (bytes.IsEmpty)
                throw Damaged();
            byte part = bytes[0];
            bytes = bytes[1..];
            value = (value << 7) | (part & 0x7F);
            if ((part & 0x80) != 0)
                break;
        }

        return value;
    }

    private void ReadEntries(byte[] record, ReadOnlySpan<byte> table, int controls)
    {
        CheckHeader(record);
        uint places = Number(record, 20),
            count = Number(record, 24);
        if (places > record.Length - 4 || count > (record.Length - places - 4) / 2)
            throw Damaged();
        if (count > MaxEntries - Entries.Count)
            throw new LimitExceededException("An index of the book has too many entries.");
        for (int i = 0; i < count; i++)
        {
            int at = BinaryPrimitives.ReadUInt16BigEndian(record.AsSpan((int)places + 4 + (i * 2)));
            if (at >= record.Length || at + 1 + record[at] + controls > record.Length)
                throw Damaged();
            Entries.Add(ReadEntry(record.AsSpan(at), table, controls));
        }
    }

    private void Count()
    {
        if (++_values > MaxValues)
            throw new LimitExceededException("An index of the book has too many numbers.");
    }

    private MobiIndexEntry ReadEntry(ReadOnlySpan<byte> entry, ReadOnlySpan<byte> table, int controls)
    {
        string name = Encoding.Latin1.GetString(entry.Slice(1, entry[0]));
        ReadOnlySpan<byte> control = entry.Slice(1 + entry[0], controls),
            rest = entry[(1 + entry[0] + controls)..];
        // How many values a tag has, or how many bytes; all of these stand before the first value.
        var found = new List<(int Tag, int Count, int Bytes)>();
        for (; table.Length >= 4; table = table[4..])
        {
            (byte tag, byte size, byte mask, byte end) = (table[0], table[1], table[2], table[3]);
            if ((end & 1) != 0)
            {
                control = control[Math.Min(1, control.Length)..];
                continue;
            }

            if (control.IsEmpty || mask == 0)
                throw Damaged();
            int value = control[0] & mask;
            if (value == 0)
                continue;
            Count();
            if (value == mask && BitOperations.PopCount(mask) > 1)
                found.Add((tag, 0, Next(ref rest)));
            else
                found.Add((tag, (value >> BitOperations.TrailingZeroCount(mask)) * size, 0));
        }

        var tags = new Dictionary<int, int[]>();
        foreach ((int tag, int count, int bytes) in found)
        {
            var values = new List<int>();
            for (int left = rest.Length; bytes > 0 ? left - rest.Length < bytes : values.Count < count; )
            {
                Count();
                values.Add(Next(ref rest));
            }

            tags[tag] = [.. values];
        }

        return new MobiIndexEntry(name, tags);
    }
}
