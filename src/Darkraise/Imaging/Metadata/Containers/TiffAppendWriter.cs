using System.Buffers.Binary;
using Darkraise.Imaging.Metadata.Xmp;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Metadata.Containers;

// The append-only rewrite of a TIFF-family file (spec §4). The source is copied; every directory of the EXIF model
// that changed (IFD0, the IFD after it, Exif, GPS, Interop) is written after the source's end with the values it
// cannot keep, and the header's or the unchanged parent's pointer is repointed in the copy. An unchanged entry keeps
// its value where it is, so strips, tiles, maker notes and raw data keep their offsets. Every byte range the rewrite
// unreferences (an old IFD table, the old value of a changed or removed entry, a removed directory and its values) is
// zeros in the copy. A damaged file is not mended. Everything the output keeps is walked before a byte is written, and
// the edit is refused when a part of it runs past the source's end, where it would come to name the appended bytes, or
// when a range the edit writes lies in a part that is kept. An edit that changes no directory appends nothing, so it
// copies the source, unless a directory that may hold what it removes cannot be read.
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
    private readonly CancellationToken _cancellationToken;
    private readonly List<MetadataWarning> _warnings;
    private readonly TiffImageData _images;
    private readonly Dictionary<ExifIfdKind, TiffIfd> _stored = [];
    private readonly List<TiffIfd> _storedSubIfds = [];
    private readonly Dictionary<ExifIfdKind, long> _placed = [];

    // What the output keeps where it is: the header and the directories' tables, and the values outside them.
    private readonly List<(long Start, long End)> _keptTables = [];
    private readonly HashSet<(long Start, long End)> _keptValues = [];
    private List<(long Start, long End)> _mergedValues = [];
    private readonly HashSet<long> _followed = [];
    private long _outputLength;

    // The pointer tags whose directories the edit removes, so that none may stay in another page or a SubIFD.
    private readonly HashSet<ushort> _removed = [];

    // Whether the walk looks for such a directory alone, because nothing is appended.
    private bool _isSearch;

    // Whether the walk also refuses an XMP packet with a position, IFD0's apart, and the bytes of the packets it read.
    private bool _refusesXmpPosition;
    private long _packetBytes;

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
        _images = new TiffImageData(source, _reader, limits, warnings);
    }

    private bool Big => _reader.IsBigTiff;

    private int HeaderSize => Big ? 16 : 8;

    private int FieldSize => Big ? 8 : 4;

    private int EntrySize => Big ? 20 : 12;

    private int CountSize => Big ? 8 : 2;

    // Writes the source with its file EXIF changed from before (the model the scan read) to after. Everything is laid
    // out and checked before the first byte is written. An edit of the EXIF block (exifAction) is refused when IFD0 or the
    // Exif IFD points to a directory the scan could not read, which may hold what the edit removes. removedPointers holds
    // the pointer tags whose directories the edit removes, found or not.
    public static void Write(
        IByteSource source,
        ExifData before,
        ExifData after,
        BlockAction exifAction,
        IReadOnlySet<ushort> removedPointers,
        Stream output,
        MetadataLimits limits,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        var writer = new TiffAppendWriter(source, limits, warnings, cancellationToken);
        writer.Run(before, after, exifAction, removedPointers, output);
    }

    // A position is read from IFD0 alone, and removed from there alone, so one in another page or a SubIFD is refused.
    public static void RefuseOtherPositions(
        IByteSource source,
        ExifData file,
        MetadataLimits limits,
        CancellationToken cancellationToken
    )
    {
        var search = new TiffAppendWriter(source, limits, [], cancellationToken)
        {
            _isSearch = true,
            _refusesXmpPosition = true,
            _outputLength = source.Length,
        };
        search.ReadStored(file);
        search._removed.Add(ExifTags.GpsIfd);
        search.Keep(file.Without(ExifIfdKind.Ifd0, ExifTags.GpsIfd), []);
    }

    private void Run(ExifData before, ExifData after, BlockAction exifAction, IReadOnlySet<ushort> removedPointers, Stream output)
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

        foreach (var (kind, stored) in _stored)
        {
            if (exifAction != BlockAction.Keep || changed.Contains(kind))
            {
                CheckPointersRead(stored, Directory(before, kind)!, removedPointers);
            }
        }

        if (before.Ifd1 is null && after.Ifd1 is not null && _stored[ExifIfdKind.Ifd0].NextOffset is not 0 and var next)
        {
            throw new MalformedFileException(
                $"IFD0 names a next directory at {next} that could not be read, so no other one can take its place."
            );
        }

        if (exifAction == BlockAction.Remove)
        {
            _removed.UnionWith([ExifTags.ExifIfd, ExifTags.GpsIfd]);
        }
        else if (before.Gps is not null && after.Gps is null)
        {
            _removed.Add(ExifTags.GpsIfd);
        }

        if (changed.Count == 0)
        {
            if (_removed.Count > 0)
            {
                _isSearch = true;
                _outputLength = _source.Length;
                Keep(after, []);
            }

            RewriteCopy.Copy(_source, 0, _source.Length, output, _cancellationToken);
            return;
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

        _outputLength = cursor;

        // Pass 2: the pointer patches in the copy, the ranges to zero and the appended bytes.
        Keep(after, built);
        _images.Complete();
        _mergedValues = Merge(_keptValues);
        var overlays = Patches(changed);
        foreach (var (start, stop) in Zeroed(before, after, built))
        {
            overlays.Add(new Overlay(start, stop - start, null));
        }

        overlays.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        byte[] appended = new byte[cursor - end];
        foreach (var (kind, fields) in built)
        {
            Serialize(kind, fields, appended.AsSpan((int)(_placed[kind] - end)), after);
        }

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
    // whose place the field holds; Kept is the stored entry an unchanged field was copied from.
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

    private static bool IsPointerTag(ushort tag) => Array.IndexOf(PointerTags, tag) >= 0;

    private static bool IsPointer(TiffEntry entry) => IsPointerTag(entry.Tag) && entry.Type is 4 or 13 or 16 or 18;

    private TiffIfd? Pointed(TiffIfd parent, ushort tag)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        return parent.Find(tag) is { Count: 1 } pointer && IsPointer(pointer) && Offsets(pointer)[0] is > 0 and var offset
            ? _reader.ReadIfd(offset)
            : null;
    }

    // The offsets a pointer entry holds.
    private long[] Offsets(TiffEntry pointer)
    {
        if (pointer.Count > (ulong)_limits.MaxIfds)
        {
            throw new ImageLimitExceededException(
                $"The pointer tag 0x{pointer.Tag:X4} at {pointer.EntryOffset} names {pointer.Count} IFDs, over the MaxIfds cap of {_limits.MaxIfds}."
            );
        }

        return Array.ConvertAll(_reader.ReadUInt64s(pointer), offset => (long)Math.Min(offset, long.MaxValue));
    }

    // The reader leaves a pointer out of its model when it cannot read a directory the pointer names. A new directory
    // without it would lose what the file holds there, and a removal would leave that in the file. A pointer of 0 names
    // nothing to lose, but a directory it should name and the edit removes, whole or in part, may be anywhere in the file.
    private static void CheckPointersRead(TiffIfd stored, ExifDirectory model, IReadOnlySet<ushort> removedPointers)
    {
        foreach (var entry in stored.Entries)
        {
            if (IsPointerTag(entry.Tag) && (model.Find(entry.Tag) is null || entry != stored.Find(entry.Tag)))
            {
                if (entry.IsInline && entry.ValueOrOffset == 0)
                {
                    if (removedPointers.Contains(entry.Tag))
                    {
                        throw new MalformedFileException(
                            $"The pointer tag 0x{entry.Tag:X4} at {entry.EntryOffset} is 0, so the directory that the edit removes cannot be located."
                        );
                    }

                    continue;
                }

                throw new MalformedFileException(
                    $"The pointer tag 0x{entry.Tag:X4} at {entry.EntryOffset} names a directory that could not be read, so the file is not rewritten."
                );
            }
        }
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
        var tags = new HashSet<ushort>();
        foreach (var entry in stored?.Entries ?? [])
        {
            if (!tags.Add(entry.Tag))
            {
                throw new MalformedFileException(
                    $"The {kind} directory holds tag 0x{entry.Tag:X4} again at {entry.EntryOffset}, which a new one would lose, so the file is not rewritten."
                );
            }
        }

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
                fields.Add(new Field(raw.Tag, raw.Type, raw.Count, RawField(raw), null, 0, null, raw));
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
            patches.Add(Patch(0, FieldSize, FieldSize, Place(ExifIfdKind.Ifd0)));
        }
        else if (changed.Contains(ExifIfdKind.Ifd1))
        {
            patches.Add(Patch(ifd0.Offset, NextField(ifd0), FieldSize, Place(ExifIfdKind.Ifd1)));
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
            patches.Add(Patch(_stored[parent].Offset, ValueField(pointer), TiffEntry.TypeSize(pointer.Type), Place(kind)));
        }

        return patches;
    }

    // A pointer in the header or in the directory at table, the only structure it may lie in.
    private Overlay Patch(long table, long offset, int width, long value)
    {
        long end = offset + width;
        if (
            _keptTables.Any(kept => kept.Start != table && kept.Start < end && offset < kept.End)
            || Overlaps(_images.Ranges, offset, end)
            || Overlaps(_mergedValues, offset, end)
        )
        {
            throw Overlapping(offset);
        }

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

    // Walks everything the output keeps where it is: the unchanged directories, the values and directories that the
    // new ones still name, and the later pages.
    private void Keep(ExifData after, Dictionary<ExifIfdKind, List<Field>> built)
    {
        _keptTables.Add((0, HeaderSize));
        foreach (var (kind, stored) in _stored)
        {
            if (Directory(after, kind) is not null && !built.ContainsKey(kind))
            {
                _followed.Add(stored.Offset);
            }
        }

        foreach (var kind in Kinds)
        {
            if (Directory(after, kind) is null)
            {
                continue;
            }

            _stored.TryGetValue(kind, out var stored);
            if (built.TryGetValue(kind, out var fields))
            {
                if (stored is not null)
                {
                    _images.Add(stored, _outputLength);
                }

                foreach (var field in fields)
                {
                    if (field.Kept is { } kept)
                    {
                        KeepEntry(kept, 1);
                    }
                }
            }
            else
            {
                KeepTable(stored!);
                foreach (var entry in stored!.Entries)
                {
                    // The pointer to a directory of the model is that directory's, or is repointed.
                    if (
                        Managed(kind, entry.Tag) is not { } target
                        || !_stored.ContainsKey(target)
                        || entry != stored.Find(entry.Tag)
                    )
                    {
                        KeepEntry(entry, 1);
                    }
                }
            }
        }

        var last = after.Ifd1 is null ? _stored[ExifIfdKind.Ifd0] : _stored.GetValueOrDefault(ExifIfdKind.Ifd1);
        Follow(last?.NextOffset ?? 0, 0, isChain: true);
    }

    private void KeepTable(TiffIfd ifd)
    {
        if (_isSearch)
        {
            return;
        }

        if (ifd.NextOffsetMissing || (ifd.NextOffset >= _source.Length && ifd.NextOffset < _outputLength))
        {
            throw PastEnd($"The next pointer of the IFD at {ifd.Offset}");
        }

        _keptTables.Add(Table(ifd));
        _images.Add(ifd, _outputLength);
    }

    // What starts past the output's end names nothing in the output either.
    private void KeepEntry(TiffEntry entry, int depth)
    {
        if (!_isSearch && entry.HasKnownType && !entry.IsInline)
        {
            if (entry.ValueOrOffset >= (ulong)_outputLength)
            {
                return;
            }

            if (entry.ValueOrOffset + entry.StoredSize > (ulong)_source.Length)
            {
                if (!IsUnreadPrivateTag(entry.Tag))
                {
                    throw PastEnd($"The value of tag 0x{entry.Tag:X4} at {entry.EntryOffset}");
                }

                _warnings.Add(
                    new MetadataWarning(
                        MetadataWarningKind.Exif,
                        entry.EntryOffset,
                        nameof(MalformedFileException),
                        $"The value of the private tag 0x{entry.Tag:X4} at {entry.EntryOffset} runs past the end of the {_source.Length}-byte file, where the metadata is appended; it is kept as stored."
                    )
                );
            }

            _keptValues.Add(Value(entry));
        }

        if (_removed.Contains(entry.Tag) && entry.ValueOrOffset != 0)
        {
            throw new MalformedFileException(
                $"The pointer tag 0x{entry.Tag:X4} at {entry.EntryOffset} belongs to another page or a SubIFD, whose directory would stay in the file."
            );
        }

        if (_refusesXmpPosition && entry.Tag == ExifTags.Xmp && entry != _stored[ExifIfdKind.Ifd0].Find(ExifTags.Xmp))
        {
            RefuseXmpPosition(entry);
        }

        if (IsPointer(entry))
        {
            foreach (long offset in Offsets(entry))
            {
                Follow(offset, depth, isChain: entry.Tag == ExifTags.SubIfds);
            }
        }
    }

    private void RefuseXmpPosition(TiffEntry entry)
    {
        long size = (long)UInt128.Min(entry.StoredSize, (UInt128)long.MaxValue);
        if (entry.IsInline || entry.ValueOrOffset >= (ulong)_source.Length)
        {
            return;
        }

        if (size > _limits.MaxBlockBytes || size > _limits.MaxTotalBytes - _packetBytes)
        {
            throw new ImageLimitExceededException(
                $"The XMP packet of tag 0x{entry.Tag:X4} at {entry.EntryOffset} takes {size} bytes, over the MaxBlockBytes or MaxTotalBytes limit, so it is not searched for a position."
            );
        }

        _packetBytes += size;
        byte[] packet = RewriteCopy.Read(_source, (long)entry.ValueOrOffset, size, _cancellationToken);
        var xmp = XmpReader.Read(packet, new MetadataReadOptions { Limits = _limits }, [], _cancellationToken);
        if (xmp is not { IsIncomplete: false } || !ReferenceEquals(MwgWriter.WriteXmp(xmp, MwgSlots.Gps, null), xmp))
        {
            throw new MalformedFileException(
                $"The XMP packet of tag 0x{entry.Tag:X4} at {entry.EntryOffset} belongs to another page or a SubIFD and holds a position or does not parse, so it would stay in the file."
            );
        }
    }

    // Keeps the stored directory at offset, what it names and, in a chain, the directories after it.
    private void Follow(long offset, int depth, bool isChain)
    {
        while (offset != 0 && offset < _outputLength && _followed.Add(offset))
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
                throw new ImageLimitExceededException(
                    $"The IFD at {offset} nests deeper than the MaxNestingDepth cap of {_limits.MaxNestingDepth}."
                );
            }

            var ifd = _reader.ReadIfd(offset);
            KeepTable(ifd);
            foreach (var entry in ifd.Entries)
            {
                KeepEntry(entry, depth + 1);
            }

            offset = isChain ? ifd.NextOffset : 0;
        }
    }

    // The ranges the output no longer references: the tables and changed or removed values of the directories that are
    // written anew or gone. Two entries may share a value; no other two ranges may share a byte, because one of them is
    // then not what its pointer says.
    private List<(long Start, long End)> Zeroed(ExifData before, ExifData after, Dictionary<ExifIfdKind, List<Field>> built)
    {
        var values = new HashSet<(long Start, long End)>();
        var tables = new List<(long Start, long End)>();
        foreach (var (kind, stored) in _stored)
        {
            var directory = Directory(after, kind);
            if (directory is null || built.ContainsKey(kind))
            {
                Free(values, tables, stored, kind, directory, built.GetValueOrDefault(kind));
            }
        }

        if (before.SubIfds.Count > 0 && after.Ifd0.Find(ExifTags.SubIfds) is null)
        {
            foreach (var sub in _storedSubIfds)
            {
                Free(values, tables, sub, null, null, null);
            }
        }

        var zeroed = values.Concat(tables).Where(range => range.End > range.Start).OrderBy(range => range.Start).ToList();
        for (int i = 1; i < zeroed.Count; i++)
        {
            if (zeroed[i].Start < zeroed[i - 1].End)
            {
                throw Overlapping(zeroed[i].Start);
            }
        }

        return zeroed;
    }

    // Adds a stored directory's table and the values its new form (none when it is gone) does not keep. No such range may
    // share a byte with a kept part of the file, with two exceptions that lose nothing: a value that a kept entry holds
    // too is that entry's, and a table that a kept value overlaps (as in some Olympus files) stays when nothing was
    // removed from it.
    private void Free(
        HashSet<(long Start, long End)> values,
        List<(long Start, long End)> tables,
        TiffIfd stored,
        ExifIfdKind? kind,
        ExifDirectory? directory,
        List<Field>? fields
    )
    {
        var kept = fields?.Select(field => field.Kept).OfType<TiffEntry>().ToHashSet() ?? [];
        bool removes = directory is null;
        if (removes && (stored.Entries.Count == 0 || stored.NextOffset != 0))
        {
            throw new MalformedFileException(
                $"The directory at {stored.Offset} that the edit removes has no entries or names a next one, so a part of what it held could stay in the file."
            );
        }

        foreach (var entry in stored.Entries)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (kept.Contains(entry))
            {
                continue;
            }

            if (directory?.Find(entry.Tag) is null)
            {
                removes = true;
                if (IsPointerTag(entry.Tag) && entry.ValueOrOffset != 0 && !IsModelled(kind, entry.Tag))
                {
                    throw new MalformedFileException(
                        $"The pointer tag 0x{entry.Tag:X4} at {entry.EntryOffset} names directories that removing it would leave in the file."
                    );
                }

                if (!IsLocated(entry) || (kind == ExifIfdKind.Gps && entry.StoredSize < PositionSize(entry.Tag)))
                {
                    throw new MalformedFileException(
                        $"The value of tag 0x{entry.Tag:X4} at {entry.EntryOffset} has an unknown type, runs past the end of the {_source.Length}-byte file or is too small for its tag, so removing the tag could leave the value in the file."
                    );
                }
            }

            if (!entry.HasKnownType || entry.IsInline)
            {
                continue;
            }

            var value = Value(entry);
            if (directory is null || !_keptValues.Contains(value))
            {
                CheckUnshared(value);
                if (Overlaps(_mergedValues, value.Start, value.End))
                {
                    throw Overlapping(value.Start);
                }

                values.Add(value);
            }
        }

        var table = Table(stored);
        CheckUnshared(table);
        if (!Overlaps(_mergedValues, table.Start, table.End))
        {
            tables.Add(table);
        }
        else if (removes)
        {
            throw Overlapping(table.Start);
        }
    }

    // Whether a tag is a private one that nothing here reads: none of EXIF, TIFF/EP and DNG, no metadata block's, and none
    // that a raw decoder takes from a maker's file (Leaf's two, Hasselblad's 0xC51B, Fujifilm's 0xF000 on and Kodak's
    // 0xFA00 on). Hasselblad's .fff files state more bytes for 0xC519 than they hold.
    internal static bool IsUnreadPrivateTag(ushort tag) =>
        tag >= 0x8000
        && tag
            is not (
                (>= 0x828D and <= 0x829D)
                or ExifTags.Iptc
                or 0x85FF
                or 0x8606
                or ExifTags.PhotoshopResources
                or ExifTags.ExifIfd
                or ExifTags.IccProfile
                or (>= 0x8822 and <= 0x8835)
                or (>= 0x9000 and <= 0xA5FF)
                or 0xC51B
                or (>= ExifTags.DngVersion and <= 0xC7FF)
                or (>= ExifTags.ProfileGainTableMap and <= 0xCDFF)
                or (>= 0xF000 and <= 0xF0FF)
                or >= 0xFA00
            );

    private bool IsLocated(TiffEntry entry) =>
        entry.HasKnownType
            ? entry.IsInline || entry.ValueOrOffset + entry.StoredSize <= (ulong)_source.Length
            : entry.ValueOrOffset == 0;

    // The bytes that EXIF gives a coordinate of the position or of its destination, the altitude or the time, all
    // RATIONAL. An entry that states fewer hides the rest.
    private static uint PositionSize(ushort tag) =>
        tag switch
        {
            ExifTags.GpsLatitude
            or ExifTags.GpsLongitude
            or ExifTags.GpsTimeStamp
            or ExifTags.GpsDestLatitude
            or ExifTags.GpsDestLongitude => 24,
            ExifTags.GpsAltitude => 8,
            _ => 0,
        };

    // Whether the model holds the directories that a pointer tag of kind's directory names.
    private static bool IsModelled(ExifIfdKind? kind, ushort tag) =>
        kind is { } known && (Managed(known, tag) is not null || (known == ExifIfdKind.Ifd0 && tag == ExifTags.SubIfds));

    private void CheckUnshared((long Start, long End) range)
    {
        if (
            _keptTables.Any(kept => kept.Start < range.End && range.Start < kept.End)
            || Overlaps(_images.Ranges, range.Start, range.End)
        )
        {
            throw Overlapping(range.Start);
        }
    }

    private static MalformedFileException Overlapping(long offset) =>
        new(
            $"The edit would change bytes at {offset} that another structure or the image data of the TIFF holds too, so the file is not rewritten."
        );

    private MalformedFileException PastEnd(string what) =>
        new(
            $"{what} runs past the end of the {_source.Length}-byte file, where the metadata would be appended, so the file is not rewritten."
        );

    private long NextField(TiffIfd ifd) => ifd.Offset + CountSize + ((long)ifd.Entries.Count * EntrySize);

    private long ValueField(TiffEntry raw) => raw.EntryOffset + 4 + FieldSize;

    private byte[] RawField(TiffEntry raw) => RewriteCopy.Read(_source, ValueField(raw), FieldSize, _cancellationToken);

    // A directory's table and an out-of-line value, as far as the source holds them.
    private (long Start, long End) Table(TiffIfd ifd) => (ifd.Offset, Math.Min(NextField(ifd) + FieldSize, _source.Length));

    private (long Start, long End) Value(TiffEntry entry)
    {
        var length = (UInt128)(ulong)_source.Length;
        return (
            (long)UInt128.Min(entry.ValueOrOffset, length),
            (long)UInt128.Min(entry.ValueOrOffset + entry.StoredSize, length)
        );
    }

    // Whether a sorted, disjoint list has a range that shares a byte with start to end.
    private static bool Overlaps(IReadOnlyList<(long Start, long End)> ranges, long start, long end)
    {
        int low = 0;
        int high = ranges.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (ranges[middle].End <= start)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low < ranges.Count && ranges[low].Start < end;
    }

    internal static List<(long Start, long End)> Merge(IEnumerable<(long Start, long End)> ranges)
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
