using System.Buffers.Binary;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Metadata.Exif;

// Whether the block keeps the TIFF header its absolute offsets count from (every in-container rewrite and export) or
// moves to a new one (ToBlocks of a TIFF-family or CR3 source, and Apply on such blocks).
internal enum ExifLayoutMode
{
    KeepBase,
    ChangeBase,
}

// Lays an EXIF model out as a new classic TIFF structure (spec §3): the header, the directories, then the values,
// word-aligned, in the block's byte order, gaps zeros. Under KeepBase an absolute-offset maker note and every source
// range no entry referenced stay at their offsets and the rest is placed around them; under ChangeBase such a note is
// shifted when it is a directory and left out otherwise. Allocation only moves forward, so the work is linear in the
// entries and the pinned ranges.
internal static class ExifLayout
{
    private const int HeaderSize = 8;

    // Where an absolute note's directory may start: no header (Canon, Samsung, Nikon type 2), "OLYMP\0" and Nikon
    // type 1 (8), Sigma (10), Sony and Panasonic (12).
    private static readonly int[] NoteHeaderLengths = [0, 8, 10, 12];

    public static (byte[] Block, MakerNoteOutcome? Outcome) Write(
        ExifData data,
        ExifLayoutMode mode,
        IByteSource? source,
        List<MetadataWarning> warnings
    )
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(warnings);
        return new Writer(data, mode, source, warnings).Run();
    }

    private sealed class Directory(List<Field> fields)
    {
        public List<Field> Fields { get; } = fields;

        public long Offset { get; set; }

        public Directory? Next { get; set; }

        public long Size => 2 + (12L * Fields.Count) + 4;
    }

    private sealed class Field
    {
        public required ushort Tag { get; init; }

        public required ushort Type { get; init; }

        public required uint Count { get; init; }

        // The value's size in bytes; 4 for an unknown type, whose Bytes are its stored value field.
        public long Size { get; init; }

        public ReadOnlyMemory<byte> Bytes { get; init; }

        // The absolute source offset of a deferred value, or -1.
        public long DeferredAt { get; init; } = -1;

        public List<Directory>? Targets { get; init; }

        // IFD1's thumbnail offset: the value is where the chunk is placed.
        public Chunk? Points { get; init; }

        // A maker note's offset before the move, whose directory at NoteHeader gets its value offsets shifted.
        public long ShiftFrom { get; init; } = -1;

        public int NoteHeader { get; init; }

        public long At { get; set; } = -1;

        public bool OutOfLine => Size > 4 && Points is null;
    }

    private sealed class Chunk(long sourceAt, long length)
    {
        public long SourceAt { get; } = sourceAt;

        public long Length { get; } = length;

        public long At { get; set; }
    }

    private sealed class Writer(ExifData data, ExifLayoutMode mode, IByteSource? source, List<MetadataWarning> warnings)
    {
        private readonly bool _little = data.ByteOrder == ExifByteOrder.LittleEndian;
        private readonly ExifOrigin? _origin = data.Origin;
        private readonly List<(long Start, long End, ReadOnlyMemory<byte> Bytes)> _pins = [];
        private Chunk? _thumbnail;
        private long _cursor = HeaderSize;
        private int _nextPin;

        public (byte[] Block, MakerNoteOutcome? Outcome) Run()
        {
            var (outcome, note) = PlanNote();

            var ifd0 = Build(data.Ifd0, null);
            var exif = data.ExifIfd is null ? null : Build(data.ExifIfd, note);
            var interop = exif is null || data.Interop is null ? null : Build(data.Interop, null);
            var gps = data.Gps is null ? null : Build(data.Gps, null);
            var subs = data.SubIfds.Select(s => Build(s, null)).ToList();
            var ifd1 = data.Ifd1 is null ? null : Build(data.Ifd1, null, isIfd1: true);
            Point(ifd0, ExifTags.ExifIfd, exif is null ? [] : [exif]);
            Point(ifd0, ExifTags.GpsIfd, gps is null ? [] : [gps]);
            Point(ifd0, ExifTags.SubIfds, subs);
            if (exif is not null)
            {
                Point(exif, ExifTags.InteropIfd, interop is null ? [] : [interop]);
            }

            ifd0.Next = ifd1;
            _pins.Sort((a, b) => a.Start.CompareTo(b.Start));

            List<Directory> directories = [ifd0];
            directories.AddRange(new[] { exif, interop, gps }.OfType<Directory>());
            directories.AddRange(subs);
            if (ifd1 is not null)
            {
                directories.Add(ifd1);
            }

            foreach (var directory in directories)
            {
                directory.Offset = Allocate(directory.Size);
            }

            foreach (var directory in directories)
            {
                foreach (var field in directory.Fields)
                {
                    if (field.OutOfLine && field.At < 0)
                    {
                        field.At = Allocate(field.Size);
                    }
                }
            }

            if (_thumbnail is not null)
            {
                _thumbnail.At = Allocate(_thumbnail.Length);
            }

            long total = Math.Max(_cursor, _pins.Count == 0 ? 0 : _pins.Max(p => p.End));
            if (total > uint.MaxValue || total > Array.MaxLength)
            {
                throw new ImageLimitExceededException(
                    $"The EXIF block would take {total} bytes, more than one array and 32-bit offsets can hold."
                );
            }

            var block = new byte[total];
            block[0] = block[1] = _little ? (byte)'I' : (byte)'M';
            U16(block, 2, 42);
            U32(block, 4, (uint)ifd0.Offset);
            foreach (var (start, _, bytes) in _pins)
            {
                bytes.Span.CopyTo(block.AsSpan((int)start));
            }

            foreach (var directory in directories)
            {
                WriteDirectory(block, directory);
            }

            if (_thumbnail is not null)
            {
                ReadSource(_thumbnail.SourceAt, block.AsSpan((int)_thumbnail.At, (int)_thumbnail.Length), "IFD1's thumbnail");
            }

            return (block, outcome);
        }

        // Decides what the Exif directory's maker note gets: placed freely, pinned at its offset (with the source's
        // unreferenced ranges), shifted, or left out (null field).
        private (MakerNoteOutcome? Outcome, Field? Note) PlanNote()
        {
            var entry = data.ExifIfd?.Find(ExifTags.MakerNote);
            var note = data.MakerNote;
            bool fromSource = note is not null || entry is { IsDeferred: true, ValueOffset: >= 0 } && _origin is not null;
            if (entry is null || !fromSource)
            {
                return (null, entry is null ? null : FromEntry(entry));
            }

            var plain = FromEntry(entry);
            if (note?.OffsetBase == MakerNoteOffsetBase.Self)
            {
                return (MakerNoteOutcome.Moved, plain);
            }

            if (!plain.OutOfLine)
            {
                return (MakerNoteOutcome.Kept, plain);
            }

            long offset = note?.Offset ?? entry.ValueOffset - _origin!.Start;
            if (mode == ExifLayoutMode.KeepBase && offset >= HeaderSize)
            {
                plain.At = offset;
                _pins.Add((offset, offset + plain.Size, ReadOnlyMemory<byte>.Empty));
                PinUnreferenced();
                return (MakerNoteOutcome.Kept, plain);
            }

            if (mode == ExifLayoutMode.ChangeBase && note is not null && NoteDirectory(note.Bytes.Span, offset) is { } header)
            {
                return (
                    MakerNoteOutcome.Shifted,
                    new Field
                    {
                        Tag = plain.Tag,
                        Type = plain.Type,
                        Count = plain.Count,
                        Size = plain.Size,
                        Bytes = plain.Bytes,
                        ShiftFrom = offset,
                        NoteHeader = header,
                    }
                );
            }

            string message =
                mode == ExifLayoutMode.KeepBase
                    ? $"The EXIF maker note at {offset} overlaps the TIFF header, so it is left out."
                    : $"The EXIF maker note at {offset} counts its offsets from the TIFF header and is not a directory whose offsets can be moved, so it is left out.";
            warnings.Add(
                new MetadataWarning(
                    MetadataWarningKind.Exif,
                    (_origin?.Start ?? 0) + offset,
                    nameof(MalformedFileException),
                    message
                )
            );
            return (MakerNoteOutcome.LeftOut, null);
        }

        // Keeps the source's bytes that no entry referenced at their offsets; all-zero ranges are gaps anyway.
        private void PinUnreferenced()
        {
            if (_origin is null || _origin.Unreferenced.Count == 0)
            {
                return;
            }

            RequireSource(
                source,
                "The EXIF block's maker note keeps its offset beside source bytes no entry references, so the source is needed."
            );

            foreach (var (offset, length) in _origin.Unreferenced)
            {
                var bytes = new byte[length];
                ReadSource(_origin.Start + offset, bytes, "an unreferenced range");
                if (bytes.AsSpan().ContainsAnyExcept((byte)0))
                {
                    _pins.Add((offset, offset + length, bytes));
                }
            }
        }

        // The header length at which an absolute note holds a directory whose every out-of-line value lies inside
        // the note, so shifting its offsets moves the note whole; null when there is none.
        private int? NoteDirectory(ReadOnlySpan<byte> note, long noteOffset)
        {
            foreach (int header in NoteHeaderLengths)
            {
                if (header + 2 > note.Length)
                {
                    continue;
                }

                int count = R16(note[header..]);
                long tableEnd = header + 2 + (12L * count);
                if (count == 0 || tableEnd > note.Length)
                {
                    continue;
                }

                bool valid = true;
                for (int i = 0; i < count && valid; i++)
                {
                    var field = note[(header + 2 + (12 * i))..];
                    ushort type = (ushort)R16(field[2..]);
                    int typeSize = TiffEntry.TypeSize(type);
                    ulong size = (ulong)R32(field[4..]) * (uint)typeSize;
                    long valueAt = R32(field[8..]);
                    valid =
                        typeSize > 0
                        && type <= 13
                        && (size <= 4 || (valueAt >= noteOffset && (ulong)(valueAt - noteOffset) + size <= (ulong)note.Length));
                }

                if (valid)
                {
                    return header;
                }
            }

            return null;
        }

        private Directory Build(ExifDirectory directory, Field? note, bool isIfd1 = false)
        {
            if (directory.Entries.Count > ushort.MaxValue)
            {
                throw new ImageLimitExceededException(
                    $"An EXIF directory holds {directory.Entries.Count} entries, more than one IFD can hold."
                );
            }

            var fields = new List<Field>(directory.Entries.Count);
            foreach (var entry in directory.Entries)
            {
                if (entry.Tag == ExifTags.MakerNote && ReferenceEquals(directory, data.ExifIfd))
                {
                    if (note is not null)
                    {
                        fields.Add(note);
                    }

                    continue;
                }

                fields.Add(FromEntry(entry));
            }

            if (isIfd1)
            {
                LinkThumbnail(fields);
            }

            return new Directory(fields);
        }

        private Field FromEntry(ExifEntry entry)
        {
            if (entry.Count > uint.MaxValue)
            {
                throw new ImageLimitExceededException(
                    $"EXIF tag 0x{entry.Tag:X4} holds {entry.Count} values, more than a classic TIFF entry can count."
                );
            }

            if (!entry.IsDeferred && entry.LittleEndian != _little)
            {
                entry = entry.InByteOrder(_little);
            }

            int typeSize = TiffEntry.TypeSize(entry.Type);
            if (typeSize == 0)
            {
                var field = entry.Value.Length > 4 ? entry.Value[..4] : entry.Value;
                return new Field
                {
                    Tag = entry.Tag,
                    Type = entry.Type,
                    Count = (uint)entry.Count,
                    Size = 4,
                    Bytes = field,
                };
            }

            if (entry.IsDeferred)
            {
                RequireSource(
                    source,
                    $"EXIF tag 0x{entry.Tag:X4}'s value is deferred, so the source is needed to lay the block out."
                );

                // Checked before the size feeds the layout, which allocates the block from it.
                if (
                    entry.ValueOffset < 0
                    || entry.ValueOffset > source!.Length
                    || entry.Count * (ulong)typeSize > (ulong)(source.Length - entry.ValueOffset)
                )
                {
                    throw new MalformedFileException(
                        $"EXIF tag 0x{entry.Tag:X4}'s {entry.Count} values at {entry.ValueOffset} lie past the end of the source."
                    );
                }
            }

            return new Field
            {
                Tag = entry.Tag,
                Type = entry.Type,
                Count = (uint)entry.Count,
                Size = (long)entry.Count * typeSize,
                Bytes = entry.Value,
                DeferredAt = entry.IsDeferred ? entry.ValueOffset : -1,
            };
        }

        // IFD1's JPEGInterchangeFormat names its thumbnail by offset and length in the source block; the thumbnail is
        // carried as a chunk and the offset rewritten. One that leaves the block is dropped with a warning.
        private void LinkThumbnail(List<Field> fields)
        {
            int offsetIndex = fields.FindIndex(f => f.Tag == ExifTags.JpegInterchangeFormat);
            int lengthIndex = fields.FindIndex(f => f.Tag == ExifTags.JpegInterchangeFormatLength);
            var offsetEntry = data.Ifd1!.Find(ExifTags.JpegInterchangeFormat);
            if (
                offsetIndex < 0
                || lengthIndex < 0
                || _origin is null
                || offsetEntry is not { ValueOffset: >= 0 }
                || Number(offsetEntry) is not { } offset
                || Number(data.Ifd1.Find(ExifTags.JpegInterchangeFormatLength)!) is not { } length
            )
            {
                return;
            }

            if (offset + length > (ulong)_origin.Length)
            {
                warnings.Add(
                    new MetadataWarning(
                        MetadataWarningKind.Thumbnail,
                        _origin.Start,
                        nameof(MalformedFileException),
                        $"IFD1's thumbnail at {offset} with {length} bytes leaves the {_origin.Length}-byte EXIF block, so it is left out."
                    )
                );
                fields.RemoveAt(Math.Max(offsetIndex, lengthIndex));
                fields.RemoveAt(Math.Min(offsetIndex, lengthIndex));
                return;
            }

            RequireSource(source, "IFD1 names a thumbnail, so the source is needed to carry it.");

            var old = fields[offsetIndex];
            _thumbnail = new Chunk(_origin.Start + (long)offset, (long)length);
            fields[offsetIndex] = new Field
            {
                Tag = old.Tag,
                Type = 4,
                Count = 1,
                Size = 4,
                Points = _thumbnail,
            };
        }

        private static ulong? Number(ExifEntry entry)
        {
            if (entry.TryGetUInt32s(out var longs) && longs.Length == 1)
            {
                return longs[0];
            }

            return entry.TryGetUInt16s(out var shorts) && shorts.Length == 1 ? shorts[0] : null;
        }

        // Points the parent's pointer tag at the targets: the entry is replaced, added in tag order when missing, or
        // removed when there is no target.
        private static void Point(Directory parent, ushort tag, List<Directory> targets)
        {
            int index = parent.Fields.FindIndex(f => f.Tag == tag);
            if (targets.Count == 0)
            {
                if (index >= 0)
                {
                    parent.Fields.RemoveAt(index);
                }

                return;
            }

            ushort type = index >= 0 && parent.Fields[index].Type == 13 ? (ushort)13 : (ushort)4;
            var pointer = new Field
            {
                Tag = tag,
                Type = type,
                Count = (uint)targets.Count,
                Size = 4L * targets.Count,
                Targets = targets,
            };
            if (index >= 0)
            {
                parent.Fields[index] = pointer;
                return;
            }

            int at = parent.Fields.FindIndex(f => f.Tag > tag);
            parent.Fields.Insert(at < 0 ? parent.Fields.Count : at, pointer);
        }

        // The next word-aligned offset where size bytes fit before or past the pinned ranges ahead of the cursor.
        private long Allocate(long size)
        {
            long at = Align(_cursor);
            while (_nextPin < _pins.Count && _pins[_nextPin].Start < at + size)
            {
                at = Math.Max(at, Align(_pins[_nextPin].End));
                _nextPin++;
            }

            _cursor = at + size;
            return at;
        }

        private static long Align(long offset) => (offset + 1) & ~1L;

        private void WriteDirectory(byte[] block, Directory directory)
        {
            int at = (int)directory.Offset;
            U16(block, at, (ushort)directory.Fields.Count);
            for (int i = 0; i < directory.Fields.Count; i++)
            {
                var field = directory.Fields[i];
                int entry = at + 2 + (12 * i);
                U16(block, entry, field.Tag);
                U16(block, entry + 2, field.Type);
                U32(block, entry + 4, field.Count);
                if (field.OutOfLine)
                {
                    U32(block, entry + 8, (uint)field.At);
                    WriteValue(field, block.AsSpan((int)field.At, (int)field.Size));
                }
                else
                {
                    WriteValue(field, block.AsSpan(entry + 8, (int)Math.Min(field.Size, 4)));
                }
            }

            U32(block, at + 2 + (12 * directory.Fields.Count), (uint)(directory.Next?.Offset ?? 0));
        }

        private void WriteValue(Field field, Span<byte> destination)
        {
            if (field.Targets is { } targets)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    W32(destination[(4 * i)..], (uint)targets[i].Offset);
                }
            }
            else if (field.Points is { } chunk)
            {
                W32(destination, (uint)chunk.At);
            }
            else if (field.DeferredAt >= 0)
            {
                ReadSource(field.DeferredAt, destination, $"EXIF tag 0x{field.Tag:X4}'s value");
            }
            else
            {
                var bytes = field.Bytes.Span;
                bytes[..Math.Min(bytes.Length, destination.Length)].CopyTo(destination);
                if (field.ShiftFrom >= 0)
                {
                    ShiftNote(destination, field.NoteHeader, field.At - field.ShiftFrom);
                }
            }
        }

        private void ShiftNote(Span<byte> note, int header, long delta)
        {
            int count = R16(note[header..]);
            for (int i = 0; i < count; i++)
            {
                var field = note[(header + 2 + (12 * i))..];
                ulong size = (ulong)R32(field[4..]) * (uint)TiffEntry.TypeSize((ushort)R16(field[2..]));
                if (size > 4)
                {
                    W32(field[8..], (uint)(R32(field[8..]) + delta));
                }
            }
        }

        private static void RequireSource(IByteSource? source, string why)
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source), why);
            }
        }

        private void ReadSource(long offset, Span<byte> destination, string what)
        {
            int read = 0;
            while (read < destination.Length)
            {
                int n = source!.ReadAt(offset + read, destination[read..]);
                if (n == 0)
                {
                    throw new MalformedFileException($"The source ends inside {what} at offset {offset + read}.");
                }

                read += n;
            }
        }

        private int R16(ReadOnlySpan<byte> bytes) =>
            _little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);

        private long R32(ReadOnlySpan<byte> bytes) =>
            _little ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes);

        private void W32(Span<byte> bytes, uint value)
        {
            if (_little)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
            }
            else
            {
                BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            }
        }

        private void U16(byte[] block, int at, ushort value)
        {
            if (_little)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(at), value);
            }
            else
            {
                BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(at), value);
            }
        }

        private void U32(byte[] block, int at, uint value) => W32(block.AsSpan(at), value);
    }
}
