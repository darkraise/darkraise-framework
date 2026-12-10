using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Imaging.Metadata.Jxl;
using Darkraise.IO;

namespace Darkraise.Imaging.Metadata.Containers;

// One top-level box of a JPEG XL container.
internal readonly record struct JxlBox(uint Type, long Offset, long HeaderSize, long Size)
{
    public long PayloadOffset => Offset + HeaderSize;

    public long PayloadSize => Size - HeaderSize;
}

// The walk result: the boxes (none for a bare codestream) and the codestream header, null when it did not parse.
internal sealed record JxlScan(bool Bare, IReadOnlyList<JxlBox> Boxes, JxlHeaderInfo? Header);

// JPEG XL (spec §4): Exif (after its 4-byte TIFF-header offset), xml and brob-wrapped boxes, and the codestream header
// (orientation and the ICC stream) of a bare codestream, a jxlc box or the jxlp boxes joined. No frame is parsed: the
// header is decoded from a prefix of the codestream, grown only while the header runs past it.
internal sealed class JxlContainer : IMetadataContainer
{
    private const uint Exif = 0x45786966; // Exif
    private const uint Xml = 0x786D6C20; // xml
    private const uint Brob = 0x62726F62; // brob
    private const uint Jxlc = 0x6A786C63; // jxlc
    private const uint Jxlp = 0x6A786C70; // jxlp
    private const int FirstPrefix = 4096;

    private static ReadOnlySpan<byte> Signature =>
        [0, 0, 0, 12, (byte)'J', (byte)'X', (byte)'L', (byte)' ', 0x0D, 0x0A, 0x87, 0x0A];

    public string Id => "jxl";

    public ContainerScan Read(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken)
    {
        var collector = new BlockCollector(source, options, cancellationToken);
        Span<byte> start = stackalloc byte[12];
        int read = source.ReadAt(0, start);
        if (read >= 2 && start[0] == 0xFF && start[1] == 0x0A)
        {
            var header = ReadHeader(collector, options.Limits, [(0, source.Length)], 0, source.Length);
            SetOrientation(collector, header);
            return collector.Scan(Id, new JxlScan(true, [], header));
        }

        if (read < 12 || !start.SequenceEqual(Signature))
        {
            throw new MalformedFileException(
                "The JPEG XL file starts with neither a codestream nor the container signature box."
            );
        }

        var boxes = Walk(source, collector, options.Limits, cancellationToken);
        var parts = new List<(long Start, long Length)>();
        JxlBox? first = null;
        foreach (var box in boxes)
        {
            if (box.Type == Jxlc && parts.Count == 0)
            {
                parts.Add((box.PayloadOffset, box.PayloadSize));
                first = box;
                break;
            }

            if (box.Type == Jxlp && box.PayloadSize >= 4)
            {
                parts.Add((box.PayloadOffset + 4, box.PayloadSize - 4));
                first ??= box;
            }
        }

        JxlHeaderInfo? info = first is { } at ? ReadHeader(collector, options.Limits, parts, at.Offset, at.Size) : null;
        SetOrientation(collector, info);
        return collector.Scan(Id, new JxlScan(false, boxes, info));
    }

    public MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("Rewriting JPEG XL metadata is not supported yet.");

    // The boxes after the signature; a box that does not fit ends the walk with a Container warning in a lenient read.
    private static List<JxlBox> Walk(
        IByteSource source,
        BlockCollector collector,
        MetadataLimits limits,
        CancellationToken cancellationToken
    )
    {
        var boxes = new List<JxlBox>();
        Span<byte> header = stackalloc byte[16];
        long length = source.Length;
        long position = 12;
        while (position < length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (boxes.Count >= limits.MaxBoxes)
            {
                throw new ImageLimitExceededException(
                    $"The JPEG XL box at {position} would be box {boxes.Count + 1}, over the MaxBoxes limit of {limits.MaxBoxes}."
                );
            }

            JxlBox box;
            try
            {
                box = ReadBox(source, header, position, length);
            }
            catch (MalformedFileException e)
            {
                collector.ContainerFailure(position, e);
                break;
            }

            boxes.Add(box);
            Collect(collector, limits, box);
            position += box.Size;
        }

        return boxes;
    }

