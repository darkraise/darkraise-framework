using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.IO.Containers;

// The HEIF item model of a meta box (ISO/IEC 23008-12). Items not listed in iinf are ignored wherever they appear.
internal sealed class HeifMeta
{
    private readonly IsoBmffReader _reader;
    private readonly IsoBox? _idat;
    private readonly Dictionary<uint, HeifItem> _byId;
    private long _itemBytesRead;

    private HeifMeta(IsoBmffReader reader, uint primaryItemId, List<HeifItem> items, IsoBox? idat)
    {
        _reader = reader;
        _idat = idat;
        PrimaryItemId = primaryItemId;
        Items = items;
        _byId = items.ToDictionary(i => i.Id);
    }

    public uint PrimaryItemId { get; }

    public IReadOnlyList<HeifItem> Items { get; }

    public HeifItem? Find(uint id) => _byId.GetValueOrDefault(id);

    public static HeifMeta Read(IsoBmffReader reader, IsoBox meta)
    {
        ArgumentNullException.ThrowIfNull(reader);
        uint primary = 0;
        IsoBox? iinf = null;
        IsoBox? iloc = null;
        IsoBox? iref = null;
        IsoBox? iprp = null;
        IsoBox? idat = null;
        foreach (IsoBox box in reader.Children(meta, skipPayloadBytes: 4))
        {
            switch (box.TypeName)
            {
                case "pitm":
                    var pitm = new Cursor(reader.ReadPayload(box), box);
                    primary = pitm.Version() == 0 ? pitm.U16() : pitm.U32();
                    break;
                case "iinf":
                    iinf = Single(meta, iinf, box);
                    break;
                case "iloc":
                    iloc = Single(meta, iloc, box);
                    break;
                case "iref":
                    iref = Single(meta, iref, box);
                    break;
                case "iprp":
                    iprp = Single(meta, iprp, box);
                    break;
                case "idat":
                    idat = Single(meta, idat, box);
                    break;
            }
        }

        var builders = new List<Builder>();
        var byId = new Dictionary<uint, Builder>();
        if (iinf is { } info)
        {
            foreach (Builder item in ReadInfos(reader, info))
            {
                if (!byId.TryAdd(item.Id, item))
                {
                    throw new MalformedFileException($"box 'iinf' at {info.Offset} lists item {item.Id} twice.");
                }

                builders.Add(item);
            }
        }

        if (iloc is { } locations)
        {
            ReadLocations(reader, locations, byId);
        }

        if (iref is { } references)
        {
            ReadReferences(reader, references, byId);
        }

        if (iprp is { } properties)
        {
            ReadProperties(reader, properties, byId);
        }

        List<HeifItem> items =
        [
            .. builders.Select(b => new HeifItem(
                b.Id,
                b.Type,
                b.Name,
                b.ContentType,
                b.UriType,
                b.Hidden,
                b.Extents,
                b.ConstructionMethod,
                b.BaseOffset,
                b.References,
                b.Properties,
                b.Located
            )),
        ];
        return new HeifMeta(reader, primary, items, idat);
    }

    // The bytes ReadItemData would read, without reading them.
    public long DeclaredLength(HeifItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        (long regionStart, long regionEnd) = Region(item);
        return Total(item, regionStart, regionEnd);
    }

    // Extents are concatenated in order; a zero length runs to the end of the file (method 0) or of idat (method 1).
    public byte[] ReadItemData(HeifItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        (long regionStart, long regionEnd) = Region(item);
        long total = Total(item, regionStart, regionEnd);
        long at = item.Extents.Count > 0 ? Range(item, item.Extents[0], regionStart, regionEnd).Start : regionStart;
        ContainerLimits limits = _reader.Limits;
        if (total > limits.MaxItemBytes)
        {
            throw new ImageLimitExceededException(
                $"item {item.Id} at {at} declares {total} bytes, over the MaxItemBytes cap of {limits.MaxItemBytes}."
            );
        }

        if (total > limits.MaxInputBytes - _itemBytesRead)
        {
            throw new ImageLimitExceededException(
                $"item {item.Id} at {at} declares {total} bytes with {_itemBytesRead} item bytes already read, over the MaxInputBytes cap of {limits.MaxInputBytes}."
            );
        }

        byte[] data = _reader.Budget.Allocate<byte>(total, $"item {item.Id}", at);
        _itemBytesRead += total;
        int position = 0;
        for (int e = 0; e < item.Extents.Count; e++)
        {
            ContainerCheckpoints.Check(ContainerCheckpoints.HeifItemExtent, e, _reader.CancellationToken);
            (long start, long length) = Range(item, item.Extents[e], regionStart, regionEnd);
            Span<byte> destination = data.AsSpan(position, (int)length);
            int read = _reader.Source.ReadAt(start, destination);
            if (read != destination.Length)
            {
                throw new MalformedFileException($"item {item.Id} extent at {start} declares {length} bytes, {read} available.");
            }

            position += (int)length;
        }

        return data;
    }

