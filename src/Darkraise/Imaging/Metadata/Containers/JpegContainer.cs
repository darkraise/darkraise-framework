using System.Buffers.Binary;
using Darkraise.Imaging.Metadata.Exif;
using Darkraise.Imaging.Metadata.Iptc;
using Darkraise.Imaging.Metadata.Xmp;
using Darkraise.IO;

namespace Darkraise.Imaging.Metadata.Containers;

// One marker segment before the first SOS: its marker, the offset of its 0xFF and its length field's value.
internal readonly record struct JpegSegment(byte Marker, long Offset, int Length)
{
    public long BodyOffset => Offset + 4;

    public int BodyLength => Length - 2;

    public long End => Offset + 2 + Length;
}

// The JPEG walk: every segment before the first SOS (or EOI), the MPF APP2 when there is one, and where the walk ended.
internal sealed record JpegScan(IReadOnlyList<JpegSegment> Segments, JpegSegment? Mpf, long ScanStart);

// JPEG (spec §4): the first EXIF APP1, the first standard XMP APP1 and its extended-XMP APP1 chunks, the APP2 ICC
// chunks assembled by sequence, every Photoshop 3.0 APP13 joined into one resource block, and the MPF APP2; the walk
// stops at the first SOS.
internal sealed class JpegContainer : IMetadataContainer
{
    private const int IccHeader = 14;
    private const int MaxSegmentBody = 65_533;
    private const int MaxIccChunk = MaxSegmentBody - IccHeader;
    private const int MaxIrbChunk = MaxSegmentBody - 14;
    private const int CopyBuffer = 81_920;
    private const ushort IptcResource = 0x0404;
    private const ushort IptcDigestResource = 0x0425;
    private const ushort MpEntryTag = 0xB002;

    private static readonly MetadataKinds[] NewOrder =
    [
        MetadataKinds.Exif,
        MetadataKinds.Xmp,
        MetadataKinds.Icc,
        MetadataKinds.Iptc,
    ];

    private static ReadOnlySpan<byte> ExifSignature => "Exif\0\0"u8;
    private static ReadOnlySpan<byte> XmpSignature => "http://ns.adobe.com/xap/1.0/\0"u8;
    private static ReadOnlySpan<byte> ExtendedXmpSignature => "http://ns.adobe.com/xmp/extension/\0"u8;
    private static ReadOnlySpan<byte> IccSignature => "ICC_PROFILE\0"u8;
    private static ReadOnlySpan<byte> MpfSignature => "MPF\0"u8;
    private static ReadOnlySpan<byte> PhotoshopSignature => "Photoshop 3.0\0"u8;

    public string Id => "jpeg";

    public ContainerScan Read(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken)
    {
        var collector = new BlockCollector(source, options, cancellationToken);
        var scan = Collect(source, 0, source.Length, collector, options, cancellationToken);
        return collector.Scan(Id, scan);
    }

