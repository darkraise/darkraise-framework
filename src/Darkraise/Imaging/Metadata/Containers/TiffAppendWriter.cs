using System.Buffers.Binary;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Metadata.Containers;

// The append-only rewrite of a TIFF-family file (spec §4). The source is copied; every directory of the EXIF model
// that changed (IFD0, the IFD after it, Exif, GPS, Interop) is written after the source's end with the values it
// cannot keep, and the header's or the unchanged parent's pointer is repointed in the copy. An unchanged entry keeps
// its value where it is, so strips, tiles, maker notes and raw data keep their offsets. Every byte range the rewrite
// unreferences (an old IFD table, the old value of a changed or removed entry, a removed directory and its values) is
// zeros in the copy unless an entry of the output still references it.
internal sealed class TiffAppendWriter
{
    private const int CopyBuffer = 81_920;

    private static readonly TiffHeaderRules Rules = TiffHeaderRules.Tiff with { ExtraMagics = [0x4F52, 0x5352, 0x0055] };

    private static readonly ExifIfdKind[] Kinds =
    [
        ExifIfdKind.Ifd0,
        ExifIfdKind.Ifd1,
        ExifIfdKind.Exif,
        ExifIfdKind.Gps,
        ExifIfdKind.Interop,
    ];

    // The pointer tags whose targets this walk follows inside directories it does not manage.
    private static readonly ushort[] PointerTags = [ExifTags.SubIfds, ExifTags.ExifIfd, ExifTags.GpsIfd, ExifTags.InteropIfd];

    private readonly IByteSource _source;
    private readonly TiffReader _reader;
    private readonly MetadataLimits _limits;
    private readonly List<MetadataWarning> _warnings;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<ExifIfdKind, TiffIfd> _stored = [];
    private readonly List<TiffIfd> _storedSubIfds = [];
    private readonly Dictionary<ExifIfdKind, long> _placed = [];
    private readonly List<(long Start, long End)> _referenced = [];
    private readonly HashSet<long> _followed = [];

    private TiffAppendWriter(
        IByteSource source,
        MetadataLimits limits,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        _source = source;
        _limits = limits;
        _warnings = warnings;
        _cancellationToken = cancellationToken;
        _reader = TiffReader.Open(
            source,
            0,
            new ContainerLimits(
                MaxNestingDepth: limits.MaxNestingDepth,
                MaxChainLength: limits.MaxIfds,
                MaxValueBytes: long.MaxValue,
                MaxTotalBytes: long.MaxValue,
                MaxEntries: limits.MaxEntriesPerIfd
            ),
            Rules,
            cancellationToken
        );
    }

    private bool Big => _reader.IsBigTiff;

    private int FieldSize => Big ? 8 : 4;

    private int EntrySize => Big ? 20 : 12;

    private int CountSize => Big ? 8 : 2;

    // Writes the source with its file EXIF changed from before (the model the scan read) to after. Everything is laid
    // out and checked before the first byte is written.
    public static void Write(
        IByteSource source,
        ExifData before,
        ExifData after,
        Stream output,
        MetadataLimits limits,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        var writer = new TiffAppendWriter(source, limits, warnings, cancellationToken);
        writer.Run(before, after, output);
    }