    private (long Start, long End) Region(HeifItem item)
    {
        if (!item.Located)
        {
            throw new MalformedFileException($"item {item.Id} has no entry in box 'iloc', so its data cannot be located.");
        }

        if (item.ConstructionMethod != 1)
        {
            return (0, _reader.Source.Length);
        }

        IsoBox idat =
            _idat ?? throw new MalformedFileException($"item {item.Id} is stored in box 'idat', which its meta box lacks.");
        return (idat.PayloadOffset, idat.Offset + idat.Size);
    }

    private static long Total(HeifItem item, long regionStart, long regionEnd)
    {
        long total = 0;
        foreach (HeifExtent extent in item.Extents)
        {
            (_, long length) = Range(item, extent, regionStart, regionEnd);
            total = length > long.MaxValue - total ? long.MaxValue : total + length;
        }

        return total;
    }

    public HeifGrid ReadGrid(HeifItem item)
    {
        byte[] data = ReadItemData(item);
        bool wide = data.Length > 1 && (data[1] & 1) != 0;
        int needed = wide ? 12 : 8;
        if (data.Length < needed)
        {
            throw new MalformedFileException(
                $"item {item.Id} grid declares {data.Length} bytes, under its {needed}-byte header."
            );
        }

        ReadOnlySpan<byte> fields = data.AsSpan(4);
        return wide
            ? new HeifGrid(
                data[2] + 1,
                data[3] + 1,
                BinaryPrimitives.ReadUInt32BigEndian(fields),
                BinaryPrimitives.ReadUInt32BigEndian(fields[4..])
            )
            : new HeifGrid(
                data[2] + 1,
                data[3] + 1,
                BinaryPrimitives.ReadUInt16BigEndian(fields),
                BinaryPrimitives.ReadUInt16BigEndian(fields[2..])
            );
    }

    private static IsoBox Single(IsoBox meta, IsoBox? first, IsoBox box) =>
        first is null
            ? box
            : throw new MalformedFileException(
                $"box 'meta' at {meta.Offset} holds a second '{box.TypeName}' box at {box.Offset}, where one is allowed."
            );

    private static (long Start, long Length) Range(HeifItem item, HeifExtent extent, long regionStart, long regionEnd)
    {
        long start = item.BaseOffset > long.MaxValue - regionStart ? long.MaxValue : regionStart + item.BaseOffset;
        start = extent.Offset > long.MaxValue - start ? long.MaxValue : start + extent.Offset;
        long available = start > regionEnd ? 0 : regionEnd - start;
        long length = extent.Length == 0 ? available : extent.Length;
        if (start > regionEnd || length > available)
        {
            throw new MalformedFileException($"item {item.Id} extent at {start} declares {length} bytes, {available} available.");
        }

        return (start, length);
    }

