using Darkraise.Imaging.Codecs;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Metadata.Exif;

// Reads one TIFF-structured EXIF block into the model (spec §3). Every pointer is followed here with ReadIfd, never
// ReadChain, so the walk sees each loop and counts each IFD against MaxIfds. Values are loaded only up to the caps;
// the rest stay deferred at their offsets in the source.
internal static class ExifReader
{
    // A TIFF-family file also opens with ORF's "RO" and "RS" and RW2's "U" magic (spec §4).
    private static readonly TiffHeaderRules TiffFamilyRules = TiffHeaderRules.Tiff with
    {
        ExtraMagics = [0x4F52, 0x5352, 0x0055],
    };

    public static ExifData? Read(
        IByteSource source,
        long tiffStart,
        long length,
        MetadataReadOptions options,
        bool isTiffFamily,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(warnings);
        using var walk = new Walk(source, tiffStart, length, options, isTiffFamily, cancellationToken);
        try
        {
            var data = walk.Run();
            warnings.AddRange(walk.Warnings);
            return data;
        }
        catch (DroppedBlockException dropped)
        {
            warnings.AddRange(walk.Warnings);
            warnings.Add(
                new MetadataWarning(
                    MetadataWarningKind.Exif,
                    tiffStart,
                    dropped.InnerException!.GetType().Name,
                    dropped.InnerException.Message
                )
            );
            return null;
        }
    }

    // Carries a per-block failure of a lenient read out of the walk; never escapes Read.
    private sealed class DroppedBlockException(Exception inner) : Exception(inner.Message, inner);

    private sealed class Walk(
        IByteSource source,
        long tiffStart,
        long length,
        MetadataReadOptions options,
        bool isTiffFamily,
        CancellationToken cancellationToken
    ) : IDisposable
    {
        private readonly MetadataLimits _limits = options.Limits;
        private readonly HashSet<long> _visited = [];
        private readonly List<(long Start, long End)> _referenced = [];
        private TiffReader _reader = null!;
        private SliceSource _block = null!;
        private int _ifds;
        private long _loaded;
        private bool _incomplete;

        public List<MetadataWarning> Warnings { get; } = [];

        public void Dispose() => _block?.Dispose();

        public ExifData Run()
        {
            _block = new SliceSource(source, tiffStart, length);

            // ReadIfd's only cap left is the entry count: values are sized and loaded under this walk's own caps.
            var containerLimits = new ContainerLimits(
                MaxNestingDepth: _limits.MaxNestingDepth,
                MaxChainLength: _limits.MaxIfds,
                MaxValueBytes: long.MaxValue,
                MaxTotalBytes: long.MaxValue,
                MaxEntries: _limits.MaxEntriesPerIfd
            );
            try
            {
                _reader = TiffReader.Open(
                    _block,
                    0,
                    containerLimits,
                    isTiffFamily ? TiffFamilyRules : TiffHeaderRules.Tiff,
                    cancellationToken
                );
            }
            catch (MalformedFileException e) when (!isTiffFamily)
            {
                throw Block(e);
            }

            CountIfd(_reader.FirstIfdOffset, 0);
            TiffIfd ifd0;
            try
            {
                ifd0 = _reader.ReadIfd(_reader.FirstIfdOffset);
            }
            catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException && !isTiffFamily)
            {
                throw Block(e);
            }

            _referenced.Add((0, _reader.IsBigTiff ? 16 : 8));
            Reference(ifd0);

            var dropped0 = new HashSet<ushort>();
            var exif = Follow(ifd0, ExifTags.ExifIfd, 1, dropped0);
            var gps = Follow(ifd0, ExifTags.GpsIfd, 1, dropped0);
            var subIfds = FollowSubIfds(ifd0, dropped0);
            var droppedExif = new HashSet<ushort>();
            var interop = exif is null ? null : Follow(exif, ExifTags.InteropIfd, 2, droppedExif);
            var ifd1 = FollowNext(ifd0);
            if (ifd1 is not null)
            {
                ReferenceThumbnail(ifd1);
            }

            var ifd0Directory = Directory(ifd0, dropped0);
            var exifDirectory = exif is null ? null : Directory(exif, droppedExif);
            return new ExifData(
                _reader.LittleEndian ? ExifByteOrder.LittleEndian : ExifByteOrder.BigEndian,
                ifd0Directory,
                ifd1 is null ? null : Directory(ifd1, null),
                exifDirectory,
                gps is null ? null : Directory(gps, null),
                interop is null ? null : Directory(interop, null),
                subIfds.Select(s => Directory(s, null)).ToList(),
                MakerNote(ifd0Directory, exifDirectory, exif),
                _incomplete,
                new ExifOrigin(tiffStart, _block.Length, isTiffFamily, isTiffFamily ? [] : Unreferenced())
            );
        }