    private void Run(ExifData before, ExifData after, Stream output)
    {
        ReadStored(before);
        var changed = new HashSet<ExifIfdKind>();
        foreach (var kind in Kinds)
        {
            var directory = Directory(after, kind);
            if (directory is not null && !ReferenceEquals(directory, Directory(before, kind)))
            {
                changed.Add(kind);
            }
        }

        // Pass 1: the new directories' entries, then their places after the source's end.
        var built = new Dictionary<ExifIfdKind, List<Field>>();
        foreach (var kind in Kinds)
        {
            if (changed.Contains(kind))
            {
                built[kind] = Fields(kind, Directory(after, kind)!, Directory(before, kind));
            }
        }

        long end = _source.Length + (_source.Length & 1);
        long cursor = end;
        foreach (var kind in Kinds)
        {
            if (!built.TryGetValue(kind, out var fields))
            {
                continue;
            }

            if (!Big && fields.Count > ushort.MaxValue)
            {
                throw new ImageLimitExceededException(
                    $"The {kind} directory would hold {fields.Count} entries, more than a classic TIFF IFD can."
                );
            }

            _placed[kind] = cursor;
            cursor += CountSize + ((long)fields.Count * EntrySize) + FieldSize;
            for (int i = 0; i < fields.Count; i++)
            {
                if (fields[i].Data is { } data)
                {
                    fields[i] = fields[i] with { DataOffset = cursor };
                    cursor += data.Length + (data.Length & 1);
                }
            }
        }

        if (!Big && cursor > 1L << 32)
        {
            throw new ImageLimitExceededException(
                $"The rewritten classic TIFF would take {cursor} bytes, past the 4 GiB its 32-bit offsets reach; rewrite it as BigTIFF first."
            );
        }

        // Pass 2: the appended bytes, the pointer patches in the copy and the ranges to zero.
        byte[] appended = new byte[cursor - end];
        foreach (var (kind, fields) in built)
        {
            Serialize(kind, fields, appended.AsSpan((int)(_placed[kind] - end)), after);
        }

        var overlays = Patches(changed);
        foreach (var (start, stop) in Zeroed(before, after, changed, built))
        {
            overlays.Add(new Overlay(start, stop - start, null));
        }

        overlays.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        long position = 0;
        foreach (var overlay in overlays)
        {
            RewriteCopy.Copy(_source, position, overlay.Offset - position, output, _cancellationToken);
            if (overlay.Bytes is { } bytes)
            {
                output.Write(bytes);
            }
            else
            {
                WriteZeros(output, overlay.Length);
            }

            position = overlay.Offset + overlay.Length;
        }

        RewriteCopy.Copy(_source, position, _source.Length - position, output, _cancellationToken);
        WriteZeros(output, end - _source.Length);
        output.Write(appended);
    }

    // One entry of a new directory: an inline value field, or Data written at DataOffset; PointsTo names a directory
    // whose place the field holds; Kept is the source range of an unchanged out-of-line value the field still names.
    private readonly record struct Field(
        ushort Tag,
        ushort Type,
        ulong Count,
        byte[] Inline,
        byte[]? Data,
        long DataOffset,
        ExifIfdKind? PointsTo,
        TiffEntry? Kept
    );

    private readonly record struct Overlay(long Offset, long Length, byte[]? Bytes);

    // The source's IFDs behind the model's directories, read through the same pointers the EXIF reader followed.
    private void ReadStored(ExifData before)
    {
        var ifd0 = _reader.ReadIfd(_reader.FirstIfdOffset);
        _stored[ExifIfdKind.Ifd0] = ifd0;
        if (before.ExifIfd is not null && Pointed(ifd0, ExifTags.ExifIfd) is { } exif)
        {
            _stored[ExifIfdKind.Exif] = exif;
            if (before.Interop is not null && Pointed(exif, ExifTags.InteropIfd) is { } interop)
            {
                _stored[ExifIfdKind.Interop] = interop;
            }
        }

        if (before.Gps is not null && Pointed(ifd0, ExifTags.GpsIfd) is { } gps)
        {
            _stored[ExifIfdKind.Gps] = gps;
        }

        if (before.Ifd1 is not null && ifd0.NextOffset != 0)
        {
            _stored[ExifIfdKind.Ifd1] = _reader.ReadIfd(ifd0.NextOffset);
        }

        if (before.SubIfds.Count > 0 && ifd0.Find(ExifTags.SubIfds) is { } subIfds)
        {
            foreach (ulong offset in _reader.ReadUInt64s(subIfds))
            {
                _cancellationToken.ThrowIfCancellationRequested();
                _storedSubIfds.Add(_reader.ReadIfd((long)Math.Min(offset, long.MaxValue)));
            }
        }
    }

