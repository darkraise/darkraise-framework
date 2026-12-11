using System.Buffers.Binary;
using System.Text;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Metadata.Containers;

// A metadata item the rewrite adds: its type, its content type for a mime item, and its data.
internal sealed record HeifNewItem(string Type, string? ContentType, byte[] Data);

// What a HEIF rewrite does to the items: the ids removed, the ids whose data is replaced (their infe kept), the items
// added with a cdsc reference to the primary item, and the primary item's ICC profile.
internal sealed record HeifItemChanges(
    IReadOnlySet<uint> Removed,
    IReadOnlyDictionary<uint, byte[]> Replaced,
    IReadOnlyList<HeifNewItem> Added,
    BlockChange<byte[]> Icc
);

// The HEIF and AVIF rewrite (spec §4): the meta box rebuilt (iinf, iloc, iref, iprp), the replaced and added items'
// data in a new mdat at the end. Construction-method-0 offsets and stco/co64 entries past the old meta move by its size
// change, zero-length extents and a size-0 last box become explicit, and the old extents of replaced or removed items
// are zeroed unless a remaining item still references them. Plan validates everything before Write's first byte.
internal sealed class HeifMetaWriter
{
    private const int TableChunk = 8_192;
    private static readonly string[] TransformativeProperties = ["clap", "irot", "imir"];

    private readonly IByteSource _source;
    private readonly long _metaStart;
    private readonly long _metaEnd;
    private readonly byte[] _metaHead;
    private readonly List<Piece> _metaPieces;
    private readonly List<Event> _events;
    private readonly long _delta;
    private readonly IReadOnlyList<byte[]> _newData;

    private HeifMetaWriter(
        IByteSource source,
        IsoBox meta,
        byte[] metaHead,
        List<Piece> metaPieces,
        List<Event> events,
        long delta,
        IReadOnlyList<byte[]> newData
    )
    {
        _source = source;
        _metaStart = meta.Offset;
        _metaEnd = meta.Offset + meta.Size;
        _metaHead = metaHead;
        _metaPieces = metaPieces;
        _events = events;
        _delta = delta;
        _newData = newData;
    }

    public static HeifMetaWriter Plan(
        IsoBmffReader reader,
        HeifScan scan,
        HeifItemChanges changes,
        CancellationToken cancellationToken
    ) => new Planner(reader, scan, changes, cancellationToken).Run();

    public void Write(Stream output, CancellationToken cancellationToken)
    {
        CopySource(0, _metaStart, output, cancellationToken);
        output.Write(_metaHead);
        foreach (var piece in _metaPieces)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (piece.Bytes is { } bytes)
            {
                output.Write(bytes);
            }
            else if (piece.ZeroAware)
            {
                CopySource(piece.Offset, piece.Offset + piece.Length, output, cancellationToken);
            }
            else
            {
                RewriteCopy.Copy(_source, piece.Offset, piece.Length, output, cancellationToken);
            }
        }