        private void Reference(TiffIfd ifd)
        {
            int fieldSize = _reader.IsBigTiff ? 20 : 12;
            int countSize = _reader.IsBigTiff ? 8 : 2;
            int nextSize = _reader.IsBigTiff ? 8 : 4;
            AddRange(ifd.Offset, (ulong)(countSize + (fieldSize * ifd.Entries.Count) + nextSize));
            foreach (var entry in ifd.Entries)
            {
                if (entry.HasKnownType && !entry.IsInline)
                {
                    AddRange(
                        (long)Math.Min(entry.ValueOrOffset, long.MaxValue),
                        entry.StoredSize > ulong.MaxValue ? ulong.MaxValue : (ulong)entry.StoredSize
                    );
                }
            }
        }

        // IFD1's JPEG thumbnail is named by an offset and a length rather than by a value's own range.
        private void ReferenceThumbnail(TiffIfd ifd1)
        {
            if (
                ifd1.Find(ExifTags.JpegInterchangeFormat) is { Type: 3 or 4, Count: 1 } offset
                && ifd1.Find(ExifTags.JpegInterchangeFormatLength) is { Type: 3 or 4, Count: 1 } length
            )
            {
                ulong start = _reader.ReadUInt64s(offset)[0];
                AddRange((long)Math.Min(start, long.MaxValue), _reader.ReadUInt64s(length)[0]);
            }
        }

        private void AddRange(long start, ulong size)
        {
            long end = size >= (ulong)(_block.Length - Math.Min(start, _block.Length)) ? _block.Length : start + (long)size;
            if (start < end)
            {
                _referenced.Add((start, end));
            }
        }

        private List<(long Offset, long Length)> Unreferenced()
        {
            _referenced.Sort();
            var gaps = new List<(long Offset, long Length)>();
            long covered = 0;
            foreach (var (start, end) in _referenced)
            {
                if (start > covered)
                {
                    gaps.Add((covered, start - covered));
                }

                covered = Math.Max(covered, end);
            }

            if (covered < _block.Length)
            {
                gaps.Add((covered, _block.Length - covered));
            }

            return gaps;
        }

        private TiffIfd? Follow(TiffIfd parent, ushort pointerTag, int depth, HashSet<ushort> dropped)
        {
            if (parent.Find(pointerTag) is not { } pointer)
            {
                return null;
            }

            if (pointer.Type is not (4 or 13 or 16 or 18) || pointer.Count != 1 || pointer.ValueOrOffset == 0)
            {
                Drop(
                    $"EXIF pointer tag 0x{pointerTag:X4} at {pointer.EntryOffset} has type {pointer.Type}, count {pointer.Count} and value {pointer.ValueOrOffset}, not one IFD offset.",
                    pointer.EntryOffset
                );
                dropped.Add(pointerTag);
                return null;
            }

            var ifd = ReadPointed(
                (long)Math.Min(_reader.ReadUInt64s(pointer)[0], long.MaxValue),
                depth,
                pointerTag,
                pointer.EntryOffset
            );
            if (ifd is null)
            {
                dropped.Add(pointerTag);
            }

            return ifd;
        }

        private TiffIfd? FollowNext(TiffIfd ifd0)
        {
            if (ifd0.NextOffset == 0)
            {
                return null;
            }

            return ReadPointed(ifd0.NextOffset, 1, null, ifd0.Offset);
        }

