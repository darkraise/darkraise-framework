using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// Writes TIFF files entry by entry for the codec's tests: classic or BigTIFF, either byte order, entries in the order
// added (duplicates and unsorted tags included), values stored as given, so malformed files can be written as easily
// as sound ones. Each directory is written after its values, its strip data and the directories its pointers name.
internal sealed class TiffTestFile(bool little = true, bool bigTiff = false)
{
    public bool Little { get; } = little;

    public bool BigTiff { get; } = bigTiff;

    public List<TiffTestDirectory> Chain { get; } = [];

    // Replaces the header's first-directory offset.
    public ulong? FirstOverride { get; set; }

    public TiffTestDirectory Add(TiffTestDirectory directory)
    {
        Chain.Add(directory);
        return directory;
    }

    public TiffTestDirectory NewDirectory() => new(this);

    // A sound page: its size, samples and photometric, uncompressed data of zeros in one strip.
    public TiffTestDirectory Page(int width, int height, int bitsPerSample = 8, int samples = 1, int photometric = 1)
    {
        TiffTestDirectory page = NewDirectory()
            .Long(256, (uint)width)
            .Long(257, (uint)height)
            .Short(258, [.. Enumerable.Repeat(bitsPerSample, samples)])
            .Short(259, 1)
            .Short(262, photometric)
            .Short(277, samples)
            .Long(278, (uint)height);
        int rowBytes = ((width * bitsPerSample * samples) + 7) / 8;
        return page.Strip(new byte[rowBytes * height]);
    }

    // A page of one progressive 4:2:0 JPEG strip, or tile, in YCbCr, side x side, of a gradient; a tile's side is a
    // multiple of 16.
    public TiffTestDirectory AddProgressiveJpegPage(int side, bool tiled = false)
    {
        using var gradient = global::Darkraise.Imaging.Pixels.PixelBuffer.Allocate(
            side,
            side,
            global::Darkraise.Imaging.Pixels.PixelFormat.Rgb8
        );
        for (int y = 0; y < side; y++)
        {
            Span<byte> row = gradient.GetRow(0, y);
            for (int x = 0; x < side; x++)
            {
                row[x * 3] = (byte)(x * 255 / Math.Max(1, side - 1));
                row[(x * 3) + 1] = (byte)(y * 255 / Math.Max(1, side - 1));
                row[(x * 3) + 2] = (byte)((x + y) * 255 / Math.Max(1, (2 * side) - 2));
            }
        }

        using var jpeg = new MemoryStream();
        global::Darkraise
            .Imaging.Codecs.CodecRegistry.CreateDefault()
            .Encode(
                "jpeg",
                [new global::Darkraise.Imaging.Codecs.EncodeFrame(gradient)],
                jpeg,
                new global::Darkraise.Imaging.Codecs.Jpeg.JpegEncoderOptions { Progressive = true }
            );
        TiffTestDirectory page = Add(Page(side, 1, samples: 3, photometric: 6))
            .Remove(257)
            .Long(257, (uint)side)
            .Remove(259)
            .Short(259, 7)
            .Remove(278)
            .Short(530, 2, 2);
        return tiled
            ? page.Long(322, (uint)side).Long(323, (uint)side).Segments([jpeg.ToArray()], tiles: true)
            : page.Long(278, (uint)side).Strip(jpeg.ToArray());
    }

    public byte[] Build()
    {
        var output = new List<byte>(new byte[BigTiff ? 16 : 8]);
        var nextFields = new List<(int At, TiffTestDirectory Directory)>();
        foreach (TiffTestDirectory directory in Chain)
            Place(directory, output, nextFields);

        byte[] file = [.. output];
        file[0] = file[1] = Little ? (byte)'I' : (byte)'M';
        Write(file.AsSpan(2), 2, BigTiff ? 43UL : 42UL);
        if (BigTiff)
        {
            Write(file.AsSpan(4), 2, 8);
            Write(file.AsSpan(8), 8, FirstOverride ?? (ulong)(Chain.Count == 0 ? 0 : Chain[0].Offset));
        }
        else
        {
            Write(file.AsSpan(4), 4, FirstOverride ?? (ulong)(Chain.Count == 0 ? 0 : Chain[0].Offset));
        }

        var indexes = new Dictionary<TiffTestDirectory, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < Chain.Count; i++)
            indexes.TryAdd(Chain[i], i);
        foreach ((int at, TiffTestDirectory directory) in nextFields)
        {
            int index = indexes.GetValueOrDefault(directory, -1);
            ulong next = directory.NextOverride ?? (index >= 0 && index + 1 < Chain.Count ? (ulong)Chain[index + 1].Offset : 0UL);
            Write(file.AsSpan(at), BigTiff ? 8 : 4, next);
        }

