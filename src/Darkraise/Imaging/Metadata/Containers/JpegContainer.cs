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
        var extended = new List<ReadOnlyMemory<byte>>();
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
                        extended.Add(collector.Read(segment.BodyOffset + ExtendedXmpSignature.Length, chunk));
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

    public MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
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

        // Every segment is built and checked before the first byte is written.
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

        var pieces = Assemble(walk, kinds, replacements, source.Length, out int mpfPiece, out long mpfAt);
        long delta = pieces.Sum(p => p.Length) + 2 - source.Length;
        if (mpfPiece >= 0)
        {
            var piece = pieces[mpfPiece];
            long gap = walk.Mpf!.Value.Offset - piece.From;
            byte[] bytes = ReadRange(source, piece.From, piece.Length, cancellationToken);
            byte[] patched = (byte[])bytes.Clone();
            try
            {
                UpdateMpf(patched.AsSpan((int)gap), walk.Mpf.Value.Offset, delta, mpfAt + gap - walk.Mpf.Value.Offset);
                bytes = patched;
            }
            catch (MalformedFileException e)
            {
                // A malformed MPF segment points at nothing the edit can follow: it is kept as stored, as the read
                // keeps it, rather than failing every edit of the file.
                warnings.Add(
                    new MetadataWarning(
                        MetadataWarningKind.Container,
                        walk.Mpf.Value.Offset,
                        e.GetType().Name,
                        $"The MPF segment is kept as stored, its entries not moved: {e.Message}"
                    )
                );
            }

            pieces[mpfPiece] = new Piece(-1, bytes.Length, bytes);
        }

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

        return outcome;
    }

    // One element of the output after SOI: a source range [From, From + Length) or new bytes.
    private readonly record struct Piece(long From, long Length, byte[]? Bytes);

    // The output after SOI: each segment with the fill bytes before it, a replaced kind's new segments at its first
    // old segment's place and the old ones dropped, a new kind's segments after the leading APP0 and EXIF segments in
    // the order EXIF, XMP, ICC, IPTC, then the rest of the file from the first SOS on.
    private static List<Piece> Assemble(
        JpegScan walk,
        Dictionary<long, MetadataKinds> kinds,
        Dictionary<MetadataKinds, List<byte[]>> replacements,
        long length,
        out int mpfPiece,
        out long mpfAt
    )
    {
        var present = new HashSet<MetadataKinds>(kinds.Values);
        var pieces = new List<Piece>();
        var placed = new HashSet<MetadataKinds>();
        mpfPiece = -1;
        mpfAt = 0;
        long written = 2;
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

        long end = 2;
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
            else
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

        Add(new Piece(end, length - end, null));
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

    // The MPF segment's MP entries after the primary image changed by delta bytes and the MP header moved by moved:
    // the primary's size grows by delta, every other image's offset (from the MP header) by delta - moved.
    private static void UpdateMpf(Span<byte> segment, long offset, long delta, long moved)
    {
        var tiff = segment[(4 + MpfSignature.Length)..];
        if (tiff.Length < 8 || !(tiff.StartsWith("II*\0"u8) || tiff.StartsWith("MM\0*"u8)))
        {
            throw new MalformedFileException($"The MPF segment at {offset} has no MP header.");
        }

        bool little = tiff[0] == (byte)'I';
        uint R32(ReadOnlySpan<byte> at) =>
            little ? BinaryPrimitives.ReadUInt32LittleEndian(at) : BinaryPrimitives.ReadUInt32BigEndian(at);
        ushort R16(ReadOnlySpan<byte> at) =>
            little ? BinaryPrimitives.ReadUInt16LittleEndian(at) : BinaryPrimitives.ReadUInt16BigEndian(at);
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

        long ifd = R32(tiff[4..]);
        if (ifd + 2 > tiff.Length || ifd + 2 + (12L * R16(tiff[(int)ifd..])) > tiff.Length)
        {
            throw new MalformedFileException($"The MP index IFD of the MPF segment at {offset} lies outside the segment.");
        }

        for (int i = 0; i < R16(tiff[(int)ifd..]); i++)
        {
            var entry = tiff[((int)ifd + 2 + (12 * i))..];
            if (R16(entry) != MpEntryTag)
            {
                continue;
            }

            long size = R32(entry[4..]);
            long values = size <= 4 ? ifd + 2 + (12 * i) + 8 : R32(entry[8..]);
            if (size % 16 != 0 || values + size > tiff.Length)
            {
                throw new MalformedFileException($"The MP entries of the MPF segment at {offset} lie outside the segment.");
            }

            for (int k = 0; k < size / 16; k++)
            {
                var mp = tiff[(int)(values + (16 * k))..];
                if (k == 0)
                {
                    W32(mp[4..], R32(mp[4..]) + delta);
                }
                else if (R32(mp[8..]) != 0)
                {
                    W32(mp[8..], R32(mp[8..]) + delta - moved);
                }
            }

            return;
        }
    }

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