    private static List<Builder> ReadInfos(IsoBmffReader reader, IsoBox iinf)
    {
        int version = reader.ReadFullBoxHeader(iinf).Version;
        int countBytes = version == 0 ? 2 : 4;
        Span<byte> count = stackalloc byte[4];
        if (iinf.PayloadSize < 4 + countBytes || reader.Source.ReadAt(iinf.PayloadOffset + 4, count[..countBytes]) != countBytes)
        {
            throw new MalformedFileException(
                $"box 'iinf' at {iinf.Offset} declares {iinf.PayloadSize} payload bytes, {4 + countBytes} needed."
            );
        }

        long declared = version == 0 ? BinaryPrimitives.ReadUInt16BigEndian(count) : BinaryPrimitives.ReadUInt32BigEndian(count);
        CheckItemCount(reader, iinf, declared);
        List<IsoBox> entries = [.. reader.Children(iinf, 4 + countBytes).Where(b => b.TypeName == "infe")];
        CheckItemCount(reader, iinf, entries.Count);
        var items = new List<Builder>(entries.Count);
        foreach (IsoBox infe in entries)
        {
            var c = new Cursor(reader.ReadPayload(infe), infe);
            byte v = c.Version();
            if (v is not (2 or 3))
            {
                throw new UnsupportedFormatException(
                    $"box 'infe' at {infe.Offset} has version {v}; only versions 2 and 3 are read."
                );
            }

            bool hidden = (c.Flags & 1) != 0;
            uint id = v == 2 ? c.U16() : c.U32();
            c.U16();
            string type = c.FourCc();
            string name = c.Text();
            string? contentType = type == "mime" ? c.Text() : null;
            string? uriType = type == "uri " ? c.Text() : null;
            items.Add(new Builder(id, type, name, contentType, uriType, hidden));
        }

        return items;
    }

    private static void CheckItemCount(IsoBmffReader reader, IsoBox box, long count)
    {
        if (count > reader.Limits.MaxChainLength)
        {
            throw new ImageLimitExceededException(
                $"box '{box.TypeName}' at {box.Offset} declares {count} items, over the MaxChainLength cap of {reader.Limits.MaxChainLength}."
            );
        }
    }

    private static void ReadLocations(IsoBmffReader reader, IsoBox iloc, Dictionary<uint, Builder> byId)
    {
        var c = new Cursor(reader.ReadPayload(iloc), iloc);
        byte version = c.Version();
        if (version > 2)
        {
            throw new UnsupportedFormatException(
                $"box 'iloc' at {iloc.Offset} has version {version}; only versions 0 to 2 are read."
            );
        }

        byte sizes = c.U8();
        byte more = c.U8();
        int offsetSize = FieldSize(iloc, sizes >> 4);
        int lengthSize = FieldSize(iloc, sizes & 0xF);
        int baseSize = FieldSize(iloc, more >> 4);
        int indexSize = version == 0 ? 0 : FieldSize(iloc, more & 0xF);
        long count = version < 2 ? c.U16() : c.U32();
        CheckItemCount(reader, iloc, count);
        var seen = new HashSet<uint>();
        for (long i = 0; i < count; i++)
        {
            ContainerCheckpoints.CheckEntry(ContainerCheckpoints.HeifIloc, i, reader.CancellationToken);
            uint id = version < 2 ? c.U16() : c.U32();
            int method = version == 0 ? 0 : c.U16() & 0xF;
            ushort dataReference = c.U16();
            long baseOffset = Clamp(c.Sized(baseSize));
            int extentCount = c.U16();
            if (method > 1)
            {
                throw new UnsupportedFormatException(
                    $"box 'iloc' at {iloc.Offset} stores item {id} with construction method {method}; only methods 0 and 1 are read."
                );
            }

            if (dataReference != 0)
            {
                throw new UnsupportedFormatException(
                    $"box 'iloc' at {iloc.Offset} stores item {id} through data reference {dataReference}; only the file itself is read."
                );
            }

            int extentBytes = indexSize + offsetSize + lengthSize;
            if (extentBytes == 0 && extentCount > 1)
            {
                // With no stored fields every extent is the whole region, and nothing in the payload bounds the count.
                throw new MalformedFileException(
                    $"box 'iloc' at {iloc.Offset} gives item {id} {extentCount} extents with no stored fields, where one is allowed."
                );
            }

            c.Require((long)extentCount * extentBytes);
            HeifExtent[] extents = reader.Budget.Allocate<HeifExtent>(extentCount, "box 'iloc'", iloc.Offset);
            for (int e = 0; e < extentCount; e++)
            {
                ulong index = c.Sized(indexSize);
                long offset = Clamp(c.Sized(offsetSize));
                long length = Clamp(c.Sized(lengthSize));
                extents[e] = new HeifExtent(offset, length, index);
            }

            if (!seen.Add(id))
            {
                throw new MalformedFileException($"box 'iloc' at {iloc.Offset} lists item {id} twice.");
            }

            if (byId.TryGetValue(id, out Builder? item))
            {
                item.Extents = extents;
                item.ConstructionMethod = method;
                item.BaseOffset = baseOffset;
                item.Located = true;
            }
        }
    }