        return file;
    }

    public byte[] Encode(ushort type, IReadOnlyList<ulong> values)
    {
        int size = TypeSize(type);
        var bytes = new byte[size * values.Count];
        for (int i = 0; i < values.Count; i++)
            Write(bytes.AsSpan(i * size), size, values[i]);
        return bytes;
    }

    public void Write(Span<byte> destination, int size, ulong value)
    {
        for (int i = 0; i < size; i++)
        {
            int shift = 8 * (Little ? i : size - 1 - i);
            destination[i] = (byte)(value >> shift);
        }
    }

    internal static int TypeSize(ushort type) =>
        type switch
        {
            1 or 2 or 6 or 7 => 1,
            3 or 8 => 2,
            4 or 9 or 11 or 13 => 4,
            5 or 10 or 12 or 16 or 17 or 18 => 8,
            _ => 0,
        };

    private void Place(TiffTestDirectory directory, List<byte> output, List<(int, TiffTestDirectory)> nextFields)
    {
        int fieldSize = BigTiff ? 8 : 4;
        var fields = new List<byte[]>();
        var valuesAt = new List<int>();
        foreach (TiffTestEntry entry in directory.Entries)
        {
            var field = new byte[fieldSize];
            valuesAt.Add(-1);
            if (entry.Child is { } child)
            {
                Place(child, output, nextFields);
                Write(field, InlineSize(entry, fieldSize), (ulong)child.Offset);
            }
            else if (entry.Field is { } raw)
            {
                Write(field, fieldSize, raw);
            }
            else if (entry.Value.Length <= fieldSize)
            {
                entry.Value.CopyTo(field, 0);
            }
            else
            {
                Align(output);
                valuesAt[^1] = output.Count;
                Write(field, fieldSize, (ulong)output.Count);
                output.AddRange(entry.Value);
            }

            fields.Add(field);
        }

        Align(output);
        directory.Offset = output.Count;
        int countSize = BigTiff ? 8 : 2;
        var table = new byte[countSize + (directory.Entries.Count * (BigTiff ? 20 : 12)) + fieldSize];
        Write(table, countSize, directory.CountOverride ?? (ulong)directory.Entries.Count);
        int at = countSize;
        for (int i = 0; i < directory.Entries.Count; i++)
        {
            TiffTestEntry entry = directory.Entries[i];
            Write(table.AsSpan(at), 2, entry.Tag);
            Write(table.AsSpan(at + 2), 2, entry.Type);
            Write(table.AsSpan(at + 4), BigTiff ? 8 : 4, entry.Count);
            fields[i].CopyTo(table, at + (BigTiff ? 12 : 8));
            at += BigTiff ? 20 : 12;
        }

        nextFields.Add((directory.Offset + at, directory));
        output.AddRange(table);
        foreach ((int index, byte[] data) in directory.StripData)
        {
            Align(output);
            int offset = output.Count;
            output.AddRange(data);
            int field = directory.Offset + countSize + (index * (BigTiff ? 20 : 12)) + (BigTiff ? 12 : 8);
            int size = InlineSize(directory.Entries[index], fieldSize);
            Write(CollectionsMarshal.AsSpan(output).Slice(field, size), size, (ulong)offset);
        }

        foreach ((int index, byte[][] blocks) in directory.SegmentData)
        {
            var offsets = new List<ulong>();
            foreach (byte[] block in blocks)
            {
                Align(output);
                offsets.Add((ulong)output.Count);
                output.AddRange(block);
            }

            byte[] encoded = Encode(4, offsets);
            int arrayAt =
                valuesAt[index] >= 0
                    ? valuesAt[index]
                    : directory.Offset + countSize + (index * (BigTiff ? 20 : 12)) + (BigTiff ? 12 : 8);
            encoded.CopyTo(CollectionsMarshal.AsSpan(output).Slice(arrayAt, encoded.Length));
        }
    }

    // The bytes of its value field that a count-1 value takes, the first ones in either byte order.
    private static int InlineSize(TiffTestEntry entry, int fieldSize) => Math.Min(TypeSize(entry.Type), fieldSize);

    private static void Align(List<byte> output)
    {
        if (output.Count % 2 != 0)
            output.Add(0);
    }
}