        private List<TiffIfd> FollowSubIfds(TiffIfd ifd0, HashSet<ushort> dropped)
        {
            if (ifd0.Find(ExifTags.SubIfds) is not { } pointer)
            {
                return [];
            }

            if (pointer.Count > (ulong)_limits.MaxIfds)
            {
                throw new ImageLimitExceededException(
                    $"EXIF SubIFDs tag at {tiffStart + pointer.EntryOffset} names {pointer.Count} IFDs, over the MaxIfds cap of {_limits.MaxIfds}."
                );
            }

            if (pointer.Type is not (4 or 13 or 16 or 18))
            {
                Drop(
                    $"EXIF SubIFDs tag at {tiffStart + pointer.EntryOffset} has type {pointer.Type}, not an IFD offset type.",
                    pointer.EntryOffset
                );
                dropped.Add(ExifTags.SubIfds);
                return [];
            }

            ulong[] offsets;
            try
            {
                offsets = _reader.ReadUInt64s(pointer);
            }
            catch (MalformedFileException e)
            {
                Drop($"EXIF SubIFDs tag: {e.Message}", pointer.EntryOffset);
                dropped.Add(ExifTags.SubIfds);
                return [];
            }

            var ifds = new List<TiffIfd>(offsets.Length);
            foreach (ulong offset in offsets)
            {
                var ifd =
                    offset == 0
                        ? null
                        : ReadPointed((long)Math.Min(offset, long.MaxValue), 1, ExifTags.SubIfds, pointer.EntryOffset);
                if (ifd is null)
                {
                    if (offset == 0)
                    {
                        Drop($"EXIF SubIFDs tag at {tiffStart + pointer.EntryOffset} names offset 0.", pointer.EntryOffset);
                    }

                    dropped.Add(ExifTags.SubIfds);
                    return [];
                }

                ifds.Add(ifd);
            }

            return ifds;
        }

        // Reads the IFD a pointer names; null, with the pointer dropped, for a loop or an IFD outside the block.
        private TiffIfd? ReadPointed(long offset, int depth, ushort? pointerTag, long pointerOffset)
        {
            string what = pointerTag is { } tag ? $"pointer tag 0x{tag:X4}" : "IFD0's next pointer";
            if (_visited.Contains(offset))
            {
                Drop($"EXIF {what} at {tiffStart + pointerOffset} loops back to the IFD at {offset}.", pointerOffset);
                return null;
            }

            CountIfd(offset, depth);
            try
            {
                var ifd = _reader.ReadIfd(offset);
                Reference(ifd);
                return ifd;
            }
            catch (MalformedFileException e)
            {
                Drop($"EXIF {what} at {tiffStart + pointerOffset}: {e.Message}", pointerOffset);
                return null;
            }
            catch (ImageLimitExceededException e)
            {
                throw Block(e);
            }
        }

        private void CountIfd(long offset, int depth)
        {
            if (depth > _limits.MaxNestingDepth)
            {
                throw new ImageLimitExceededException(
                    $"EXIF IFD at {tiffStart + offset} is nested {depth} deep, over the MaxNestingDepth cap of {_limits.MaxNestingDepth}."
                );
            }

            if (++_ifds > _limits.MaxIfds)
            {
                throw new ImageLimitExceededException(
                    $"EXIF IFD at {tiffStart + offset} is IFD number {_ifds}, over the MaxIfds cap of {_limits.MaxIfds}."
                );
            }

            _visited.Add(offset);
        }

        private ExifDirectory Directory(TiffIfd ifd, HashSet<ushort>? dropped)
        {
            var entries = new List<ExifEntry>(ifd.Entries.Count);
            foreach (var entry in ifd.Entries)
            {
                if (dropped is null || !dropped.Contains(entry.Tag))
                {
                    entries.Add(Entry(entry));
                }
            }

            return new ExifDirectory(entries);
        }