    private static int FieldSize(IsoBox iloc, int size) =>
        size is 0 or 4 or 8
            ? size
            : throw new MalformedFileException(
                $"box 'iloc' at {iloc.Offset} declares a {size}-byte field; only 0, 4 and 8 bytes are allowed."
            );

    private static long Clamp(ulong value) => value > long.MaxValue ? long.MaxValue : (long)value;

    private static void ReadReferences(IsoBmffReader reader, IsoBox iref, Dictionary<uint, Builder> byId)
    {
        int idBytes = reader.ReadFullBoxHeader(iref).Version == 0 ? 2 : 4;
        foreach (IsoBox reference in reader.Children(iref, skipPayloadBytes: 4))
        {
            var c = new Cursor(reader.ReadPayload(reference), reference);
            uint from = idBytes == 2 ? c.U16() : c.U32();
            int count = c.U16();
            c.Require((long)count * idBytes);
            uint[] to = reader.Budget.Allocate<uint>(count, $"box '{reference.TypeName}'", reference.Offset);
            for (int i = 0; i < count; i++)
            {
                to[i] = idBytes == 2 ? c.U16() : c.U32();
            }

            if (byId.TryGetValue(from, out Builder? item))
            {
                item.References.Add(new HeifReference(reference.TypeName, to));
            }
        }
    }

    private static void ReadProperties(IsoBmffReader reader, IsoBox iprp, Dictionary<uint, Builder> byId)
    {
        List<IsoBox> children = [.. reader.Children(iprp)];
        List<IsoBox> containers = [.. children.Where(b => b.TypeName == "ipco")];
        if (containers.Count > 1)
        {
            throw new MalformedFileException(
                $"box 'iprp' at {iprp.Offset} holds {containers.Count} ipco boxes, where one is allowed."
            );
        }

        List<HeifProperty> properties =
            containers.Count == 0 ? [] : [.. reader.Children(containers[0]).Select(p => Property(reader, p))];
        foreach (IsoBox ipma in children.Where(b => b.TypeName == "ipma"))
        {
            var c = new Cursor(reader.ReadPayload(ipma), ipma);
            byte version = c.Version();
            bool wide = (c.Flags & 1) != 0;
            long count = c.U32();
            CheckItemCount(reader, ipma, count);
            for (long i = 0; i < count; i++)
            {
                ContainerCheckpoints.CheckEntry(ContainerCheckpoints.HeifIpma, i, reader.CancellationToken);
                uint id = version == 0 ? c.U16() : c.U32();
                int associations = c.U8();
                byId.TryGetValue(id, out Builder? item);
                for (int a = 0; a < associations; a++)
                {
                    int raw = wide ? c.U16() : c.U8();
                    int essentialBit = wide ? 0x8000 : 0x80;
                    int index = raw & (essentialBit - 1);
                    if (index == 0)
                    {
                        continue;
                    }

                    if (index > properties.Count)
                    {
                        throw new MalformedFileException(
                            $"box 'ipma' at {ipma.Offset} associates property {index}, past the {properties.Count} properties of its ipco."
                        );
                    }

                    item?.Properties.Add(new HeifPropertyAssociation(index, (raw & essentialBit) != 0, properties[index - 1]));
                }
            }
        }
    }

