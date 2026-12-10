using System.Buffers.Binary;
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
    ) => throw new NotSupportedException("Rewriting JPEG metadata is not supported yet.");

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