    // Walks the JPEG that occupies [start, end) of the source (a whole file, or a raw's embedded JPEG) and adds its
    // blocks to the collector; every offset stays absolute in the source.
    internal static JpegScan Collect(
        IByteSource source,
        long start,
        long end,
        BlockCollector collector,
        MetadataReadOptions options,
        CancellationToken cancellationToken
    )
    {
        Span<byte> soi = stackalloc byte[2];
        if (end - start < 2 || source.ReadAt(start, soi) != 2 || soi[0] != 0xFF || soi[1] != 0xD8)
        {
            throw new MalformedFileException($"The JPEG at {start} has no SOI marker.");
        }

        var (segments, scanStart) = Walk(source, start, end, options, collector, cancellationToken);
        JpegSegment? mpf = null;
        JpegSegment? xmp = null;
        bool exifSeen = false;
        var extended = new List<(long Offset, ReadOnlyMemory<byte> Data)>();
        var icc = new List<JpegSegment>();
        var photoshop = new List<JpegSegment>();
        Span<byte> prefix = stackalloc byte[ExtendedXmpSignature.Length];
        foreach (var segment in segments)
        {
            if (segment.Marker is not (0xE1 or 0xE2 or 0xED))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var head = prefix[..source.ReadAt(segment.BodyOffset, prefix[..Math.Min(prefix.Length, segment.BodyLength)])];
            switch (segment.Marker)
            {
                case 0xE1 when head.StartsWith(ExifSignature):
                    if (!exifSeen)
                    {
                        exifSeen = true;
                        collector.Locate(MetadataKinds.Exif, segment.Offset, segment.End - segment.Offset);
                        long length = segment.BodyLength - ExifSignature.Length;
                        if (collector.Admit(MetadataWarningKind.Exif, length, segment.Offset))
                        {
                            collector.AddExif(segment.BodyOffset + ExifSignature.Length, length, segment.Offset);
                        }
                    }

                    break;
                case 0xE1 when head.StartsWith(XmpSignature):
                    if (xmp is null)
                    {
                        xmp = segment;
                        collector.Locate(MetadataKinds.Xmp, segment.Offset, segment.End - segment.Offset);
                    }

                    break;
                case 0xE1 when head.StartsWith(ExtendedXmpSignature):
                    collector.Locate(MetadataKinds.Xmp, segment.Offset, segment.End - segment.Offset);
                    long chunk = segment.BodyLength - ExtendedXmpSignature.Length;
                    if (collector.Admit(MetadataWarningKind.Xmp, chunk, segment.Offset))
                    {
                        extended.Add((segment.Offset, collector.Read(segment.BodyOffset + ExtendedXmpSignature.Length, chunk)));
                    }

                    break;
                case 0xE2 when segment.BodyLength >= IccHeader && head.StartsWith(IccSignature):
                    collector.Locate(MetadataKinds.Icc, segment.Offset, segment.End - segment.Offset);
                    icc.Add(segment);
                    break;
                case 0xE2 when mpf is null && head.StartsWith(MpfSignature):
                    mpf = segment;
                    break;
                case 0xED when head.StartsWith(PhotoshopSignature):
                    collector.Locate(MetadataKinds.Iptc, segment.Offset, segment.End - segment.Offset);
                    photoshop.Add(segment);
                    break;
            }
        }

        if (xmp is { } main)
        {
            long length = main.BodyLength - XmpSignature.Length;
            if (collector.Admit(MetadataWarningKind.Xmp, length, main.Offset))
            {
                collector.AddXmp(collector.Read(main.BodyOffset + XmpSignature.Length, length), extended, main.Offset);
            }
        }

        if (icc.Count > 0)
        {
            AssembleIcc(collector, icc);
        }

        if (photoshop.Count > 0)
        {
            JoinPhotoshop(collector, photoshop);
        }

        return new JpegScan(segments, mpf, scanStart);
    }

    // The first picture takes the edit; the pictures behind it take what removes a block or the position, each keeping its
    // length where it can, because an index in the first picture's XMP may name it.
    public MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        // Every segment is built and checked before the first byte is written.
        var source = scan.Source;
        var walk = (JpegScan)scan.State!;
        var first = Change(scan, 0, edit, options, warnings, cancellationToken);
        var others = new List<Picture>();
        if (edit.ForOtherPictures() is { } removals)
        {
            foreach (var (start, picture) in OtherPictures(source, walk, options, warnings, cancellationToken))
            {
                var resolved = MetadataWriter.Resolve(picture, removals, options, cancellationToken);
                RewriteCopy.WarnReplaced(picture, resolved, warnings);
                var changed = Change(picture, start, resolved, options, warnings, cancellationToken);
                if (changed.IsChanged)
                {
                    if (changed.Delta < 0)
                    {
                        // Fill bytes before the next marker (T.81 B.1.1.2).
                        byte[] fill = new byte[-changed.Delta];
                        fill.AsSpan().Fill(0xFF);
                        changed.Pieces.Add(new Piece(-1, fill.Length, fill));
                    }

                    others.Add(changed);
                }
            }
        }

        var pieces = first.Pieces;
        if (first.MpfPiece >= 0)
        {
            var piece = pieces[first.MpfPiece];
            long stored = walk.Mpf!.Value.Offset;
            long gap = stored - piece.From;
            byte[] bytes = ReadRange(source, piece.From, piece.Length, cancellationToken);
            byte[] patched = (byte[])bytes.Clone();
            try
            {
                UpdateMpf(patched.AsSpan((int)gap), stored, first.Delta, first.MpfAt + gap - stored, others);
                bytes = patched;
            }
            catch (MalformedFileException e)
            {
                // A malformed MPF segment points at nothing the edit can follow: it is kept as stored, as the read
                // keeps it, rather than failing every edit of the file.
                warnings.Add(
                    new MetadataWarning(
                        MetadataWarningKind.Container,
                        stored,
                        e.GetType().Name,
                        $"The MPF segment is kept as stored, its entries not moved: {e.Message}"
                    )
                );
            }

            pieces[first.MpfPiece] = new Piece(-1, bytes.Length, bytes);
        }

        long copied = first.Tail;
        foreach (var other in others)
        {
            pieces.Add(new Piece(copied, other.Start + 2 - copied, null));
            pieces.AddRange(other.Pieces);
            copied = other.Tail;
        }