    private static JxlBox ReadBox(IByteSource source, Span<byte> header, long position, long length)
    {
        long available = length - position;
        if (available < 8 || source.ReadAt(position, header[..8]) != 8)
        {
            throw new MalformedFileException($"The JPEG XL box header at {position} needs 8 bytes, {available} available.");
        }

        long size = BinaryPrimitives.ReadUInt32BigEndian(header);
        uint type = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
        long headerSize = 8;
        if (size == 1)
        {
            if (available < 16 || source.ReadAt(position + 8, header[8..16]) != 8)
            {
                throw new MalformedFileException(
                    $"The JPEG XL box at {position} declares a 16-byte header, {available} available."
                );
            }

            ulong large = BinaryPrimitives.ReadUInt64BigEndian(header[8..]);
            size = large > long.MaxValue ? long.MaxValue : (long)large;
            headerSize = 16;
        }
        else if (size == 0)
        {
            size = available;
        }

        if (size < headerSize || size > available)
        {
            throw new MalformedFileException(
                $"The JPEG XL box at {position} declares {size} bytes, {available} available after a {headerSize}-byte header."
            );
        }

        return new JxlBox(type, position, headerSize, size);
    }

    private static void Collect(BlockCollector collector, MetadataLimits limits, JxlBox box)
    {
        switch (box.Type)
        {
            case Exif:
                collector.Locate(MetadataKinds.Exif, box.Offset, box.Size);
                try
                {
                    long skip = TiffHeaderOffset(
                        collector.Read(box.PayloadOffset, Math.Min(box.PayloadSize, 4)),
                        box.PayloadSize,
                        box.Offset
                    );
                    long length = box.PayloadSize - 4 - skip;
                    if (collector.Admit(MetadataWarningKind.Exif, length, box.Offset))
                    {
                        collector.AddExif(box.PayloadOffset + 4 + skip, length, box.Offset);
                    }
                }
                catch (MalformedFileException e)
                {
                    collector.Fail(MetadataWarningKind.Exif, box.Offset, e);
                }

                break;
            case Xml:
                collector.Locate(MetadataKinds.Xmp, box.Offset, box.Size);
                if (collector.Admit(MetadataWarningKind.Xmp, box.PayloadSize, box.Offset))
                {
                    collector.AddXmp(collector.Read(box.PayloadOffset, box.PayloadSize), box.Offset);
                }

                break;
            case Brob:
                CollectBrob(collector, limits, box);
                break;
        }
    }

    // A brob box holds the type of the box it stands for, then that box's payload compressed with Brotli.
    private static void CollectBrob(BlockCollector collector, MetadataLimits limits, JxlBox box)
    {
        if (box.PayloadSize < 4)
        {
            collector.ContainerFailure(
                box.Offset,
                new MalformedFileException($"The JPEG XL brob box at {box.Offset} has no inner box type.")
            );
            return;
        }

        uint inner = BinaryPrimitives.ReadUInt32BigEndian(collector.Read(box.PayloadOffset, 4));
        var kind = inner switch
        {
            Exif => MetadataWarningKind.Exif,
            Xml => MetadataWarningKind.Xmp,
            _ => (MetadataWarningKind?)null,
        };
        if (kind is not { } blockKind)
        {
            return;
        }

        collector.Locate(blockKind == MetadataWarningKind.Exif ? MetadataKinds.Exif : MetadataKinds.Xmp, box.Offset, box.Size);
        long compressed = box.PayloadSize - 4;
        if (!collector.Admit(blockKind, compressed, box.Offset))
        {
            return;
        }

        try
        {
            byte[] payload = Decompress(collector.Read(box.PayloadOffset + 4, compressed), blockKind, box.Offset, limits);
            if (!collector.Admit(blockKind, payload.Length, box.Offset))
            {
                return;
            }

            if (blockKind == MetadataWarningKind.Xmp)
            {
                collector.AddXmp(payload, box.Offset);
                return;
            }

            long skip = TiffHeaderOffset(payload, payload.Length, box.Offset);
            collector.AddExifBytes(payload[(int)(4 + skip)..], box.Offset, listThumbnails: false);
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException)
        {
            collector.Fail(blockKind, box.Offset, e);
        }
    }