        private ExifEntry Entry(TiffEntry entry)
        {
            bool little = _reader.LittleEndian;
            int fieldSize = _reader.IsBigTiff ? 8 : 4;
            long fieldOffset = entry.EntryOffset + (_reader.IsBigTiff ? 12 : 8);
            if (!entry.HasKnownType)
            {
                var field = new byte[fieldSize];
                _block.ReadAt(fieldOffset, field);
                return ExifEntry.Loaded(entry.Tag, entry.Type, entry.Count, field, tiffStart + fieldOffset, little);
            }

            UInt128 stored = entry.StoredSize;
            long valueOffset = entry.IsInline ? fieldOffset : (long)Math.Min(entry.ValueOrOffset, (ulong)length);
            if (!entry.IsInline && entry.ValueOrOffset + stored > (ulong)_block.Length)
            {
                Drop(
                    $"EXIF tag 0x{entry.Tag:X4} at {tiffStart + entry.EntryOffset} declares {stored} bytes at {entry.ValueOrOffset}, past the {_block.Length}-byte block.",
                    entry.EntryOffset
                );
                return ExifEntry.Deferred(entry.Tag, entry.Type, entry.Count, tiffStart + valueOffset, little);
            }

            if (IsImageStructure(entry.Tag))
            {
                return ExifEntry.Deferred(entry.Tag, entry.Type, entry.Count, tiffStart + valueOffset, little);
            }

            if (BlockKind(entry.Tag) is { } blockKind)
            {
                if (stored > (ulong)_limits.MaxBlockBytes)
                {
                    var e = new ImageLimitExceededException(
                        $"EXIF tag 0x{entry.Tag:X4} at {tiffStart + entry.EntryOffset} holds a {stored}-byte block, over the MaxBlockBytes cap of {_limits.MaxBlockBytes}."
                    );
                    if (options.Strict)
                    {
                        throw e;
                    }

                    Warnings.Add(new MetadataWarning(blockKind, tiffStart + valueOffset, e.GetType().Name, e.Message));
                    return ExifEntry.Deferred(entry.Tag, entry.Type, entry.Count, tiffStart + valueOffset, little);
                }
            }
            else if (stored > (ulong)_limits.MaxLoadedValueBytes)
            {
                return ExifEntry.Deferred(entry.Tag, entry.Type, entry.Count, tiffStart + valueOffset, little);
            }

            if (stored > (ulong)Math.Max(0, _limits.MaxTotalBytes - _loaded))
            {
                return ExifEntry.Deferred(entry.Tag, entry.Type, entry.Count, tiffStart + valueOffset, little);
            }

            byte[] value = _reader.ReadBytes(entry);
            _loaded += value.Length;
            return ExifEntry.Loaded(entry.Tag, entry.Type, entry.Count, value, tiffStart + valueOffset, little);
        }

        private static ExifMakerNote? MakerNote(ExifDirectory ifd0, ExifDirectory? exif, TiffIfd? rawExif)
        {
            if (exif?.Find(ExifTags.MakerNote) is not { IsDeferred: false } note || rawExif is null)
            {
                return null;
            }

            string? make = ifd0.Find(ExifTags.Make) is { } m && m.TryGetAscii(out var text) ? text : null;
            var (vendor, offsetBase) = MakerNotes.Recognise(note.Value.Span, make);
            long offset = rawExif.Find(ExifTags.MakerNote) is { IsInline: false } raw ? (long)raw.ValueOrOffset : 0;
            return new ExifMakerNote(note.Value, vendor, offsetBase, offset);
        }

        // A pointer or value that leaves the block: a warning in a lenient read, the block then incomplete.
        private void Drop(string message, long offset)
        {
            if (options.Strict)
            {
                throw new MalformedFileException(message);
            }

            Warnings.Add(
                new MetadataWarning(MetadataWarningKind.Exif, tiffStart + offset, nameof(MalformedFileException), message)
            );
            _incomplete = true;
        }

        private Exception Block(Exception e) => options.Strict ? e : new DroppedBlockException(e);

        private static bool IsImageStructure(ushort tag) =>
            tag
                is ExifTags.StripOffsets
                    or ExifTags.StripByteCounts
                    or ExifTags.TileOffsets
                    or ExifTags.TileByteCounts
                    or ExifTags.FreeOffsets
                    or ExifTags.FreeByteCounts;

        private static MetadataWarningKind? BlockKind(ushort tag) =>
            tag switch
            {
                ExifTags.Xmp => MetadataWarningKind.Xmp,
                ExifTags.Iptc or ExifTags.PhotoshopResources => MetadataWarningKind.Iptc,
                ExifTags.IccProfile => MetadataWarningKind.Icc,
                _ => null,
            };
    }
}