        CopySource(_metaEnd, _source.Length, output, cancellationToken);
        long total = _newData.Sum(d => (long)d.Length);
        if (total > 0)
        {
            Span<byte> header = stackalloc byte[8];
            BinaryPrimitives.WriteUInt32BigEndian(header, (uint)(total + 8));
            "mdat"u8.CopyTo(header[4..]);
            output.Write(header);
            foreach (byte[] data in _newData)
            {
                output.Write(data);
            }
        }
    }

    // Copies source[start, end) with the zeroed ranges, the shifted chunk-offset tables and the size patch applied.
    private void CopySource(long start, long end, Stream output, CancellationToken cancellationToken)
    {
        long at = start;
        foreach (var e in _events)
        {
            if (e.End <= at || e.Start >= end)
            {
                continue;
            }

            if (e.Start > at)
            {
                RewriteCopy.Copy(_source, at, e.Start - at, output, cancellationToken);
                at = e.Start;
            }

            long stop = Math.Min(e.End, end);
            switch (e.Kind)
            {
                case EventKind.Zero:
                    WriteZeros(output, stop - at);
                    break;
                case EventKind.Table:
                    ShiftTable(e, output, cancellationToken);
                    break;
                default:
                    output.Write(e.Patch);
                    break;
            }

            at = stop;
        }

        if (end > at)
        {
            RewriteCopy.Copy(_source, at, end - at, output, cancellationToken);
        }
    }

    private static void WriteZeros(Stream output, long count)
    {
        Span<byte> zeros = stackalloc byte[4_096];
        zeros.Clear();
        while (count > 0)
        {
            int n = (int)Math.Min(count, zeros.Length);
            output.Write(zeros[..n]);
            count -= n;
        }
    }

    // stco/co64 entries pointing past the old meta move with it, in chunks so a long table is never held whole.
    private void ShiftTable(Event table, Stream output, CancellationToken cancellationToken)
    {
        long remaining = (table.End - table.Start) / table.Width;
        long at = table.Start;
        byte[] buffer = new byte[(int)Math.Min(remaining, TableChunk) * table.Width];
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = (int)Math.Min(remaining, TableChunk);
            var chunk = buffer.AsSpan(0, count * table.Width);
            if (_source.ReadAt(at, chunk) != chunk.Length)
            {
                throw new MalformedFileException($"The source ends inside the chunk-offset table at {at}.");
            }

            for (int i = 0; i < count; i++)
            {
                var entry = chunk.Slice(i * table.Width, table.Width);
                if (table.Width == 4)
                {
                    uint value = BinaryPrimitives.ReadUInt32BigEndian(entry);
                    if (value >= _metaEnd)
                    {
                        BinaryPrimitives.WriteUInt32BigEndian(entry, (uint)(value + _delta));
                    }
                }
                else
                {
                    ulong value = BinaryPrimitives.ReadUInt64BigEndian(entry);
                    if (value >= (ulong)_metaEnd)
                    {
                        BinaryPrimitives.WriteUInt64BigEndian(entry, (ulong)((long)value + _delta));
                    }
                }
            }

            output.Write(chunk);
            at += chunk.Length;
            remaining -= count;
        }
    }

    private enum EventKind
    {
        Zero,
        Table,
        Patch,
    }

    // A source range the copy changes: zeroed, a chunk-offset table of Width-byte entries, or replaced by Patch.
    private sealed record Event(EventKind Kind, long Start, long End, int Width = 0, byte[]? Patch = null)
    {
        public byte[] Patch { get; } = Patch ?? [];
    }

    // A child of the new meta: built bytes, or a source box copied (through the zeroed ranges when ZeroAware).
    private sealed record Piece(byte[]? Bytes, long Offset = 0, long Length = 0, bool ZeroAware = false);

    private sealed class IlocEntry
    {
        public uint Id { get; init; }

        public int Method { get; set; }

        public ushort DataReference { get; set; }

        public ulong Base { get; set; }

        public List<IlocExtent> Extents { get; set; } = [];

        // Where the replaced or added item's data starts in the new mdat's payload, else -1.
        public long NewData { get; init; } = -1;

        public long NewLength { get; init; }
    }

    private sealed record IlocExtent(ulong Index, ulong Offset, ulong Length);

    private sealed record Reference(uint Type, uint From, List<uint> To);

    private sealed class Planner(
        IsoBmffReader reader,
        HeifScan scan,
        HeifItemChanges changes,
        CancellationToken cancellationToken
    )
    {
        private readonly IByteSource _source = reader.Source;
        private readonly IsoBox _meta = scan.Meta;
        private long MetaEnd => _meta.Offset + _meta.Size;

        public HeifMetaWriter Run()
        {
            var tables = new List<Event>();
            foreach (var box in scan.TopLevel)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (box.TypeName == "moof")
                {
                    throw new UnsupportedFormatException(
                        $"The file is fragmented (box 'moof' at {box.Offset}), so its metadata is not rewritten."
                    );
                }

                if (box.TypeName is "moov" || (box.TypeName == "meta" && box.Offset != _meta.Offset))
                {
                    Movie(box, 0, tables);
                }
            }

            var children = reader.Children(_meta, skipPayloadBytes: 4);
            var iloc = children.FirstOrDefault(b => b.TypeName == "iloc");
            var iinf = children.FirstOrDefault(b => b.TypeName == "iinf");
            var iref = children.FirstOrDefault(b => b.TypeName == "iref");
            var iprp = children.FirstOrDefault(b => b.TypeName == "iprp");
            var idat = children.FirstOrDefault(b => b.TypeName == "idat");
            bool hasIloc = iloc.Type != 0,
                hasIinf = iinf.Type != 0,
                hasIref = iref.Type != 0,
                hasIprp = iprp.Type != 0,
                hasIdat = idat.Type != 0;

            var (version, sizes, entries) = hasIloc ? ReadLocations(iloc) : (0, new int[] { 4, 4, 0, 0 }, new List<IlocEntry>());
            var infos = hasIinf ? ReadInfos(iinf) : (Version: 0, Entries: new List<(uint Id, IsoBox Box)>());
            var references = hasIref ? ReadReferences(iref) : (Version: 0, Entries: new List<Reference>());

            uint primary = scan.Model.PrimaryItemId;
            bool adds = changes.Added.Count > 0 || changes.Icc.Action == BlockAction.Replace;
            if (adds && scan.Model.Find(primary) is null)
            {
                throw new MalformedFileException(
                    $"The meta box at {_meta.Offset} names no primary item, so metadata items cannot describe it."
                );
            }

            // The freed ranges: every source extent of a replaced or removed item.
            var touched = new HashSet<uint>(changes.Removed);
            touched.UnionWith(changes.Replaced.Keys);
            var freed = new List<(long Start, long End)>();
            foreach (var entry in entries.Where(e => touched.Contains(e.Id)))
            {
                freed.AddRange(Ranges(entry, idat, hasIdat));
            }

            // Kept entries, replaced entries pointing at the new mdat, then added entries.
            uint next = NextId(entries, infos.Entries, references.Entries, primary);
            long payload = 0;
            var newData = new List<byte[]>();
            var kept = new List<IlocEntry>();
            foreach (var entry in entries)
            {
                if (changes.Removed.Contains(entry.Id))
                {
                    continue;
                }

                if (changes.Replaced.TryGetValue(entry.Id, out byte[]? data))
                {
                    kept.Add(
                        new IlocEntry
                        {
                            Id = entry.Id,
                            NewData = payload,
                            NewLength = data.Length,
                        }
                    );
                    newData.Add(data);
                    payload += data.Length;
                    continue;
                }

                kept.Add(entry);
            }

            foreach (var id in changes.Replaced.Keys.Where(id => entries.All(e => e.Id != id)))
            {
                byte[] data = changes.Replaced[id];
                kept.Add(
                    new IlocEntry
                    {
                        Id = id,
                        NewData = payload,
                        NewLength = data.Length,
                    }
                );
                newData.Add(data);
                payload += data.Length;
            }

            var newInfos = new List<byte[]>();
            var newReferences = new List<Reference>();
            foreach (var item in changes.Added)
            {
                uint id = next++;
                kept.Add(
                    new IlocEntry
                    {
                        Id = id,
                        NewData = payload,
                        NewLength = item.Data.Length,
                    }
                );
                newData.Add(item.Data);
                payload += item.Data.Length;
                newInfos.Add(Info(id, item.Type, item.ContentType));
                newReferences.Add(new Reference(FourCc("cdsc"), id, [primary]));
            }

            // Every kept method-0 extent: refused when it points into the old meta, which is rebuilt.
            var referenced = new List<(long Start, long End)>();
            foreach (var entry in kept.Where(e => e.NewData < 0))
            {
                foreach (var range in Ranges(entry, idat, hasIdat))
                {
                    if (entry.Method == 0 && range.Start < MetaEnd && range.End > _meta.Offset)
                    {
                        throw new UnsupportedFormatException(
                            $"Item {entry.Id} is stored at {range.Start}, inside the meta box the rewrite rebuilds."
                        );
                    }

                    referenced.Add(range);
                }
            }

            // The rebuilt children whose size does not depend on the shift.
            var infoBox = Infos(infos.Version, infos.Entries.Where(e => !changes.Removed.Contains(e.Id)), newInfos);
            var referenceBox = References(references.Version, references.Entries, newReferences, changes.Removed);
            byte[]? propertyBox =
                hasIprp ? Properties(iprp, changes, primary)
                : changes.Icc.Action == BlockAction.Replace ? NewProperties(changes.Icc.Value!, primary)
                : null;

            // The new meta's children in the old order, new ones after them; null marks the iloc box.
            var pieces = new List<Piece?>();
            void Built(byte[]? bytes)
            {
                if (bytes is not null)
                {
                    pieces.Add(new Piece(bytes));
                }
            }

            foreach (var child in children)
            {
                switch (child.TypeName)
                {
                    case "iloc":
                        pieces.Add(null);
                        break;
                    case "iinf":
                        Built(infoBox);
                        if (!hasIref)
                        {
                            Built(referenceBox);
                        }

                        break;
                    case "iref":
                        Built(referenceBox);
                        break;
                    case "iprp":
                        Built(propertyBox);
                        break;
                    default:
                        pieces.Add(new Piece(null, child.Offset, child.Size, child.TypeName == "idat"));
                        break;
                }
            }

            bool writesIloc = hasIloc || kept.Count > 0;
            if (!hasIloc && writesIloc)
            {
                pieces.Add(null);
            }

            if (!hasIinf && newInfos.Count > 0)
            {
                Built(infoBox);
                if (!hasIref)
                {
                    Built(referenceBox);
                }
            }

            if (!hasIprp)
            {
                Built(propertyBox);
            }

            long fixedSize = pieces.Sum(p => p is null ? 0 : p.Bytes?.Length ?? p.Length);

            // The iloc box's size depends only on its field sizes, which may need to widen once the shifted values are
            // known: repeat until every value fits.
            int ilocVersion = kept.Any(e => e.Id > ushort.MaxValue) ? 2 : version;
            int[] widths = (int[])sizes.Clone();
            if (ilocVersion == 0)
            {
                widths[3] = 0;
            }

            long length = _source.Length;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long ilocSize = writesIloc ? IlocSize(ilocVersion, widths, kept) : 0;
                long metaPayload = 4 + fixedSize + ilocSize;
                long metaSize = metaPayload + (metaPayload + 8 <= uint.MaxValue ? 8 : 16);
                long delta = metaSize - _meta.Size;
                long mdatPayload = length + delta + 8;
                var values = Values(kept, delta, mdatPayload, length);
                int[] needed = Needed(widths, values);
                if (!needed.SequenceEqual(widths))
                {
                    widths = needed;
                    continue;
                }

                byte[]? ilocBox = writesIloc ? Locations(ilocVersion, widths, values) : null;
                var events = Events(tables, delta, freed, referenced, length);
                byte[] head = MetaHead(metaSize);
                var metaPieces = pieces.Select(p => p ?? new Piece(ilocBox)).ToList();
                return new HeifMetaWriter(_source, _meta, head, metaPieces, events, delta, newData);
            }
        }

        // Walks moov (or another meta) for stco/co64 tables, refusing the absolute offsets the rewrite does not shift.
        private void Movie(IsoBox box, int depth, List<Event> tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (depth > reader.Limits.MaxNestingDepth)
            {
                throw new ImageLimitExceededException(
                    $"Box '{box.TypeName}' at {box.Offset} is nested past the MaxNestingDepth cap of {reader.Limits.MaxNestingDepth}."
                );
            }

            switch (box.TypeName)
            {
                case "saio":
                case "iloc":
                    throw new UnsupportedFormatException(
                        $"Box '{box.TypeName}' at {box.Offset} holds absolute offsets the rewrite does not shift, so the metadata is not rewritten."
                    );
                case "stco":
                case "co64":
                    tables.Add(Table(box));
                    return;
                case "moov" or "trak" or "mdia" or "minf" or "stbl" or "udta" or "edts" or "mvex" or "dinf":
                    foreach (var child in reader.Children(box))
                    {
                        Movie(child, depth + 1, tables);
                    }

                    return;
                case "meta":
                    foreach (var child in reader.Children(box, skipPayloadBytes: 4))
                    {
                        Movie(child, depth + 1, tables);
                    }

                    return;
            }
        }

        private Event Table(IsoBox box)
        {
            int width = box.TypeName == "stco" ? 4 : 8;
            Span<byte> head = stackalloc byte[8];
            if (box.PayloadSize < 8 || _source.ReadAt(box.PayloadOffset, head) != 8)
            {
                throw new MalformedFileException($"Box '{box.TypeName}' at {box.Offset} is shorter than its 8-byte header.");
            }

            long count = BinaryPrimitives.ReadUInt32BigEndian(head[4..]);
            if (count * width > box.PayloadSize - 8)
            {
                throw new MalformedFileException(
                    $"Box '{box.TypeName}' at {box.Offset} declares {count} entries, more than its {box.PayloadSize} payload bytes hold."
                );
            }

            long start = box.PayloadOffset + 8;
            return new Event(EventKind.Table, start, start + (count * width), width);
        }

        // Every source range an entry stores: construction method 0 is absolute, method 1 inside idat's payload; a
        // zero length runs to the end of the file or of idat. Ranges are clipped to their region.
        private IEnumerable<(long Start, long End)> Ranges(IlocEntry entry, IsoBox idat, bool hasIdat)
        {
            if (entry.Method == 1 && !hasIdat)
            {
                yield break;
            }

            long regionStart = entry.Method == 1 ? idat.PayloadOffset : 0;
            long regionEnd = entry.Method == 1 ? idat.Offset + idat.Size : _source.Length;
            foreach (var extent in entry.Extents)
            {
                ulong start = (ulong)regionStart + entry.Base + extent.Offset;
                if (start < entry.Base || start >= (ulong)regionEnd)
                {
                    continue;
                }

                ulong end =
                    extent.Length == 0 || extent.Length > (ulong)regionEnd - start ? (ulong)regionEnd : start + extent.Length;
                yield return ((long)start, (long)end);
            }
        }

        private static uint NextId(
            List<IlocEntry> entries,
            List<(uint Id, IsoBox Box)> infos,
            List<Reference> references,
            uint primary
        )
        {
            uint max = primary;
            foreach (var entry in entries)
            {
                max = Math.Max(max, entry.Id);
            }

            foreach (var (id, _) in infos)
            {
                max = Math.Max(max, id);
            }

            foreach (var reference in references)
            {
                max = Math.Max(max, reference.From);
                foreach (uint to in reference.To)
                {
                    max = Math.Max(max, to);
                }
            }

            return max < uint.MaxValue
                ? max + 1
                : throw new UnsupportedFormatException("The file uses every item id, so no metadata item can be added.");
        }

        // The written values of each entry: (method, data reference, base, extents as (index, offset, length)).
        private List<(IlocEntry Entry, ulong Base, List<IlocExtent> Extents)> Values(
            List<IlocEntry> entries,
            long delta,
            long mdatPayload,
            long length
        )
        {
            var values = new List<(IlocEntry, ulong, List<IlocExtent>)>(entries.Count);
            ulong end = (ulong)MetaEnd;
            foreach (var entry in entries)
            {
                if (entry.NewData >= 0)
                {
                    values.Add((entry, 0, [new IlocExtent(0, (ulong)(mdatPayload + entry.NewData), (ulong)entry.NewLength)]));
                    continue;
                }

                if (entry.Method != 0)
                {
                    values.Add((entry, entry.Base, entry.Extents));
                    continue;
                }

                bool baseShifts = entry.Base >= end;
                ulong newBase = baseShifts ? Shift(entry.Base, delta, entry.Id) : entry.Base;
                var extents = new List<IlocExtent>(entry.Extents.Count);
                foreach (var extent in entry.Extents)
                {
                    ulong start = entry.Base + extent.Offset;
                    if (start < entry.Base || start > (ulong)length)
                    {
                        throw new MalformedFileException($"Item {entry.Id}'s extent starts past the end of the file.");
                    }

                    ulong explicitLength = extent.Length != 0 ? extent.Length : (ulong)length - start;
                    ulong offset = !baseShifts && start >= end ? Shift(extent.Offset, delta, entry.Id) : extent.Offset;
                    extents.Add(new IlocExtent(extent.Index, offset, explicitLength));
                }

                values.Add((entry, newBase, extents));
            }

            return values;
        }

        private static ulong Shift(ulong value, long delta, uint id)
        {
            long shifted = (long)value + delta;
            return value <= long.MaxValue && shifted >= 0
                ? (ulong)shifted
                : throw new UnsupportedFormatException($"Item {id}'s offset {value} cannot move by {delta} bytes.");
        }

        // The iloc field sizes (offset, length, base, index) the values need, never narrower than the current ones.
        private static int[] Needed(int[] widths, List<(IlocEntry Entry, ulong Base, List<IlocExtent> Extents)> values)
        {
            int[] needed = (int[])widths.Clone();
            foreach (var (_, baseOffset, extents) in values)
            {
                needed[2] = Math.Max(needed[2], Width(baseOffset));
                foreach (var extent in extents)
                {
                    needed[0] = Math.Max(needed[0], Width(extent.Offset));
                    needed[1] = Math.Max(needed[1], Width(extent.Length));
                }
            }

            return needed;
        }

        private static int Width(ulong value) =>
            value == 0 ? 0
            : value <= uint.MaxValue ? 4
            : 8;

        private static long IlocSize(int version, int[] widths, List<IlocEntry> entries)
        {
            long idBytes = version == 2 ? 4 : 2;
            long extentBytes = (version == 0 ? 0 : widths[3]) + widths[0] + widths[1];
            long size = 12 + 2 + (version == 2 ? 4 : 2);
            foreach (var entry in entries)
            {
                int extents = entry.NewData >= 0 ? 1 : entry.Extents.Count;
                size += idBytes + (version == 0 ? 0 : 2) + 2 + widths[2] + 2 + (extents * extentBytes);
            }

            return size;
        }

        private static byte[] Locations(
            int version,
            int[] widths,
            List<(IlocEntry Entry, ulong Base, List<IlocExtent> Extents)> values
        )
        {
            using var box = new BoxWriter("iloc", (byte)version, 0);
            box.U8((byte)((widths[0] << 4) | widths[1]));
            box.U8((byte)((widths[2] << 4) | (version == 0 ? 0 : widths[3])));
            if (version == 2)
            {
                box.U32((uint)values.Count);
            }
            else
            {
                box.U16((ushort)values.Count);
            }

            foreach (var (entry, baseOffset, extents) in values)
            {
                if (version == 2)
                {
                    box.U32(entry.Id);
                }
                else
                {
                    box.U16((ushort)entry.Id);
                }

                if (version != 0)
                {
                    box.U16((ushort)(entry.NewData >= 0 ? 0 : entry.Method));
                }

                box.U16(entry.NewData >= 0 ? (ushort)0 : entry.DataReference);
                box.Sized(widths[2], baseOffset);
                box.U16((ushort)extents.Count);
                foreach (var extent in extents)
                {
                    if (version != 0)
                    {
                        box.Sized(widths[3], extent.Index);
                    }

                    box.Sized(widths[0], extent.Offset);
                    box.Sized(widths[1], extent.Length);
                }
            }

            return box.ToArray();
        }

        // Zeroed ranges are the freed ranges no remaining extent, table or patched header still uses.
        private List<Event> Events(
            List<Event> tables,
            long delta,
            List<(long Start, long End)> freed,
            List<(long Start, long End)> referenced,
            long length
        )
        {
            var events = new List<Event>();
            foreach (var table in tables)
            {
                CheckTable(table, delta);
                events.Add(table);
                referenced.Add((table.Start, table.End));
            }

            var last = scan.TopLevel.Count > 0 ? scan.TopLevel[^1] : default;
            if (last.Type != 0 && last.Offset != _meta.Offset && last.HeaderSize == 8 && StoredSize(last) == 0)
            {
                if (last.Size > uint.MaxValue)
                {
                    throw new UnsupportedFormatException(
                        $"The last box '{last.TypeName}' at {last.Offset} runs to the end of the file and is too large for an explicit 32-bit size."
                    );
                }

                byte[] patch = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(patch, (uint)last.Size);
                events.Add(new Event(EventKind.Patch, last.Offset, last.Offset + 4, Patch: patch));
                referenced.Add((last.Offset, last.Offset + 4));
            }

            foreach (var (start, end) in Subtract(Merge(freed), Merge(referenced)))
            {
                if (start < length)
                {
                    events.Add(new Event(EventKind.Zero, start, Math.Min(end, length)));
                }
            }

            events.Sort((a, b) => a.Start.CompareTo(b.Start));
            return events;
        }

        private long StoredSize(IsoBox box)
        {
            Span<byte> size = stackalloc byte[4];
            return _source.ReadAt(box.Offset, size) == 4 ? BinaryPrimitives.ReadUInt32BigEndian(size) : -1;
        }

        // An entry inside the old meta box points at bytes the rewrite rearranges, and an stco entry that would pass
        // 4 GiB cannot be stored: both are refused before the first byte is written.
        private void CheckTable(Event table, long delta)
        {
            int width = table.Width;
            string name = width == 4 ? "stco" : "co64";
            byte[] buffer = new byte[(int)Math.Min((table.End - table.Start) / width, TableChunk) * width];
            for (long at = table.Start; at < table.End; )
            {
                cancellationToken.ThrowIfCancellationRequested();
                var chunk = buffer.AsSpan(0, (int)Math.Min(buffer.Length, table.End - at));
                if (_source.ReadAt(at, chunk) != chunk.Length)
                {
                    throw new MalformedFileException($"The source ends inside the chunk-offset table at {at}.");
                }

                for (int i = 0; i < chunk.Length; i += width)
                {
                    ulong value =
                        width == 4
                            ? BinaryPrimitives.ReadUInt32BigEndian(chunk[i..])
                            : BinaryPrimitives.ReadUInt64BigEndian(chunk[i..]);
                    if (value >= (ulong)_meta.Offset && value < (ulong)MetaEnd)
                    {
                        throw new UnsupportedFormatException(
                            $"The {name} entry {value} at {at + i} points into the meta box at {_meta.Offset}, whose bytes the rewrite moves."
                        );
                    }

                    if (width == 4 && delta > 0 && value >= (ulong)MetaEnd && value + (ulong)delta > uint.MaxValue)
                    {
                        throw new UnsupportedFormatException(
                            $"The stco entry {value} at {at + i} would pass 4 GiB after the meta box grows by {delta} bytes."
                        );
                    }
                }

                at += chunk.Length;
            }
        }

        private static List<(long Start, long End)> Merge(List<(long Start, long End)> ranges)
        {
            var sorted = ranges.Where(r => r.End > r.Start).OrderBy(r => r.Start).ToList();
            var merged = new List<(long Start, long End)>();
            foreach (var range in sorted)
            {
                if (merged.Count > 0 && range.Start <= merged[^1].End)
                {
                    merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, range.End));
                }
                else
                {
                    merged.Add(range);
                }
            }

            return merged;
        }

        private static List<(long Start, long End)> Subtract(List<(long Start, long End)> from, List<(long Start, long End)> keep)
        {
            var result = new List<(long Start, long End)>();
            foreach (var (start, end) in from)
            {
                long at = start;
                foreach (var (keepStart, keepEnd) in keep)
                {
                    if (keepEnd <= at || keepStart >= end)
                    {
                        continue;
                    }

                    if (keepStart > at)
                    {
                        result.Add((at, keepStart));
                    }

                    at = Math.Max(at, keepEnd);
                }

                if (at < end)
                {
                    result.Add((at, end));
                }
            }

            return result;
        }

        private byte[] MetaHead(long metaSize)
        {
            byte[] versionAndFlags = RewriteCopy.Read(_source, _meta.PayloadOffset, 4, cancellationToken);
            bool large = metaSize > uint.MaxValue;
            byte[] head = new byte[large ? 20 : 12];
            BinaryPrimitives.WriteUInt32BigEndian(head, large ? 1 : (uint)metaSize);
            "meta"u8.CopyTo(head.AsSpan(4));
            if (large)
            {
                BinaryPrimitives.WriteUInt64BigEndian(head.AsSpan(8), (ulong)metaSize);
            }

            versionAndFlags.CopyTo(head, large ? 16 : 8);
            return head;
        }

        private (int Version, int[] Sizes, List<IlocEntry> Entries) ReadLocations(IsoBox iloc)
        {
            var c = new Cursor(reader.ReadPayload(iloc), iloc);
            int version = c.U8();
            c.Skip(3);
            if (version > 2)
            {
                throw new UnsupportedFormatException($"Box 'iloc' at {iloc.Offset} has version {version}.");
            }

            byte sizes = c.U8(),
                more = c.U8();
            int[] widths = [sizes >> 4, sizes & 0xF, more >> 4, version == 0 ? 0 : more & 0xF];
            long count = version < 2 ? c.U16() : c.U32();
            var entries = new List<IlocEntry>();
            for (long i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = new IlocEntry { Id = version < 2 ? c.U16() : c.U32() };
                entry.Method = version == 0 ? 0 : c.U16() & 0xF;
                entry.DataReference = c.U16();
                entry.Base = c.Sized(widths[2]);
                int extents = c.U16();
                for (int e = 0; e < extents; e++)
                {
                    ulong index = c.Sized(widths[3]);
                    ulong offset = c.Sized(widths[0]);
                    entry.Extents.Add(new IlocExtent(index, offset, c.Sized(widths[1])));
                }

                entries.Add(entry);
            }

            return (version, widths, entries);
        }

        private (int Version, List<(uint Id, IsoBox Box)> Entries) ReadInfos(IsoBox iinf)
        {
            int version = reader.ReadFullBoxHeader(iinf).Version;
            var entries = new List<(uint, IsoBox)>();
            foreach (var infe in reader.Children(iinf, version == 0 ? 6 : 8).Where(b => b.TypeName == "infe"))
            {
                var c = new Cursor(
                    RewriteCopy.Read(_source, infe.PayloadOffset, Math.Min(infe.PayloadSize, 8), cancellationToken),
                    infe
                );
                int v = c.U8();
                c.Skip(3);
                entries.Add((v == 2 ? c.U16() : c.U32(), infe));
            }

            return (version, entries);
        }

        private (int Version, List<Reference> Entries) ReadReferences(IsoBox iref)
        {
            int version = reader.ReadFullBoxHeader(iref).Version;
            var entries = new List<Reference>();
            foreach (var child in reader.Children(iref, skipPayloadBytes: 4))
            {
                var c = new Cursor(reader.ReadPayload(child), child);
                uint from = version == 0 ? c.U16() : c.U32();
                int count = c.U16();
                var to = new List<uint>(count);
                for (int i = 0; i < count; i++)
                {
                    to.Add(version == 0 ? c.U16() : c.U32());
                }

                entries.Add(new Reference(child.Type, from, to));
            }

            return (version, entries);
        }

        private byte[] Infos(int version, IEnumerable<(uint Id, IsoBox Box)> kept, List<byte[]> added)
        {
            var boxes = kept.Select(e => RewriteCopy.Read(_source, e.Box.Offset, e.Box.Size, cancellationToken)).ToList();
            boxes.AddRange(added);
            int written = boxes.Count > ushort.MaxValue ? 1 : version;
            using var box = new BoxWriter("iinf", (byte)written, 0);
            if (written == 0)
            {
                box.U16((ushort)boxes.Count);
            }
            else
            {
                box.U32((uint)boxes.Count);
            }

            foreach (byte[] infe in boxes)
            {
                box.Bytes(infe);
            }

            return box.ToArray();
        }

        // infe version 2 (3 past 16-bit ids), hidden like libheif's metadata items, with an empty name.
        private static byte[] Info(uint id, string type, string? contentType)
        {
            bool wide = id > ushort.MaxValue;
            using var box = new BoxWriter("infe", (byte)(wide ? 3 : 2), 1);
            if (wide)
            {
                box.U32(id);
            }
            else
            {
                box.U16((ushort)id);
            }

            box.U16(0);
            box.Bytes(Encoding.ASCII.GetBytes(type));
            box.U8(0);
            if (contentType is not null)
            {
                box.Bytes(Encoding.ASCII.GetBytes(contentType));
                box.U8(0);
            }

            return box.ToArray();
        }

        // References from or to removed items are dropped; null when none remains.
        private static byte[]? References(int version, List<Reference> kept, List<Reference> added, IReadOnlySet<uint> removed)
        {
            var references = new List<Reference>();
            foreach (var reference in kept.Where(r => !removed.Contains(r.From)))
            {
                var to = reference.To.Where(id => !removed.Contains(id)).ToList();
                if (to.Count > 0)
                {
                    references.Add(reference with { To = to });
                }
            }

            references.AddRange(added);
            if (references.Count == 0)
            {
                return null;
            }

            bool wide = version == 1 || references.Any(r => r.From > ushort.MaxValue || r.To.Any(id => id > ushort.MaxValue));
            using var box = new BoxWriter("iref", (byte)(wide ? 1 : 0), 0);
            foreach (var reference in references)
            {
                using var child = new BoxWriter(reference.Type);
                child.Id(reference.From, wide);
                child.U16((ushort)reference.To.Count);
                foreach (uint id in reference.To)
                {
                    child.Id(id, wide);
                }

                box.Bytes(child.ToArray());
            }

            return box.ToArray();
        }

        // iprp: copied whole unless the ICC changes or a removed item had associations; then ipco keeps its boxes (the
        // replaced profile dropped when nothing else uses it, a new colr prof appended) and one ipma holds every
        // association, the primary's profile placed where the old one was, else before its first transformative one.
        private byte[] Properties(IsoBox iprp, HeifItemChanges changes, uint primary)
        {
            var children = reader.Children(iprp);
            var ipco = children.FirstOrDefault(b => b.TypeName == "ipco");
            List<IsoBox> properties = ipco.Type == 0 ? [] : [.. reader.Children(ipco)];
            var associations = new List<(uint Id, List<(int Index, bool Essential)> List)>();
            foreach (var ipma in children.Where(b => b.TypeName == "ipma"))
            {
                ReadAssociations(ipma, associations);
            }

            bool removedHasProperties = associations.Any(a => changes.Removed.Contains(a.Id) && a.List.Count > 0);
            if (changes.Icc.Action == BlockAction.Keep && !removedHasProperties)
            {
                return RewriteCopy.Read(_source, iprp.Offset, iprp.Size, cancellationToken);
            }

            associations.RemoveAll(a => changes.Removed.Contains(a.Id));
            var iccIndices =
                scan.Model.Find(primary)?.Properties.Where(p => p.Property is HeifColrIcc).Select(p => p.Index).ToHashSet() ?? [];
            var newBoxes = properties.Select(p => (byte[]?)null).ToList();
            if (changes.Icc.Action != BlockAction.Keep)
            {
                int at = associations.FindIndex(a => a.Id == primary);
                if (at < 0 && changes.Icc.Action == BlockAction.Replace)
                {
                    associations.Add((primary, []));
                    at = associations.Count - 1;
                }

                var list = at < 0 ? [] : associations[at].List;
                int position = list.FindIndex(a => iccIndices.Contains(a.Index));
                list.RemoveAll(a => iccIndices.Contains(a.Index));
                if (changes.Icc.Action == BlockAction.Replace)
                {
                    newBoxes.Add(ColrBox(changes.Icc.Value!));
                    if (position < 0)
                    {
                        position = list.FindIndex(a =>
                            a.Index <= properties.Count && TransformativeProperties.Contains(properties[a.Index - 1].TypeName)
                        );
                        position = position < 0 ? list.Count : position;
                    }

                    list.Insert(position, (newBoxes.Count, false));
                }
            }

            // Drop each old profile no association uses any more, renumbering the properties after it.
            var used = associations.SelectMany(a => a.List).Select(a => a.Index).ToHashSet();
            var map = new int[newBoxes.Count + 1];
            int kept = 0;
            for (int index = 1; index <= newBoxes.Count; index++)
            {
                map[index] = iccIndices.Contains(index) && !used.Contains(index) ? 0 : ++kept;
            }

            using var ipcoBox = new BoxWriter("ipco");
            for (int index = 1; index <= newBoxes.Count; index++)
            {
                if (map[index] == 0)
                {
                    continue;
                }

                ipcoBox.Bytes(
                    newBoxes[index - 1]
                        ?? RewriteCopy.Read(_source, properties[index - 1].Offset, properties[index - 1].Size, cancellationToken)
                );
            }

            byte[] ipmaBox = Associations(
                associations.Select(a => (a.Id, a.List.Select(x => (map[x.Index], x.Essential)).ToList())).ToList()
            );
            using var box = new BoxWriter("iprp");
            bool wroteIpco = false,
                wroteIpma = false;
            foreach (var child in children)
            {
                if (child.TypeName == "ipco" && !wroteIpco)
                {
                    box.Bytes(ipcoBox.ToArray());
                    wroteIpco = true;
                }
                else if (child.TypeName == "ipma")
                {
                    if (!wroteIpma)
                    {
                        if (!wroteIpco)
                        {
                            box.Bytes(ipcoBox.ToArray());
                            wroteIpco = true;
                        }

                        box.Bytes(ipmaBox);
                        wroteIpma = true;
                    }
                }
                else if (child.TypeName != "ipco")
                {
                    box.Bytes(RewriteCopy.Read(_source, child.Offset, child.Size, cancellationToken));
                }
            }

            if (!wroteIpco)
            {
                box.Bytes(ipcoBox.ToArray());
            }

            if (!wroteIpma)
            {
                box.Bytes(ipmaBox);
            }

            return box.ToArray();
        }

        private static byte[] NewProperties(byte[] profile, uint primary)
        {
            using var ipco = new BoxWriter("ipco");
            ipco.Bytes(ColrBox(profile));
            using var box = new BoxWriter("iprp");
            box.Bytes(ipco.ToArray());
            box.Bytes(Associations([(primary, [(1, false)])]));
            return box.ToArray();
        }

        private static byte[] ColrBox(byte[] profile)
        {
            using var box = new BoxWriter("colr");
            box.Bytes("prof"u8);
            box.Bytes(profile);
            return box.ToArray();
        }

        private void ReadAssociations(IsoBox ipma, List<(uint Id, List<(int Index, bool Essential)> List)> associations)
        {
            var c = new Cursor(reader.ReadPayload(ipma), ipma);
            int version = c.U8();
            c.Skip(2);
            bool wide = (c.U8() & 1) != 0;
            long count = c.U32();
            for (long i = 0; i < count; i++)
            {
                uint id = version == 0 ? c.U16() : c.U32();
                int n = c.U8();
                int at = associations.FindIndex(a => a.Id == id);
                if (at < 0)
                {
                    associations.Add((id, []));
                    at = associations.Count - 1;
                }

                for (int a = 0; a < n; a++)
                {
                    int raw = wide ? c.U16() : c.U8();
                    int essential = wide ? 0x8000 : 0x80;
                    // Index 0 associates no property (ISO/IEC 23008-12 9.3.3), and the reader skips it too.
                    if ((raw & (essential - 1)) != 0)
                    {
                        associations[at].List.Add((raw & (essential - 1), (raw & essential) != 0));
                    }
                }
            }
        }

        private static byte[] Associations(List<(uint Id, List<(int Index, bool Essential)> List)> associations)
        {
            int highest = associations.SelectMany(a => a.List).Select(a => a.Index).DefaultIfEmpty(0).Max();
            if (highest > 0x7FFF)
            {
                throw new UnsupportedFormatException($"Property {highest} is past the 15-bit index an ipma box holds.");
            }

            bool wide = highest > 0x7F;
            bool longIds = associations.Any(a => a.Id > ushort.MaxValue);
            using var box = new BoxWriter("ipma", (byte)(longIds ? 1 : 0), wide ? 1u : 0u);
            box.U32((uint)associations.Count);
            foreach (var (id, list) in associations)
            {
                box.Id(id, longIds);
                box.U8((byte)list.Count);
                foreach (var (index, essential) in list)
                {
                    if (wide)
                    {
                        box.U16((ushort)(index | (essential ? 0x8000 : 0)));
                    }
                    else
                    {
                        box.U8((byte)(index | (essential ? 0x80 : 0)));
                    }
                }
            }

            return box.ToArray();
        }

        private static uint FourCc(string type) => BinaryPrimitives.ReadUInt32BigEndian(Encoding.ASCII.GetBytes(type));
    }

    // Builds one box: its size is written when the bytes are taken.
    private sealed class BoxWriter : IDisposable
    {
        private readonly MemoryStream _stream = new();

        public BoxWriter(string type, byte version, uint flags)
            : this(BinaryPrimitives.ReadUInt32BigEndian(Encoding.ASCII.GetBytes(type)))
        {
            U8(version);
            U8((byte)(flags >> 16));
            U16((ushort)flags);
        }

        public BoxWriter(string type)
            : this(BinaryPrimitives.ReadUInt32BigEndian(Encoding.ASCII.GetBytes(type))) { }

        public BoxWriter(uint type)
        {
            U32(0);
            U32(type);
        }

        public void U8(byte value) => _stream.WriteByte(value);

        public void U16(ushort value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
            _stream.Write(bytes);
        }

        public void U32(uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            _stream.Write(bytes);
        }

        public void Id(uint id, bool wide)
        {
            if (wide)
            {
                U32(id);
            }
            else
            {
                U16((ushort)id);
            }
        }

        public void Sized(int size, ulong value)
        {
            if (size == 4)
            {
                U32((uint)value);
            }
            else if (size == 8)
            {
                Span<byte> bytes = stackalloc byte[8];
                BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
                _stream.Write(bytes);
            }
        }

        public void Bytes(ReadOnlySpan<byte> bytes) => _stream.Write(bytes);

        public byte[] ToArray()
        {
            byte[] box = _stream.ToArray();
            BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
            return box;
        }

        public void Dispose() => _stream.Dispose();
    }

    // Reads a box payload; running past it is a MalformedFileException naming the box.
    private ref struct Cursor(ReadOnlySpan<byte> data, IsoBox box)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int _position;

        private ReadOnlySpan<byte> Take(int count)
        {
            if (count > _data.Length - _position)
            {
                throw new MalformedFileException(
                    $"Box '{box.TypeName}' at {box.Offset} declares {_data.Length} payload bytes, {_position + count} needed."
                );
            }

            var taken = _data.Slice(_position, count);
            _position += count;
            return taken;
        }

        public void Skip(int count) => Take(count);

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
    }
}