    private static HeifProperty Property(IsoBmffReader reader, IsoBox box)
    {
        switch (box.TypeName)
        {
            case "ispe":
            {
                var c = new Cursor(reader.ReadPayload(box), box);
                c.Version();
                return new HeifIspe(c.U32(), c.U32());
            }
            case "pixi":
            {
                var c = new Cursor(reader.ReadPayload(box), box);
                c.Version();
                return new HeifPixi(c.Take(c.U8()).ToArray());
            }
            case "colr":
            {
                var c = new Cursor(reader.ReadPayload(box), box);
                string type = c.FourCc();
                if (type == "nclx")
                {
                    return new HeifColrNclx(c.U16(), c.U16(), c.U16(), (c.U8() & 0x80) != 0);
                }

                return type is "prof" or "rICC"
                    ? new HeifColrIcc(type, c.Take(c.Remaining).ToArray())
                    : new HeifOtherProperty(box);
            }
            case "irot":
                return new HeifIrot((new Cursor(reader.ReadPayload(box), box).U8() & 3) * 90);
            case "imir":
                return new HeifImir(new Cursor(reader.ReadPayload(box), box).U8() & 1);
            case "clap":
            {
                var c = new Cursor(reader.ReadPayload(box), box);
                return new HeifClap(c.U32(), c.U32(), c.U32(), c.U32(), (int)c.U32(), c.U32(), (int)c.U32(), c.U32());
            }
            case "auxC":
            {
                var c = new Cursor(KeptPayload(reader, box), box);
                c.Version();
                string type = c.Text();
                return new HeifAuxC(type, c.Take(c.Remaining).ToArray());
            }
            case "av1C" or "hvcC" or "a1op":
                return new HeifOtherProperty(box) { Payload = KeptPayload(reader, box) };
            default:
                return new HeifOtherProperty(box);
        }
    }

    private static byte[] KeptPayload(IsoBmffReader reader, IsoBox box)
    {
        if (box.PayloadSize > reader.Limits.MaxItemBytes)
        {
            throw new ImageLimitExceededException(
                $"box '{box.TypeName}' at {box.Offset} declares {box.PayloadSize} payload bytes, over the MaxItemBytes cap of {reader.Limits.MaxItemBytes}."
            );
        }

        return reader.ReadPayload(box);
    }

    private sealed class Builder(uint id, string type, string name, string? contentType, string? uriType, bool hidden)
    {
        public uint Id { get; } = id;

        public string Type { get; } = type;

        public string Name { get; } = name;

        public string? ContentType { get; } = contentType;

        public string? UriType { get; } = uriType;

        public bool Hidden { get; } = hidden;

        public IReadOnlyList<HeifExtent> Extents { get; set; } = [];

        public int ConstructionMethod { get; set; }

        public long BaseOffset { get; set; }

        public bool Located { get; set; }

        public List<HeifReference> References { get; } = [];

        public List<HeifPropertyAssociation> Properties { get; } = [];
    }

    // Reads a box payload; running past it is a MalformedFileException naming the box.
    private ref struct Cursor(ReadOnlySpan<byte> data, IsoBox box)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int _position;

        public uint Flags { get; private set; }

        public readonly int Remaining => _data.Length - _position;

        public byte Version()
        {
            byte version = U8();
            ReadOnlySpan<byte> flags = Take(3);
            Flags = (uint)((flags[0] << 16) | (flags[1] << 8) | flags[2]);
            return version;
        }

        public readonly void Require(long bytes)
        {
            if (bytes > Remaining)
            {
                throw new MalformedFileException(
                    $"box '{box.TypeName}' at {box.Offset} declares {_data.Length} payload bytes, {_position + bytes} needed."
                );
            }
        }

        public ReadOnlySpan<byte> Take(int count)
        {
            Require(count);
            ReadOnlySpan<byte> taken = _data.Slice(_position, count);
            _position += count;
            return taken;
        }

        public byte U8() => Take(1)[0];

        public ushort U16() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));

        public uint U32() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));

        public ulong Sized(int size) =>
            size switch
            {
                0 => 0,
                4 => U32(),
                _ => BinaryPrimitives.ReadUInt64BigEndian(Take(8)),
            };

        public string FourCc() => IsoBmffReader.TypeNameOf(U32());

        // A string without its terminator runs to the end of the payload.
        public string Text()
        {
            ReadOnlySpan<byte> rest = _data[_position..];
            int nul = rest.IndexOf((byte)0);
            int length = nul < 0 ? rest.Length : nul;
            _position += nul < 0 ? length : length + 1;
            return Encoding.UTF8.GetString(rest[..length]);
        }
    }
}
