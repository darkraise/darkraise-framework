using System.Buffers.Binary;

namespace Darkraise.IO.Containers;

// IFDs in depth-first order: IFD0, its sub-IFDs, then the next IFD. Value offsets are keyed by that order's index.
internal sealed record TiffLayout(
    long TotalSize,
    IReadOnlyList<long> IfdOffsets,
    IReadOnlyList<long> NextFieldOffsets,
    IReadOnlyDictionary<(int Ifd, ushort Tag), long> ValueOffsets
);

// Builds classic TIFF IFDs. Layout reserves the pinned values first, then places each IFD followed by its unpinned
// out-of-line values at the first even offset at or after the start that touches nothing already placed.
internal sealed class TiffIfdWriter(bool littleEndian)
{
    private const long MaxFileSize = 1L << 32;

    private readonly List<TiffIfdBuilder> _chain = [];
    private TiffLayout? _layout;
    private long _startOffset;
    private List<TiffIfdBuilder> _ordered = [];

    public TiffIfdBuilder AddIfd()
    {
        var ifd = new TiffIfdBuilder(this, littleEndian);
        _chain.Add(ifd);
        Invalidate();
        return ifd;
    }

    public TiffLayout Layout(long startOffset)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startOffset, 8);
        var ordered = new List<TiffIfdBuilder>();
        foreach (TiffIfdBuilder ifd in _chain)
        {
            Collect(ifd, ordered);
        }

        var occupied = new List<(long Start, long End)>();
        var values = new Dictionary<(int Ifd, ushort Tag), long>();
        for (int i = 0; i < ordered.Count; i++)
        {
            foreach (TiffIfdBuilder.Entry entry in ordered[i].Entries)
            {
                if (entry.Pin is not long pin)
                {
                    continue;
                }

                long size = entry.DataSize;
                if (size <= 4)
                {
                    throw new InvalidOperationException($"Tag 0x{entry.Tag:X4} is stored inline and cannot be pinned.");
                }

                if (pin < 8)
                {
                    throw new InvalidOperationException($"Tag 0x{entry.Tag:X4} is pinned at {pin}, inside the 8-byte header.");
                }

                if (pin < startOffset)
                {
                    throw new InvalidOperationException(
                        $"Tag 0x{entry.Tag:X4} is pinned at {pin}, below the layout start {startOffset}."
                    );
                }

                if (pin + size > MaxFileSize)
                {
                    throw new InvalidOperationException($"Tag 0x{entry.Tag:X4} pinned at {pin}+{size} passes 4 GiB.");
                }

                foreach ((long start, long end) in occupied)
                {
                    if (pin < end && start < pin + size)
                    {
                        throw new InvalidOperationException(
                            $"Tag 0x{entry.Tag:X4} pinned at {pin}+{size} overlaps another pin at {start}."
                        );
                    }
                }

                Insert(occupied, pin, pin + size);
                values[(i, entry.Tag)] = pin;
            }
        }

        var ifdOffsets = new long[ordered.Count];
        var nextFields = new long[ordered.Count];
        for (int i = 0; i < ordered.Count; i++)
        {
            IList<TiffIfdBuilder.Entry> entries = ordered[i].Entries;
            ifdOffsets[i] = Place(occupied, startOffset, 2 + (12L * entries.Count) + 4);
            nextFields[i] = ifdOffsets[i] + 2 + (12L * entries.Count);
            foreach (TiffIfdBuilder.Entry entry in entries)
            {
                if (entry.Pin is null && entry.DataSize > 4)
                {
                    values[(i, entry.Tag)] = Place(occupied, startOffset, entry.DataSize);
                }
            }
        }

        long total = Math.Max(startOffset, occupied.Count == 0 ? 0 : occupied.Max(r => r.End));
        _ordered = ordered;
        _startOffset = startOffset;
        _layout = new TiffLayout(total, ifdOffsets, nextFields, values);
        return _layout;
    }

    // Patches the first IFD, in depth-first order, that holds the tag.
    public void SetValues(ushort tag, ReadOnlySpan<ulong> values)
    {
        var ordered = new List<TiffIfdBuilder>();
        foreach (TiffIfdBuilder ifd in _chain)
        {
            Collect(ifd, ordered);
        }

        TiffIfdBuilder holder =
            ordered.Find(ifd => ifd.Has(tag)) ?? throw new InvalidOperationException($"No IFD holds tag 0x{tag:X4}.");
        holder.SetValues(tag, values);
    }

    // Writes the header when asked and every byte from the layout start to TotalSize; the bytes between the header
    // and the layout start are left as they are.
    public void WriteTo(Span<byte> destination, bool withHeader)
    {
        TiffLayout layout = _layout ?? throw new InvalidOperationException("Layout must run after the last change.");
        if (destination.Length < layout.TotalSize)
        {
            throw new ArgumentException(
                $"The destination holds {destination.Length} bytes, the layout {layout.TotalSize}.",
                nameof(destination)
            );
        }

        if (withHeader)
        {
            destination[0] = destination[1] = littleEndian ? (byte)'I' : (byte)'M';
            Write16(destination[2..], 42);
            Write32(destination[4..], layout.IfdOffsets.Count == 0 ? 0 : (uint)layout.IfdOffsets[0]);
        }

        destination[(int)_startOffset..(int)layout.TotalSize].Clear();
        var index = new Dictionary<TiffIfdBuilder, int>();
        for (int i = 0; i < _ordered.Count; i++)
        {
            index[_ordered[i]] = i;
        }

        for (int i = 0; i < _ordered.Count; i++)
        {
            TiffIfdBuilder ifd = _ordered[i];
            Span<byte> table = destination[(int)layout.IfdOffsets[i]..];
            Write16(table, (ushort)ifd.Entries.Count);
            int at = 2;
            foreach (TiffIfdBuilder.Entry entry in ifd.Entries)
            {
                byte[] data = entry.Children is { } children
                    ? Pointers(children.Select(child => layout.IfdOffsets[index[child]]))
                    : entry.Data;
                Write16(table[at..], entry.Tag);
                Write16(table[(at + 2)..], entry.Type);
                Write32(table[(at + 4)..], (uint)entry.Count);
                if (data.Length <= 4)
                {
                    data.CopyTo(table[(at + 8)..]);
                }
                else
                {
                    long valueAt = layout.ValueOffsets[(i, entry.Tag)];
                    Write32(table[(at + 8)..], (uint)valueAt);
                    data.CopyTo(destination[(int)valueAt..]);
                }

                at += 12;
            }

            int chainIndex = _chain.IndexOf(ifd);
            uint next =
                chainIndex >= 0 && chainIndex + 1 < _chain.Count ? (uint)layout.IfdOffsets[index[_chain[chainIndex + 1]]] : 0;
            Write32(table[at..], next);
        }
    }

    internal void Invalidate() => _layout = null;

    private static void Collect(TiffIfdBuilder ifd, List<TiffIfdBuilder> ordered)
    {
        ordered.Add(ifd);
        foreach (TiffIfdBuilder.Entry entry in ifd.Entries)
        {
            foreach (TiffIfdBuilder child in entry.Children ?? [])
            {
                Collect(child, ordered);
            }
        }
    }

    private static long Place(List<(long Start, long End)> occupied, long startOffset, long size)
    {
        long position = Align(startOffset);
        foreach ((long start, long end) in occupied)
        {
            if (end <= position)
            {
                continue;
            }

            if (start >= position + size)
            {
                break;
            }

            position = Align(end);
        }

        if (position + size > MaxFileSize)
        {
            throw new InvalidOperationException($"The layout passes 4 GiB placing {size} bytes at {position}.");
        }

        Insert(occupied, position, position + size);
        return position;
    }

    private static void Insert(List<(long Start, long End)> occupied, long start, long end)
    {
        int at = occupied.FindIndex(r => r.Start > start);
        occupied.Insert(at < 0 ? occupied.Count : at, (start, end));
    }

    private static long Align(long offset) => (offset + 1) & ~1L;

    private byte[] Pointers(IEnumerable<long> offsets)
    {
        long[] values = [.. offsets];
        var data = new byte[4 * values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            Write32(data.AsSpan(4 * i), (uint)values[i]);
        }

        return data;
    }

    private void Write16(Span<byte> destination, ushort value)
    {
        if (littleEndian)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(destination, value);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(destination, value);
        }
    }

    private void Write32(Span<byte> destination, uint value)
    {
        if (littleEndian)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(destination, value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(destination, value);
        }
    }
}