        pieces.Add(new Piece(copied, source.Length - copied, null));
        output.Write([0xFF, 0xD8]);
        foreach (var piece in pieces)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (piece.Bytes is { } bytes)
            {
                output.Write(bytes);
            }
            else
            {
                Copy(source, piece.From, piece.Length, output, cancellationToken);
            }
        }

        return first.Outcome;
    }

    // One picture's segments after an edit: the output between its SOI and Tail, the source offset behind its last
    // segment. MpfPiece is the piece that holds its MPF segment, or -1, and MpfAt where that piece starts in the output.
    private sealed record Picture(long Start, long Tail, List<Piece> Pieces, int MpfPiece, long MpfAt, MakerNoteOutcome? Outcome)
    {
        public bool IsChanged => Pieces.Any(p => p.Bytes is not null) || Delta != 0;

        public long Delta => Pieces.Sum(p => p.Length) - (Tail - Start - 2);
    }

    private static Picture Change(
        ContainerScan scan,
        long start,
        ResolvedEdit edit,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        var source = scan.Source;
        var walk = (JpegScan)scan.State!;
        var kinds = new Dictionary<long, MetadataKinds>();
        foreach (var block in scan.Blocks)
        {
            kinds.TryAdd(block.Offset, block.Kind);
        }

        // The read takes the first EXIF and standard XMP APP1 only; a later one of either is that kind too, so an edit
        // replacing or removing the kind drops it rather than leaving stale metadata behind.
        Span<byte> head = stackalloc byte[XmpSignature.Length];
        foreach (var segment in walk.Segments)
        {
            if (segment.Marker != 0xE1 || kinds.ContainsKey(segment.Offset))
            {
                continue;
            }

            var read = head[..source.ReadAt(segment.BodyOffset, head[..Math.Min(head.Length, segment.BodyLength)])];
            if (read.StartsWith(ExifSignature))
            {
                kinds[segment.Offset] = MetadataKinds.Exif;
            }
            else if (read.StartsWith(XmpSignature))
            {
                kinds[segment.Offset] = MetadataKinds.Xmp;
            }
        }

        MakerNoteOutcome? outcome = null;
        var replacements = new Dictionary<MetadataKinds, List<byte[]>>();
        if (edit.Exif.Action != BlockAction.Keep || edit.Thumbnail.Action != BlockAction.Keep)
        {
            (replacements[MetadataKinds.Exif], outcome) = ExifSegments(scan.Set.Exif, edit, source, warnings);
        }

        if (edit.Xmp.Action != BlockAction.Keep)
        {
            replacements[MetadataKinds.Xmp] = XmpSegments(edit.Xmp);
        }

        if (edit.Icc.Action != BlockAction.Keep)
        {
            replacements[MetadataKinds.Icc] = IccSegments(edit.Icc);
        }

        if (edit.Iptc.Action != BlockAction.Keep)
        {
            var photoshop = walk.Segments.Where(s => kinds.GetValueOrDefault(s.Offset) == MetadataKinds.Iptc).ToList();
            replacements[MetadataKinds.Iptc] = IptcSegments(source, photoshop, edit.Iptc, options, warnings, cancellationToken);
        }

        var located = scan.ReadOffsets();
        var dropped = kinds.Where(k => edit.DropsUnread(k.Value, k.Key, located)).Select(k => k.Key).ToHashSet();
        var pieces = Assemble(walk, kinds, replacements, dropped, start, out long tail, out int mpfPiece, out long mpfAt);
        return new Picture(start, tail, pieces, mpfPiece, mpfAt, outcome);
    }

    // The JPEGs behind the first one: those its MPF index names, and those that start where the picture before them ends,
    // which files without an index hold too (a gain or depth map). An entry that names no picture is a warning.
    private static List<(long Start, ContainerScan Scan)> OtherPictures(
        IByteSource source,
        JpegScan walk,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        var named = IndexedPictures(source, walk.Mpf, cancellationToken);
        var starts = new SortedSet<long>(named.Where(s => StartsPicture(source, s)));
        var found = new List<(long Start, ContainerScan Scan)>();
        var read = new MetadataReadOptions { Limits = options.Limits };
        long searched = walk.ScanStart;
        while (true)
        {
            starts.RemoveWhere(s => s < searched);
            if (PictureEnd(source, searched, cancellationToken) is { } end && StartsPicture(source, end))
            {
                starts.Add(end);
            }

            if (starts.Count == 0)
            {
                break;
            }

            long start = starts.Min;

            if (found.Count >= options.Limits.MaxItems)
            {
                throw new ImageLimitExceededException(
                    $"The JPEG file holds more than {options.Limits.MaxItems} pictures, over the MaxItems limit."
                );
            }

            var collector = new BlockCollector(source, read, cancellationToken);
            var picture = Collect(source, start, source.Length, collector, read, cancellationToken);
            if (collector.HasContainerWarning)
            {
                throw new MalformedFileException(
                    $"The segments of the picture at {start}, behind the first one, break, so what the edit removes may stay in it: {collector.Warnings[^1].Message}"
                );
            }

            found.Add((start, collector.Scan("jpeg", picture)));
            searched = picture.ScanStart;
        }

        foreach (long missing in named.Except(found.Select(f => f.Start)))
        {
            warnings.Add(
                new MetadataWarning(
                    MetadataWarningKind.Container,
                    walk.Mpf!.Value.Offset,
                    nameof(MalformedFileException),
                    $"The MPF index names a picture at {missing}, where none starts, so no metadata is removed there."
                )
            );
        }

        return found;
    }

    private static bool StartsPicture(IByteSource source, long offset)
    {
        Span<byte> soi = stackalloc byte[2];
        return source.ReadAt(offset, soi) == 2 && soi[0] == 0xFF && soi[1] == 0xD8;
    }

    // The offset behind the EOI marker of the picture whose first SOS is at position, or of the SOI that cuts it off;
    // null when the data ends or breaks first.
    private static long? PictureEnd(IByteSource source, long position, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[CopyBuffer];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = source.ReadAt(position, buffer);
            int at = 0;
            while (at < read)
            {
                int marker = buffer.AsSpan(at, read - at).IndexOf((byte)0xFF);
                at = marker < 0 ? read : at + marker;
                if (at + 4 > read)
                {
                    break;
                }

                switch (buffer[at + 1])
                {
                    case 0xFF:
                        at++;
                        break;
                    case 0xD8:
                        return position + at;
                    case 0xD9:
                        return position + at + 2;
                    case 0x00 or 0x01 or (>= 0xD0 and <= 0xD7):
                        at += 2;
                        break;
                    default:
                        int length = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(at + 2));
                        if (length < 2)
                        {
                            return null;
                        }

                        at += 2 + length;
                        break;
                }
            }

            if (at == 0)
            {
                return read >= 2 && buffer[0] == 0xFF && buffer[1] == 0xD9 ? position + 2 : null;
            }

            position += at;
        }
    }

    // One element of the output after SOI: a source range [From, From + Length) or new bytes.
    private readonly record struct Piece(long From, long Length, byte[]? Bytes);

    // The output of the picture that starts at start, from behind its SOI to tail, the end of its last segment: each
    // segment with the fill bytes before it, a replaced kind's new segments at its first old segment's place and the old
    // ones dropped, a new kind's segments after the leading APP0 and EXIF segments in the order EXIF, XMP, ICC, IPTC.
    private static List<Piece> Assemble(
        JpegScan walk,
        Dictionary<long, MetadataKinds> kinds,
        Dictionary<MetadataKinds, List<byte[]>> replacements,
        HashSet<long> dropped,
        long start,
        out long tail,
        out int mpfPiece,
        out long mpfAt
    )
    {
        var present = new HashSet<MetadataKinds>(kinds.Values);
        var pieces = new List<Piece>();
        var placed = new HashSet<MetadataKinds>();
        mpfPiece = -1;
        mpfAt = 0;
        long written = start + 2;
        void Add(Piece piece)
        {
            pieces.Add(piece);
            written += piece.Length;
        }

        void Place(MetadataKinds kind)
        {
            if (placed.Add(kind))
            {
                foreach (byte[] segment in replacements[kind])
                {
                    Add(new Piece(-1, segment.Length, segment));
                }
            }
        }

        int insertAt = 0;
        while (
            insertAt < walk.Segments.Count
            && (
                walk.Segments[insertAt].Marker == 0xE0
                || kinds.GetValueOrDefault(walk.Segments[insertAt].Offset) == MetadataKinds.Exif
            )
        )
        {
            insertAt++;
        }

        long end = start + 2;
        for (int i = 0; i <= walk.Segments.Count; i++)
        {
            if (i == insertAt)
            {
                foreach (var added in NewOrder)
                {
                    if (replacements.ContainsKey(added) && !present.Contains(added))
                    {
                        Place(added);
                    }
                }
            }

            if (i == walk.Segments.Count)
            {
                break;
            }

            var segment = walk.Segments[i];
            if (kinds.TryGetValue(segment.Offset, out var kind) && replacements.ContainsKey(kind))
            {
                Place(kind);
            }
            else if (!dropped.Contains(segment.Offset))
            {
                if (walk.Mpf is { } mpf && mpf.Offset == segment.Offset)
                {
                    mpfPiece = pieces.Count;
                    mpfAt = written;
                }

                Add(new Piece(end, segment.End - end, null));
            }

            end = segment.End;
        }

        tail = end;
        return pieces;
    }

    // The EXIF APP1, or none: the edited block (or the source's for a thumbnail edit alone) laid out with its base
    // kept, IFD1 removed, or given the new thumbnail after the layout.
    private static (List<byte[]> Segments, MakerNoteOutcome? Outcome) ExifSegments(
        ExifData? stored,
        ResolvedEdit edit,
        IByteSource source,
        List<MetadataWarning> warnings
    )
    {
        var exif = edit.Exif.Action switch
        {
            BlockAction.Replace => edit.Exif.Value,
            BlockAction.Remove => null,
            _ => stored,
        };
        byte[]? thumbnail = edit.Thumbnail.Action == BlockAction.Replace ? edit.Thumbnail.Value : null;
        if (edit.Thumbnail.Action == BlockAction.Remove && exif?.Ifd1 is not null)
        {
            exif = new ExifData(
                exif.ByteOrder,
                exif.Ifd0,
                null,
                exif.ExifIfd,
                exif.Gps,
                exif.Interop,
                exif.SubIfds,
                exif.MakerNote,
                exif.IsIncomplete,
                exif.Origin
            );
        }
        else if (thumbnail is not null)
        {
            exif = WithThumbnailEntries(exif ?? new ExifData(ExifByteOrder.BigEndian, ExifDirectory.Empty), thumbnail.Length);
        }

        if (exif is null)
        {
            return ([], null);
        }

        var (block, outcome) = ExifLayout.Write(exif, ExifLayoutMode.KeepBase, source, warnings);
        if (thumbnail is not null)
        {
            block = AppendThumbnail(block, thumbnail);
        }

        if (block.Length > MaxSegmentBody - ExifSignature.Length)
        {
            throw new ImageLimitExceededException(
                $"The EXIF block takes {block.Length} bytes, more than the {MaxSegmentBody - ExifSignature.Length} one JPEG APP1 segment holds."
            );
        }

        return ([Segment(0xE1, ExifSignature, block)], outcome);
    }

    // IFD1 naming a JPEG thumbnail of the length; the offset is a placeholder AppendThumbnail fills. A new IFD1 gets
    // the resolution tags EXIF requires of it; strip tags of an old uncompressed thumbnail are dropped.
    private static ExifData WithThumbnailEntries(ExifData exif, int length)
    {
        bool created = exif.Ifd1 is null;
        exif = exif.Without(ExifIfdKind.Ifd1, ExifTags.StripOffsets).Without(ExifIfdKind.Ifd1, ExifTags.StripByteCounts);
        exif = exif.With(ExifIfdKind.Ifd1, ExifEntry.Create(ExifTags.Compression, 3, 1, [0, 6]))
            .With(ExifIfdKind.Ifd1, ExifEntry.Create(ExifTags.JpegInterchangeFormat, 4, 1, new byte[4]))
            .With(ExifIfdKind.Ifd1, ExifEntry.Create(ExifTags.JpegInterchangeFormatLength, 4, 1, BigEndian32((uint)length)));
        if (created)
        {
            byte[] dpi = [0, 0, 0, 72, 0, 0, 0, 1];
            exif = exif.With(ExifIfdKind.Ifd1, ExifEntry.Create(ExifTags.XResolution, 5, 1, dpi))
                .With(ExifIfdKind.Ifd1, ExifEntry.Create(ExifTags.YResolution, 5, 1, dpi))
                .With(ExifIfdKind.Ifd1, ExifEntry.Create(ExifTags.ResolutionUnit, 3, 1, [0, 2]));
        }

        return exif;
    }

    // The block with the thumbnail appended word-aligned and IFD1's JPEGInterchangeFormat pointing at it.
    private static byte[] AppendThumbnail(byte[] block, byte[] thumbnail)
    {
        int at = (block.Length + 1) & ~1;
        var grown = new byte[at + thumbnail.Length];
        block.CopyTo(grown, 0);
        thumbnail.CopyTo(grown, at);
        bool little = grown[0] == (byte)'I';
        int R16(int i) =>
            little
                ? BinaryPrimitives.ReadUInt16LittleEndian(grown.AsSpan(i))
                : BinaryPrimitives.ReadUInt16BigEndian(grown.AsSpan(i));
        int R32(int i) =>
            (int)(
                little
                    ? BinaryPrimitives.ReadUInt32LittleEndian(grown.AsSpan(i))
                    : BinaryPrimitives.ReadUInt32BigEndian(grown.AsSpan(i))
            );
        int ifd0 = R32(4);
        int ifd1 = R32(ifd0 + 2 + (12 * R16(ifd0)));
        for (int i = 0; i < R16(ifd1); i++)
        {
            int entry = ifd1 + 2 + (12 * i);
            if (R16(entry) == ExifTags.JpegInterchangeFormat)
            {
                if (little)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(grown.AsSpan(entry + 8), (uint)at);
                }
                else
                {
                    BinaryPrimitives.WriteUInt32BigEndian(grown.AsSpan(entry + 8), (uint)at);
                }

                return grown;
            }
        }

        throw new InvalidOperationException("The laid-out IFD1 has no JPEGInterchangeFormat entry.");
    }

    // The main XMP APP1 and its extended-XMP APP1 chunks, or none.
    private static List<byte[]> XmpSegments(BlockChange<XmpPacket> change)
    {
        if (change.Action == BlockAction.Remove)
        {
            return [];
        }

        var (main, chunks, _) = ExtendedXmp.Split(change.Value!);
        if (main.Length > ExtendedXmp.MaxMainBytes)
        {
            throw new ImageLimitExceededException(
                $"The main XMP packet takes {main.Length} bytes after moving every property it can to extended XMP, more than the {ExtendedXmp.MaxMainBytes} one JPEG APP1 segment holds."
            );
        }

        List<byte[]> segments = [Segment(0xE1, XmpSignature, main)];
        segments.AddRange(chunks.Select(chunk => Segment(0xE1, ExtendedXmpSignature, chunk)));
        return segments;
    }

    // The profile in APP2 chunks of at most 65,519 bytes, each numbered and counted (at most 255), or none.
    private static List<byte[]> IccSegments(BlockChange<byte[]> change)
    {
        if (change.Action == BlockAction.Remove || change.Value!.Length == 0)
        {
            return [];
        }

        byte[] profile = change.Value;
        int count = (int)((profile.LongLength + MaxIccChunk - 1) / MaxIccChunk);
        if (count > 255)
        {
            throw new ImageLimitExceededException(
                $"The ICC profile takes {profile.Length} bytes, {count} JPEG APP2 chunks; at most 255 chunks can be counted."
            );
        }

        var segments = new List<byte[]>(count);
        for (int i = 0; i < count; i++)
        {
            var data = profile.AsSpan(i * MaxIccChunk, Math.Min(MaxIccChunk, profile.Length - (i * MaxIccChunk)));
            byte[] chunk = new byte[2 + data.Length];
            chunk[0] = (byte)(i + 1);
            chunk[1] = (byte)count;
            data.CopyTo(chunk.AsSpan(2));
            segments.Add(Segment(0xE2, IccSignature, chunk));
        }

        return segments;
    }

    // The source's image resource block with the IPTC resource (0x0404) and its digest (0x0425) replaced or removed,
    // every other resource kept, split across APP13 segments; none when no resource is left. A resource block that
    // does not parse (an edit may only replace or remove it) is not carried, with a warning.
    private static List<byte[]> IptcSegments(
        IByteSource source,
        List<JpegSegment> photoshop,
        BlockChange<IptcData> change,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        var irb = IrbBlock.Parse([]);
        long total = photoshop.Sum(s => (long)(s.BodyLength - PhotoshopSignature.Length));
        if (photoshop.Count > 0 && total > options.Limits.MaxBlockBytes)
        {
            Dropped(
                $"they take {total} bytes, past MaxBlockBytes ({options.Limits.MaxBlockBytes})",
                nameof(ImageLimitExceededException)
            );
        }
        else if (photoshop.Count > 0)
        {
            byte[] joined = new byte[total];
            int at = 0;
            foreach (var segment in photoshop)
            {
                int length = segment.BodyLength - PhotoshopSignature.Length;
                ReadRange(source, segment.BodyOffset + PhotoshopSignature.Length, length, cancellationToken).CopyTo(joined, at);
                at += length;
            }

            try
            {
                irb = IrbBlock.Parse(joined);
            }
            catch (MalformedFileException e)
            {
                Dropped(e.Message, nameof(MalformedFileException));
            }
        }

        irb = irb.Without(IptcResource).Without(IptcDigestResource);
        if (change.Action == BlockAction.Replace)
        {
            byte[] iim = change.Value!.ToBytes();
            irb = irb.With(IptcResource, iim).With(IptcDigestResource, IrbBlock.Digest(iim));
        }

        byte[] bytes = irb.ToBytes();
        var segments = new List<byte[]>();
        for (int offset = 0; offset < bytes.Length; offset += MaxIrbChunk)
        {
            segments.Add(Segment(0xED, PhotoshopSignature, bytes.AsSpan(offset, Math.Min(MaxIrbChunk, bytes.Length - offset))));
        }

        return segments;

        void Dropped(string reason, string cause) =>
            warnings.Add(
                new MetadataWarning(
                    MetadataWarningKind.Iptc,
                    photoshop[0].Offset,
                    cause,
                    $"The Photoshop resources (APP13) hold the IPTC block and do not read, so the edit replacing or removing IPTC drops them: {reason}"
                )
            );
    }

    // Where the pictures start that the MPF index names, the first one apart; none when the index is malformed.
    private static List<long> IndexedPictures(IByteSource source, JpegSegment? mpf, CancellationToken cancellationToken)
    {
        var starts = new List<long>();
        if (mpf is not { } segment)
        {
            return starts;
        }

        int skip = MpfSignature.Length;
        byte[] tiff = ReadRange(source, segment.BodyOffset + skip, segment.BodyLength - skip, cancellationToken);
        try
        {
            var (little, at, count) = MpEntries(tiff, segment.Offset);
            for (int k = 1; k < count; k++)
            {
                if (U32(tiff.AsSpan(at + (16 * k) + 8), little) is not 0 and var offset)
                {
                    starts.Add(segment.BodyOffset + skip + offset);
                }
            }
        }
        catch (MalformedFileException)
        {
            // Rewrite warns of it where it updates the index.
        }

        return starts;
    }

    // The MPF segment's MP entries after the first picture changed by delta bytes, the MP header moved by moved and the
    // others changed: a picture's size grows by its own change, its offset (from the MP header) by those before it.
    private static void UpdateMpf(Span<byte> segment, long offset, long delta, long moved, List<Picture> others)
    {
        int skip = 4 + MpfSignature.Length;
        var tiff = segment[skip..];
        var (little, at, count) = MpEntries(tiff, offset);
        void W32(Span<byte> at, long value)
        {
            if (value is < 0 or > uint.MaxValue)
            {
                throw new ImageLimitExceededException($"An MP entry of the MPF segment at {offset} would point past 32 bits.");
            }

            if (little)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(at, (uint)value);
            }
            else
            {
                BinaryPrimitives.WriteUInt32BigEndian(at, (uint)value);
            }
        }

        for (int k = 0; k < count; k++)
        {
            var mp = tiff[(at + (16 * k))..];
            long size = U32(mp[4..], little),
                from = U32(mp[8..], little);
            if (k == 0)
            {
                W32(mp[4..], size + delta);
            }
            else if (from != 0)
            {
                long start = offset + skip + from;
                W32(mp[4..], size + others.Where(o => o.Start == start).Sum(o => o.Delta));
                W32(mp[8..], from + delta - moved + others.Where(o => o.Start < start).Sum(o => o.Delta));
            }
        }
    }

    // The byte order of the MP header, and where in it the MP entries are and how many; no entry when it holds no index.
    private static (bool Little, int At, int Count) MpEntries(ReadOnlySpan<byte> tiff, long offset)
    {
        if (tiff.Length < 8 || !(tiff.StartsWith("II*\0"u8) || tiff.StartsWith("MM\0*"u8)))
        {
            throw new MalformedFileException($"The MPF segment at {offset} has no MP header.");
        }

        bool little = tiff[0] == (byte)'I';
        long ifd = U32(tiff[4..], little);
        if (ifd + 2 > tiff.Length || ifd + 2 + (12L * U16(tiff[(int)ifd..], little)) > tiff.Length)
        {
            throw new MalformedFileException($"The MP index IFD of the MPF segment at {offset} lies outside the segment.");
        }

        for (int i = 0; i < U16(tiff[(int)ifd..], little); i++)
        {
            var entry = tiff[((int)ifd + 2 + (12 * i))..];
            if (U16(entry, little) != MpEntryTag)
            {
                continue;
            }

            long size = U32(entry[4..], little);
            long values = size <= 4 ? ifd + 2 + (12 * i) + 8 : U32(entry[8..], little);
            if (size % 16 != 0 || values + size > tiff.Length)
            {
                throw new MalformedFileException($"The MP entries of the MPF segment at {offset} lie outside the segment.");
            }

            return (little, (int)values, (int)(size / 16));
        }

        return (little, 0, 0);
    }

    private static uint U32(ReadOnlySpan<byte> at, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(at) : BinaryPrimitives.ReadUInt32BigEndian(at);

    private static ushort U16(ReadOnlySpan<byte> at, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(at) : BinaryPrimitives.ReadUInt16BigEndian(at);

    private static byte[] Segment(byte marker, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> data)
    {
        int length = 2 + signature.Length + data.Length;
        byte[] segment = new byte[2 + length];
        segment[0] = 0xFF;
        segment[1] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), checked((ushort)length));
        signature.CopyTo(segment.AsSpan(4));
        data.CopyTo(segment.AsSpan(4 + signature.Length));
        return segment;
    }

    private static byte[] BigEndian32(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] ReadRange(IByteSource source, long offset, long length, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = new byte[length];
        if (source.ReadAt(offset, bytes) != bytes.Length)
        {
            throw new MalformedFileException($"The source ends inside the {length} bytes at {offset}.");
        }

        return bytes;
    }

    private static void Copy(IByteSource source, long offset, long length, Stream output, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[(int)Math.Min(length, CopyBuffer)];
        while (length > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int n = source.ReadAt(offset, buffer.AsSpan(0, (int)Math.Min(length, buffer.Length)));
            if (n == 0)
            {
                throw new MalformedFileException($"The source ends at {offset}, inside the image data being copied.");
            }

            output.Write(buffer, 0, n);
            offset += n;
            length -= n;
        }
    }

    // The segments up to the first SOS or EOI. A broken segment ends the walk with a Container warning (lenient).
    private static (List<JpegSegment> Segments, long ScanStart) Walk(
        IByteSource source,
        long start,
        long end,
        MetadataReadOptions options,
        BlockCollector collector,
        CancellationToken cancellationToken
    )
    {
        var segments = new List<JpegSegment>();
        Span<byte> header = stackalloc byte[4];
        long position = start + 2;
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (position + 2 > end || source.ReadAt(position, header[..2]) != 2)
                {
                    throw new MalformedFileException($"The JPEG ends at {position} before its first SOS marker.");
                }

                if (header[0] != 0xFF)
                {
                    throw new MalformedFileException($"The JPEG has no marker at {position}.");
                }

                // Fill bytes: any number of 0xFF before the marker code.
                long marker = position;
                while (header[1] == 0xFF)
                {
                    position++;
                    if (position + 2 > end || source.ReadAt(position, header[..2]) != 2)
                    {
                        throw new MalformedFileException($"The JPEG ends at {position} inside a marker.");
                    }
                }

                byte code = header[1];
                if (code is 0xDA or 0xD9)
                {
                    return (segments, marker);
                }

                if (code is 0x01 or (>= 0xD0 and <= 0xD7))
                {
                    position += 2;
                    continue;
                }

                if (source.ReadAt(position + 2, header[2..]) != 2)
                {
                    throw new MalformedFileException($"The JPEG segment 0x{code:X2} at {marker} ends inside its length.");
                }

                int length = BinaryPrimitives.ReadUInt16BigEndian(header[2..]);
                if (length < 2 || position + 2 + length > end)
                {
                    throw new MalformedFileException(
                        $"The JPEG segment 0x{code:X2} at {marker} declares {length} bytes, past the end of the file."
                    );
                }

                if (segments.Count >= options.Limits.MaxBoxes)
                {
                    throw new ImageLimitExceededException(
                        $"The JPEG holds more than {options.Limits.MaxBoxes} segments before its image data, over the MaxBoxes limit."
                    );
                }

                segments.Add(new JpegSegment(code, position, length));
                position += 2 + length;
            }
        }
        catch (MalformedFileException e)
        {
            collector.ContainerFailure(position, e);
            return (segments, position);
        }
    }

    // ICC chunks by sequence (as jdicc.c's jpeg_read_icc_profile): one count for all, every sequence 1..count once.
    private static void AssembleIcc(BlockCollector collector, List<JpegSegment> segments)
    {
        long offset = segments[0].Offset;
        Span<byte> marker = stackalloc byte[2];
        var chunks = new JpegSegment?[256];
        int count = 0;
        long total = 0;
        try
        {
            foreach (var segment in segments)
            {
                collector.Read(segment.BodyOffset + IccSignature.Length, 2).CopyTo(marker);
                int sequence = marker[0];
                if (count == 0)
                {
                    count = marker[1];
                }

                if (marker[1] == 0 || marker[1] != count || sequence == 0 || sequence > count || chunks[sequence] is not null)
                {
                    throw new MalformedFileException(
                        $"The ICC chunk at {segment.Offset} is chunk {sequence} of {marker[1]}, which does not fit the other chunks."
                    );
                }

                chunks[sequence] = segment;
                total += segment.BodyLength - IccHeader;
            }

            if (segments.Count != count)
            {
                throw new MalformedFileException($"The ICC profile at {offset} has {segments.Count} of its {count} chunks.");
            }
        }
        catch (MalformedFileException e)
        {
            collector.Fail(MetadataWarningKind.Icc, offset, e);
            return;
        }

        if (!collector.Admit(MetadataWarningKind.Icc, total, offset))
        {
            return;
        }

        byte[] profile = new byte[total];
        int at = 0;
        for (int sequence = 1; sequence <= count; sequence++)
        {
            var chunk = chunks[sequence]!.Value;
            byte[] data = collector.Read(chunk.BodyOffset + IccHeader, chunk.BodyLength - IccHeader);
            data.CopyTo(profile, at);
            at += data.Length;
        }

        collector.AddIcc(profile);
    }

    // Every Photoshop 3.0 APP13 body, joined in file order, is one image resource block.
    private static void JoinPhotoshop(BlockCollector collector, List<JpegSegment> segments)
    {
        long offset = segments[0].Offset;
        long total = segments.Sum(s => (long)(s.BodyLength - PhotoshopSignature.Length));
        if (!collector.Admit(MetadataWarningKind.Iptc, total, offset))
        {
            return;
        }

        byte[] irb = new byte[total];
        int at = 0;
        foreach (var segment in segments)
        {
            byte[] data = collector.Read(
                segment.BodyOffset + PhotoshopSignature.Length,
                segment.BodyLength - PhotoshopSignature.Length
            );
            data.CopyTo(irb, at);
            at += data.Length;
        }

        collector.AddIrb(irb, offset, standard: true);
    }
}