    private TiffIfd? Pointed(TiffIfd parent, ushort tag)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        return parent.Find(tag) is { Count: 1, Type: 4 or 13 or 16 or 18, ValueOrOffset: > 0 } pointer
            ? _reader.ReadIfd((long)Math.Min(pointer.ValueOrOffset, long.MaxValue))
            : null;
    }

    private static ExifDirectory? Directory(ExifData exif, ExifIfdKind kind) =>
        kind switch
        {
            ExifIfdKind.Ifd0 => exif.Ifd0,
            ExifIfdKind.Ifd1 => exif.Ifd1,
            ExifIfdKind.Exif => exif.ExifIfd,
            ExifIfdKind.Gps => exif.Gps,
            _ => exif.Interop,
        };

    // The directory a pointer tag of kind's directory names, when this writer places that directory itself.
    private static ExifIfdKind? Managed(ExifIfdKind kind, ushort tag) =>
        (kind, tag) switch
        {
            (ExifIfdKind.Ifd0, ExifTags.ExifIfd) => ExifIfdKind.Exif,
            (ExifIfdKind.Ifd0, ExifTags.GpsIfd) => ExifIfdKind.Gps,
            (ExifIfdKind.Exif, ExifTags.InteropIfd) => ExifIfdKind.Interop,
            _ => null,
        };

    private List<Field> Fields(ExifIfdKind kind, ExifDirectory directory, ExifDirectory? old)
    {
        _stored.TryGetValue(kind, out var stored);
        var fields = new List<Field>(directory.Entries.Count);
        foreach (var entry in directory.Entries)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (Managed(kind, entry.Tag) is { } target)
            {
                fields.Add(new Field(entry.Tag, entry.Type, 1, new byte[FieldSize], null, 0, target, null));
                continue;
            }

            // An entry the edit left alone is copied as stored, its value field verbatim (an unknown type included).
            if (ReferenceEquals(entry, old?.Find(entry.Tag)) && stored?.Find(entry.Tag) is { } raw)
            {
                byte[] field = new byte[FieldSize];
                RewriteCopy.Read(_source, raw.EntryOffset + 4 + (Big ? 8 : 4), FieldSize, _cancellationToken).CopyTo(field, 0);
                fields.Add(new Field(entry.Tag, raw.Type, raw.Count, field, null, 0, null, raw.IsInline ? null : raw));
                continue;
            }

            if (!Big && entry.Count > uint.MaxValue)
            {
                throw new ImageLimitExceededException(
                    $"EXIF tag 0x{entry.Tag:X4} holds {entry.Count} values, more than a classic TIFF entry counts."
                );
            }

            byte[] value = entry.ReadValue(_source);
            if (TiffEntry.TypeSize(entry.Type) == 0 || value.Length <= FieldSize)
            {
                if (value.Length > FieldSize)
                {
                    // A type the reader does not size has no out-of-line form a reader of it could find.
                    _warnings.Add(
                        new MetadataWarning(
                            MetadataWarningKind.Exif,
                            entry.ValueOffset,
                            nameof(UnsupportedFormatException),
                            $"EXIF tag 0x{entry.Tag:X4} has the unknown type {entry.Type}, so only the first {FieldSize} of its {value.Length} bytes are written."
                        )
                    );
                }

                byte[] field = new byte[FieldSize];
                value.AsSpan(0, Math.Min(value.Length, FieldSize)).CopyTo(field);
                fields.Add(new Field(entry.Tag, entry.Type, entry.Count, field, null, 0, null, null));
            }
            else
            {
                fields.Add(new Field(entry.Tag, entry.Type, entry.Count, new byte[FieldSize], value, 0, null, null));
            }
        }

        return fields;
    }

    private void Serialize(ExifIfdKind kind, List<Field> fields, Span<byte> into, ExifData after)
    {
        WriteUnsigned(into, CountSize, (ulong)fields.Count);
        int at = CountSize;
        foreach (var field in fields)
        {
            var entry = into.Slice(at, EntrySize);
            WriteUnsigned(entry, 2, field.Tag);
            ushort type = field.Type;
            var value = entry[(4 + FieldSize)..];
            if (field.PointsTo is { } target)
            {
                ulong place = (ulong)Place(target);
                type =
                    Big && (field.Type is 16 or 18 || place > uint.MaxValue) ? (ushort)(field.Type is 13 or 18 ? 18 : 16)
                    : field.Type is 13 or 18 ? (ushort)13
                    : (ushort)4;
                WriteUnsigned(value, TiffEntry.TypeSize(type), place);
            }
            else if (field.Data is { } data)
            {
                WriteUnsigned(value, FieldSize, (ulong)field.DataOffset);
                data.CopyTo(into[(int)(field.DataOffset - _placed[kind])..]);
            }
            else
            {
                field.Inline.CopyTo(value);
            }

            WriteUnsigned(entry[2..], 2, type);
            WriteUnsigned(entry[4..], FieldSize, field.Count);
            at += EntrySize;
        }

        WriteUnsigned(into[at..], FieldSize, (ulong)Next(kind, after));
    }

    // Where a directory of the output starts: its new place when it changed, else its stored one.
    private long Place(ExifIfdKind kind) =>
        _placed.TryGetValue(kind, out long placed) ? placed
        : _stored.TryGetValue(kind, out var stored) ? stored.Offset
        : throw new MalformedFileException($"The EXIF model names a {kind} directory the file does not hold.");

    // A new directory's next pointer: IFD0's names the IFD after it (the stored chain when the model has none), the
    // IFD after IFD0 keeps the stored chain's later pages, and the sub-directories end their chains.
    private long Next(ExifIfdKind kind, ExifData after) =>
        kind switch
        {
            ExifIfdKind.Ifd0 => after.Ifd1 is not null ? Place(ExifIfdKind.Ifd1) : _stored[ExifIfdKind.Ifd0].NextOffset,
            ExifIfdKind.Ifd1 => _stored.TryGetValue(ExifIfdKind.Ifd1, out var ifd1) ? ifd1.NextOffset : 0,
            _ => 0,
        };

    // The pointers of unchanged directories (and the header) that name a directory now placed after the source's end.
    private List<Overlay> Patches(HashSet<ExifIfdKind> changed)
    {
        var patches = new List<Overlay>();
        var ifd0 = _stored[ExifIfdKind.Ifd0];
        if (changed.Contains(ExifIfdKind.Ifd0))
        {
            patches.Add(Patch(Big ? 8 : 4, FieldSize, Place(ExifIfdKind.Ifd0)));
        }
        else if (changed.Contains(ExifIfdKind.Ifd1))
        {
            patches.Add(
                Patch(ifd0.Offset + CountSize + ((long)ifd0.Entries.Count * EntrySize), FieldSize, Place(ExifIfdKind.Ifd1))
            );
        }

        foreach (
            var (kind, parent, tag) in new[]
            {
                (ExifIfdKind.Exif, ExifIfdKind.Ifd0, ExifTags.ExifIfd),
                (ExifIfdKind.Gps, ExifIfdKind.Ifd0, ExifTags.GpsIfd),
                (ExifIfdKind.Interop, ExifIfdKind.Exif, ExifTags.InteropIfd),
            }
        )
        {
            if (!changed.Contains(kind) || changed.Contains(parent))
            {
                continue;
            }

            var pointer =
                _stored[parent].Find(tag)
                ?? throw new MalformedFileException($"The stored {parent} directory has no pointer tag 0x{tag:X4} to repoint.");
            patches.Add(Patch(pointer.EntryOffset + 4 + (Big ? 8 : 4), TiffEntry.TypeSize(pointer.Type), Place(kind)));
        }

        return patches;
    }

    private Overlay Patch(long offset, int width, long value)
    {
        if (width < 8 && (ulong)value > uint.MaxValue)
        {
            throw new ImageLimitExceededException(
                $"The pointer at {offset} holds 32 bits, too few for the new directory's offset {value}."
            );
        }

        byte[] bytes = new byte[width];
        WriteUnsigned(bytes, width, (ulong)value);
        return new Overlay(offset, width, bytes);
    }

    // The source ranges the output no longer references: the tables and out-of-line values of every stored directory
    // that changed or is gone, less every range a directory of the output (or a value it kept) still names.
    private List<(long Start, long End)> Zeroed(
        ExifData before,
        ExifData after,
        HashSet<ExifIfdKind> changed,
        Dictionary<ExifIfdKind, List<Field>> built
    )
    {
        var freed = new List<(long Start, long End)>();
        foreach (var (kind, stored) in _stored)
        {
            if (changed.Contains(kind) || Directory(after, kind) is null)
            {
                AddTable(freed, stored);
            }
        }

        bool subIfdsGone = before.SubIfds.Count > 0 && after.Ifd0.Find(ExifTags.SubIfds) is null;
        if (subIfdsGone)
        {
            foreach (var sub in _storedSubIfds)
            {
                AddTable(freed, sub);
            }
        }

        _referenced.Add((0, Big ? 16 : 8));
        foreach (var stored in _stored.Values)
        {
            _followed.Add(stored.Offset);
        }

        foreach (var kind in Kinds)
        {
            if (Directory(after, kind) is null)
            {
                continue;
            }

            if (built.TryGetValue(kind, out var fields))
            {
                foreach (var field in fields)
                {
                    if (field.Kept is { } kept)
                    {
                        AddValue(_referenced, kept);
                        Follow(kind, kept, 1);
                    }
                    else if (
                        field.PointsTo is null
                        && _stored.TryGetValue(kind, out var stored)
                        && stored.Find(field.Tag) is { } raw
                    )
                    {
                        // An unchanged inline pointer (SubIFDs, or a pointer of a directory this writer does not
                        // place) still names its stored target.
                        if (raw.IsInline && field.Inline.AsSpan().SequenceEqual(RawField(raw)))
                        {
                            Follow(kind, raw, 1);
                        }
                    }
                }
            }
            else if (_stored.TryGetValue(kind, out var stored))
            {
                AddTable(_referenced, stored);
                foreach (var entry in stored.Entries)
                {
                    Follow(kind, entry, 1);
                }
            }
        }

        // The pages after the IFD that follows IFD0 are never read into the model and keep their places.
        long next = _stored.TryGetValue(ExifIfdKind.Ifd1, out var ifd1) ? ifd1.NextOffset : 0;
        while (next != 0 && _followed.Add(next))
        {
            if (Reference(next, 0) is not { } page)
            {
                break;
            }

            next = page.NextOffset;
        }

        return Subtract(freed, _referenced);
    }

    private byte[] RawField(TiffEntry raw) =>
        RewriteCopy.Read(_source, raw.EntryOffset + 4 + (Big ? 8 : 4), FieldSize, _cancellationToken);

    // Follows a pointer tag of a directory to the stored IFDs it names, unless this writer places that directory.
    private void Follow(ExifIfdKind kind, TiffEntry entry, int depth)
    {
        if (Managed(kind, entry.Tag) is not null || Array.IndexOf(PointerTags, entry.Tag) < 0)
        {
            return;
        }

        FollowAll(entry, depth);
    }

    private void FollowAll(TiffEntry entry, int depth)
    {
        if (Array.IndexOf(PointerTags, entry.Tag) < 0 || entry.Type is not (4 or 13 or 16 or 18))
        {
            return;
        }

        if (entry.Count > (ulong)_limits.MaxIfds)
        {
            throw new ImageLimitExceededException(
                $"The pointer tag 0x{entry.Tag:X4} at {entry.EntryOffset} names {entry.Count} IFDs, over the MaxIfds cap of {_limits.MaxIfds}."
            );
        }

        ulong[] offsets;
        try
        {
            offsets = _reader.ReadUInt64s(entry);
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException)
        {
            Unchecked(entry.EntryOffset, e);
            return;
        }

        foreach (ulong offset in offsets)
        {
            long at = (long)Math.Min(offset, long.MaxValue);
            if (at != 0 && _followed.Add(at))
            {
                Reference(at, depth);
            }
        }
    }

    // Records a stored IFD that stays in the output, its values and the IFDs its pointers name. An IFD that does not
    // read is a warning: what it references is not known, so nothing is kept for it.
    private TiffIfd? Reference(long offset, int depth)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (_followed.Count > _limits.MaxIfds)
        {
            throw new ImageLimitExceededException(
                $"The TIFF names more than {_limits.MaxIfds} IFDs, over the MaxIfds cap, at {offset}."
            );
        }

        if (depth > _limits.MaxNestingDepth)
        {
            Unchecked(
                offset,
                new ImageLimitExceededException($"The IFD at {offset} nests deeper than {_limits.MaxNestingDepth}.")
            );
            return null;
        }

        TiffIfd ifd;
        try
        {
            ifd = _reader.ReadIfd(offset);
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException)
        {
            Unchecked(offset, e);
            return null;
        }

        AddTable(_referenced, ifd);
        foreach (var entry in ifd.Entries)
        {
            FollowAll(entry, depth + 1);
        }

        return ifd;
    }

    private void Unchecked(long offset, Exception e) =>
        _warnings.Add(
            new MetadataWarning(
                MetadataWarningKind.Exif,
                offset,
                e.GetType().Name,
                $"An IFD the rewrite keeps could not be read, so ranges it may reference were not checked before zeroing: {e.Message}"
            )
        );

    private void AddTable(List<(long Start, long End)> ranges, TiffIfd ifd)
    {
        ranges.Add((ifd.Offset, ifd.Offset + CountSize + ((long)ifd.Entries.Count * EntrySize) + FieldSize));
        foreach (var entry in ifd.Entries)
        {
            AddValue(ranges, entry);
        }
    }

    private void AddValue(List<(long Start, long End)> ranges, TiffEntry entry)
    {
        if (!entry.HasKnownType || entry.IsInline)
        {
            return;
        }

        long start = (long)Math.Min(entry.ValueOrOffset, (ulong)_source.Length);
        UInt128 stop = entry.ValueOrOffset + entry.StoredSize;
        ranges.Add((start, stop > (ulong)_source.Length ? _source.Length : (long)(ulong)stop));
    }

    // The freed ranges, clamped to the source, with every referenced range taken out.
    private List<(long Start, long End)> Subtract(List<(long Start, long End)> freed, List<(long Start, long End)> kept)
    {
        // Both lists are sorted and disjoint, so one sweep visits each kept range once.
        var keep = Merge(kept);
        var result = new List<(long Start, long End)>();
        int first = 0;
        foreach (var (start, end) in Merge(freed))
        {
            long from = Math.Max(start, 0);
            long to = Math.Min(end, _source.Length);
            while (first < keep.Count && keep[first].End <= from)
            {
                first++;
            }

            for (int k = first; k < keep.Count && keep[k].Start < to; k++)
            {
                var (keepStart, keepEnd) = keep[k];
                if (keepStart > from)
                {
                    result.Add((from, keepStart));
                }

                from = Math.Max(from, keepEnd);
            }

            if (from < to)
            {
                result.Add((from, to));
            }
        }

        return result;
    }

    private static List<(long Start, long End)> Merge(List<(long Start, long End)> ranges)
    {
        var sorted = ranges.Where(r => r.End > r.Start).OrderBy(r => r.Start).ToList();
        var merged = new List<(long Start, long End)>(sorted.Count);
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

    private void WriteUnsigned(Span<byte> into, int width, ulong value)
    {
        bool little = _reader.LittleEndian;
        switch (width)
        {
            case 2:
                if (little)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(into, (ushort)value);
                }
                else
                {
                    BinaryPrimitives.WriteUInt16BigEndian(into, (ushort)value);
                }

                break;
            case 4:
                if (little)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(into, (uint)value);
                }
                else
                {
                    BinaryPrimitives.WriteUInt32BigEndian(into, (uint)value);
                }

                break;
            default:
                if (little)
                {
                    BinaryPrimitives.WriteUInt64LittleEndian(into, value);
                }
                else
                {
                    BinaryPrimitives.WriteUInt64BigEndian(into, value);
                }

                break;
        }
    }

    private void WriteZeros(Stream output, long length)
    {
        byte[] zeros = new byte[(int)Math.Min(length, CopyBuffer)];
        while (length > 0)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            int n = (int)Math.Min(length, zeros.Length);
            output.Write(zeros, 0, n);
            length -= n;
        }
    }
}