internal sealed class TiffIfdBuilder
{
    private readonly TiffIfdWriter _writer;
    private readonly bool _littleEndian;
    private readonly SortedList<ushort, Entry> _entries = [];

    internal TiffIfdBuilder(TiffIfdWriter writer, bool littleEndian)
    {
        _writer = writer;
        _littleEndian = littleEndian;
    }

    internal IList<Entry> Entries => _entries.Values;

    // BYTE, SHORT, LONG, SBYTE, SSHORT, SLONG and IFD; a signed value is passed as its two's-complement bits.
    public void Add(ushort tag, ushort type, ReadOnlySpan<ulong> values)
    {
        if (IntegerSize(type) == 0)
        {
            throw new ArgumentException($"Type {type} is not an integer type Add writes.", nameof(type));
        }

        AddEntry(new Entry(tag, type, values.Length, Encode(tag, type, values)) { IsInteger = true });
    }

    public void AddAscii(ushort tag, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var data = new byte[value.Length + 1];
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] is '\0' or > '\x7F')
            {
                throw new ArgumentException($"Tag 0x{tag:X4}: character {i} is NUL or outside ASCII.", nameof(value));
            }

            data[i] = (byte)value[i];
        }

        AddEntry(new Entry(tag, 2, data.Length, data));
    }

    // RATIONAL (two unsigned 32-bit halves) or SRATIONAL (two signed ones).
    public void AddRationals(ushort tag, ushort type, ReadOnlySpan<(long, long)> values)
    {
        if (type is not (5 or 10))
        {
            throw new ArgumentException($"Type {type} is not RATIONAL or SRATIONAL.", nameof(type));
        }

        var data = new byte[8 * values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            (long numerator, long denominator) = values[i];
            bool fits =
                type == 5
                    ? numerator is >= 0 and <= uint.MaxValue && denominator is >= 0 and <= uint.MaxValue
                    : numerator is >= int.MinValue and <= int.MaxValue && denominator is >= int.MinValue and <= int.MaxValue;
            if (!fits)
            {
                throw new ArgumentException(
                    $"Tag 0x{tag:X4}: ({numerator}, {denominator}) does not fit type {type}.",
                    nameof(values)
                );
            }

            WriteBits(data.AsSpan(8 * i), (ulong)numerator, 4);
            WriteBits(data.AsSpan((8 * i) + 4), (ulong)denominator, 4);
        }

        AddEntry(new Entry(tag, type, values.Length, data));
    }

    // Raw stored bytes, already in the file's byte order, of any classic TIFF type.
    public void AddBytes(ushort tag, ushort type, ReadOnlySpan<byte> raw)
    {
        int size = TiffEntry.TypeSize(type);
        if (size == 0 || type > 13)
        {
            throw new ArgumentException($"Type {type} is not a classic TIFF type.", nameof(type));
        }

        if (raw.Length % size != 0)
        {
            throw new ArgumentException(
                $"Tag 0x{tag:X4}: {raw.Length} bytes is not a whole number of type {type} values.",
                nameof(raw)
            );
        }

        AddEntry(new Entry(tag, type, raw.Length / size, raw.ToArray()));
    }

    // A LONG pointer entry; each call with the same tag adds another sub-IFD to it.
    public TiffIfdBuilder AddSubIfd(ushort pointerTag)
    {
        var child = new TiffIfdBuilder(_writer, _littleEndian);
        if (_entries.TryGetValue(pointerTag, out Entry? existing))
        {
            if (existing.Children is null)
            {
                throw new ArgumentException($"Tag 0x{pointerTag:X4} is already added.", nameof(pointerTag));
            }

            existing.Children.Add(child);
        }
        else
        {
            AddEntry(new Entry(pointerTag, 4, 0, []) { Children = [child] });
        }

        _writer.Invalidate();
        return child;
    }

    public void Pin(ushort tag, long offset)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        if (!_entries.TryGetValue(tag, out Entry? entry))
        {
            throw new ArgumentException($"Tag 0x{tag:X4} is not in this IFD.", nameof(tag));
        }

        entry.Pin = offset;
        _writer.Invalidate();
    }

    // Replaces the values of an Add entry with as many values of the same type, so a layout stays valid.
    public void SetValues(ushort tag, ReadOnlySpan<ulong> values)
    {
        if (!_entries.TryGetValue(tag, out Entry? entry))
        {
            throw new InvalidOperationException($"Tag 0x{tag:X4} is not in this IFD.");
        }

        if (!entry.IsInteger)
        {
            throw new InvalidOperationException($"Tag 0x{tag:X4} has type {entry.Type}, whose values Add did not write.");
        }

        if (values.Length != entry.Count)
        {
            throw new InvalidOperationException($"Tag 0x{tag:X4} holds {entry.Count} values, not {values.Length}.");
        }

        entry.Data = Encode(tag, entry.Type, values);
    }

    internal bool Has(ushort tag) => _entries.ContainsKey(tag);

    private static int IntegerSize(ushort type) =>
        type switch
        {
            1 or 6 => 1,
            3 or 8 => 2,
            4 or 9 or 13 => 4,
            _ => 0,
        };

    private void AddEntry(Entry entry)
    {
        if (!_entries.TryAdd(entry.Tag, entry))
        {
            throw new ArgumentException($"Tag 0x{entry.Tag:X4} is already added.", nameof(entry));
        }

        _writer.Invalidate();
    }

    private byte[] Encode(ushort tag, ushort type, ReadOnlySpan<ulong> values)
    {
        int size = IntegerSize(type);
        var data = new byte[size * values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            ulong value = values[i];
            long signed = unchecked((long)value);
            bool fits = type switch
            {
                1 => value <= byte.MaxValue,
                3 => value <= ushort.MaxValue,
                4 or 13 => value <= uint.MaxValue,
                6 => signed is >= sbyte.MinValue and <= sbyte.MaxValue,
                8 => signed is >= short.MinValue and <= short.MaxValue,
                _ => signed is >= int.MinValue and <= int.MaxValue,
            };
            if (!fits)
            {
                throw new ArgumentException($"Tag 0x{tag:X4}: value {value} does not fit type {type}.", nameof(values));
            }

            WriteBits(data.AsSpan(size * i), value, size);
        }

        return data;
    }

    private void WriteBits(Span<byte> destination, ulong value, int size)
    {
        for (int i = 0; i < size; i++)
        {
            int shift = 8 * (_littleEndian ? i : size - 1 - i);
            destination[i] = (byte)(value >> shift);
        }
    }

    internal sealed class Entry(ushort tag, ushort type, int count, byte[] data)
    {
        public ushort Tag { get; } = tag;

        public ushort Type { get; } = type;

        public int Count => Children?.Count ?? count;

        public byte[] Data { get; set; } = data;

        public bool IsInteger { get; init; }

        public long? Pin { get; set; }

        public List<TiffIfdBuilder>? Children { get; init; }

        public long DataSize => Children is { } children ? 4L * children.Count : Data.Length;
    }
}