internal sealed record TiffTestEntry(ushort Tag, ushort Type, ulong Count, byte[] Value)
{
    // A pointer to a directory written before this one's table.
    public TiffTestDirectory? Child { get; init; }

    // The value field as stored, whatever the count and type say.
    public ulong? Field { get; init; }
}

internal sealed class TiffTestDirectory(TiffTestFile file)
{
    public List<TiffTestEntry> Entries { get; } = [];

    // Strip data written after the table; the entry at the index gets its offset.
    public List<(int EntryIndex, byte[] Data)> StripData { get; } = [];

    // Segments written after the table; the LONG offsets entry at the index gets their offsets.
    public List<(int EntryIndex, byte[][] Data)> SegmentData { get; } = [];

    public int Offset { get; set; }

    public ulong? NextOverride { get; set; }

    public ulong? CountOverride { get; set; }

    public TiffTestDirectory Entry(ushort tag, ushort type, IReadOnlyList<ulong> values)
    {
        Entries.Add(new TiffTestEntry(tag, type, (ulong)values.Count, file.Encode(type, values)));
        return this;
    }

    public TiffTestDirectory Short(ushort tag, params int[] values) => Entry(tag, 3, [.. values.Select(v => (ulong)v)]);

    public TiffTestDirectory Long(ushort tag, params uint[] values) => Entry(tag, 4, [.. values.Select(v => (ulong)v)]);

    public TiffTestDirectory Rational(ushort tag, uint numerator, uint denominator)
    {
        var value = new byte[8];
        file.Write(value, 4, numerator);
        file.Write(value.AsSpan(4), 4, denominator);
        Entries.Add(new TiffTestEntry(tag, 5, 1, value));
        return this;
    }

    public TiffTestDirectory Ascii(ushort tag, string text)
    {
        byte[] value = [.. Encoding.ASCII.GetBytes(text), 0];
        Entries.Add(new TiffTestEntry(tag, 2, (ulong)value.Length, value));
        return this;
    }

    public TiffTestDirectory Bytes(ushort tag, ushort type, byte[] value)
    {
        int size = TiffTestFile.TypeSize(type);
        Entries.Add(new TiffTestEntry(tag, type, (ulong)(size == 0 ? value.Length : value.Length / size), value));
        return this;
    }

    // An entry whose value field holds raw, whatever its type and count.
    public TiffTestDirectory Raw(ushort tag, ushort type, ulong count, ulong field)
    {
        Entries.Add(new TiffTestEntry(tag, type, count, []) { Field = field });
        return this;
    }

    public TiffTestDirectory Pointer(ushort tag, TiffTestDirectory child, ushort type = 4)
    {
        Entries.Add(new TiffTestEntry(tag, type, 1, []) { Child = child });
        return this;
    }

    // Sets StripOffsets and StripByteCounts to one strip holding data.
    public TiffTestDirectory Strip(byte[] data)
    {
        Remove(273);
        Remove(279);
        Entries.Add(new TiffTestEntry(273, 4, 1, new byte[4]));
        StripData.Add((Entries.Count - 1, data));
        return Long(279, (uint)data.Length);
    }

    // Sets the offsets and byte counts of segments holding data: of strips, or of tiles.
    public TiffTestDirectory Segments(IReadOnlyList<byte[]> data, bool tiles = false)
    {
        foreach (ushort tag in (ushort[])[273, 279, 324, 325])
            Remove(tag);
        Entries.Add(new TiffTestEntry(tiles ? (ushort)324 : (ushort)273, 4, (ulong)data.Count, new byte[data.Count * 4]));
        SegmentData.Add((Entries.Count - 1, [.. data]));
        return Long(tiles ? (ushort)325 : (ushort)279, [.. data.Select(d => (uint)d.Length)]);
    }

    public TiffTestDirectory Remove(ushort tag)
    {
        int index = Entries.FindIndex(e => e.Tag == tag);
        if (index >= 0)
        {
            Entries.RemoveAt(index);
            StripData.RemoveAll(s => s.EntryIndex == index);
            SegmentData.RemoveAll(s => s.EntryIndex == index);
            for (int i = 0; i < StripData.Count; i++)
            {
                if (StripData[i].EntryIndex > index)
                    StripData[i] = (StripData[i].EntryIndex - 1, StripData[i].Data);
            }

            for (int i = 0; i < SegmentData.Count; i++)
            {
                if (SegmentData[i].EntryIndex > index)
                    SegmentData[i] = (SegmentData[i].EntryIndex - 1, SegmentData[i].Data);
            }
        }

        return this;
    }
}