    private static byte[] Decompress(byte[] compressed, MetadataWarningKind kind, long offset, MetadataLimits limits)
    {
        try
        {
            using var input = new MemoryStream(compressed, writable: false);
            using var brotli = new BrotliStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            byte[] buffer = new byte[16_384];
            int read;
            while ((read = brotli.Read(buffer)) > 0)
            {
                if (output.Length + read > limits.MaxBlockBytes)
                {
                    throw new ImageLimitExceededException(
                        $"The brob-wrapped {kind} block at {offset} decompresses past the MaxBlockBytes limit of {limits.MaxBlockBytes}."
                    );
                }

                output.Write(buffer, 0, read);
            }

            return output.ToArray();
        }
        catch (InvalidDataException e)
        {
            throw new MalformedFileException($"The brob-wrapped {kind} block at {offset} is not a valid Brotli stream.", e);
        }
    }

    // The 4-byte big-endian offset of the TIFF header after the offset field, as in a HEIF Exif item; head holds the
    // payload's first bytes and size its length.
    private static long TiffHeaderOffset(ReadOnlySpan<byte> head, long size, long offset)
    {
        if (size < 4 || head.Length < 4)
        {
            throw new MalformedFileException($"The JPEG XL Exif block at {offset} has no 4-byte TIFF header offset.");
        }

        uint skip = BinaryPrimitives.ReadUInt32BigEndian(head);
        return skip <= size - 4
            ? skip
            : throw new MalformedFileException(
                $"The JPEG XL Exif block at {offset} puts its TIFF header {skip} bytes in, past its {size} bytes."
            );
    }

    // The header's orientation replaces EXIF's; a header that did not read leaves EXIF's.
    private static void SetOrientation(BlockCollector collector, JxlHeaderInfo? header)
    {
        if (header is not null)
        {
            collector.SetOrientation(header.Orientation);
        }
    }

    // The header from a prefix of the codestream: 4 KiB, doubled while decoding runs past its end, up to the whole
    // codestream or twice MaxBlockBytes (an ICC stream larger than that is refused by its own limit). A header that does
    // not parse is a failure of the ICC block it carries.
    private static JxlHeaderInfo? ReadHeader(
        BlockCollector collector,
        MetadataLimits limits,
        List<(long Start, long Length)> parts,
        long offset,
        long length
    )
    {
        long total = 0;
        foreach (var (_, count) in parts)
        {
            total = count > long.MaxValue - total ? long.MaxValue : total + count;
        }

        long cap = Math.Min(total, (2 * limits.MaxBlockBytes) + 65_536);
        long size = Math.Min(cap, FirstPrefix);
        JxlHeaderInfo info;
        try
        {
            while (true)
            {
                try
                {
                    info = JxlHeader.Read(new ReadOnlyMemory<byte>(Prefix(collector, parts, size)), limits);
                    break;
                }
                catch (MalformedFileException) when (size < cap)
                {
                    size = Math.Min(cap, size * 2);
                }
            }
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException)
        {
            collector.Locate(MetadataKinds.Icc, offset, length);
            collector.Fail(MetadataWarningKind.Icc, offset, e);
            return null;
        }

        if (info.Icc is { } icc)
        {
            collector.Locate(MetadataKinds.Icc, offset, length);
            if (collector.Admit(MetadataWarningKind.Icc, icc.Length, offset))
            {
                collector.AddIcc(icc);
            }
        }

        return info;
    }

    private static byte[] Prefix(BlockCollector collector, List<(long Start, long Length)> parts, long size)
    {
        byte[] prefix = new byte[size];
        int at = 0;
        foreach (var (start, count) in parts)
        {
            if (at == prefix.Length)
            {
                break;
            }

            int take = (int)Math.Min(count, prefix.Length - at);
            collector.Read(start, take).CopyTo(prefix, at);
            at += take;
        }

        return prefix;
    }
}
