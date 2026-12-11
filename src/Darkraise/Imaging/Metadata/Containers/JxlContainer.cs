using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Imaging.Metadata.Exif;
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
    private const uint Jbrd = 0x6A627264; // jbrd
    private const uint Jxli = 0x6A786C69; // jxli
    private const uint Ftyp = 0x66747970; // ftyp

    private static ReadOnlySpan<byte> Signature =>
        [0, 0, 0, 12, (byte)'J', (byte)'X', (byte)'L', (byte)' ', 0x0D, 0x0A, 0x87, 0x0A];

    // ftyp: major brand "jxl ", minor version 0, compatible brand "jxl " (ISO/IEC 18181-2 §9.1).
    private static ReadOnlySpan<byte> FileType =>
        [(byte)'j', (byte)'x', (byte)'l', (byte)' ', 0, 0, 0, 0, (byte)'j', (byte)'x', (byte)'l', (byte)' '];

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

    // Rewritten EXIF and XMP boxes go right before the codestream, uncompressed, and the old boxes of those kinds (brob
    // ones included) go; a bare codestream given either is wrapped. An ICC edit re-encodes the header of the codestream
    // and copies every byte from its first frame on, in the box that holds the header. Everything is built before the
    // first byte is written.
    public MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        var state = (JxlScan)scan.State!;
        var source = scan.Source;
        JxlBox? codestream = state.Boxes.Where(IsCodestream).Select(b => (JxlBox?)b).FirstOrDefault();
        Refuse(source, state, codestream, edit);

        MakerNoteOutcome? outcome = null;
        byte[]? exif = null;
        if (edit.Exif.Action == BlockAction.Replace)
        {
            byte[] tiff;
            (tiff, outcome) = ExifBlock(scan, edit.Exif.Value!, warnings);
            exif = [0, 0, 0, 0, .. tiff];
        }

        byte[]? xmp = edit.Xmp.Action == BlockAction.Replace ? edit.Xmp.Value!.ToBytes() : null;
        Header? header = null;
        if (edit.Icc.Action == BlockAction.Replace)
        {
            long start = state.Bare ? 0 : CodestreamStart(codestream!.Value);
            long first = state.Header!.FirstFrameOffset;
            byte[] prefix = RewriteCopy.Read(source, start, first, cancellationToken);
            header = new Header(JxlHeaderWriter.Replace(prefix, state.Header, edit.Icc.Value!), start + first);
        }

        if (state.Bare)
        {
            WriteBare(source, exif, xmp, header, output, cancellationToken);
            return outcome;
        }

        output.Write(Signature);
        bool placed = false;
        // Without a codestream box the blocks go before the last box: it may run to the end of the file (size 0), and
        // boxes appended after it would be read as its payload.
        JxlBox? anchor = codestream ?? (state.Boxes.Count > 0 ? state.Boxes[^1] : null);
        foreach (var box in state.Boxes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!placed && box.Offset == anchor?.Offset)
            {
                WriteBlocks(exif, xmp, output);
                placed = true;
            }

            if (Rewritten(source, box, edit))
            {
                continue;
            }

            if (header is { } h && box.Offset == codestream!.Value.Offset)
            {
                WriteCodestreamBox(source, box, h, output, cancellationToken);
            }
            else
            {
                RewriteCopy.Copy(source, box.Offset, box.Size, output, cancellationToken);
            }
        }

        if (!placed)
        {
            WriteBlocks(exif, xmp, output);
        }

        return outcome;
    }

    // Spec §4's refusals, before any byte: a codestream must describe its colour space, JPEG reconstruction data
    // (jbrd) describes the source's own metadata, a frame index (jxli) counts codestream offsets, and the header is
    // re-encoded inside one box only.
    private static void Refuse(IByteSource source, JxlScan state, JxlBox? codestream, ResolvedEdit edit)
    {
        // Only a profile the codestream holds is refused: removing one it does not hold changes nothing.
        if (edit.Icc.Action == BlockAction.Remove && state.Header is not { WantIcc: false })
        {
            throw new NotSupportedException(
                "A JPEG XL codestream must describe its colour space, so its ICC profile cannot be removed."
            );
        }

        // A Remove changes the file only where a box of that kind exists.
        bool changes =
            edit.Exif.Action == BlockAction.Replace
            || edit.Xmp.Action == BlockAction.Replace
            || edit.Icc.Action == BlockAction.Replace
            || state.Boxes.Any(b => Rewritten(source, b, edit));
        if (changes && state.Boxes.FirstOrDefault(b => b.Type == Jbrd) is { Type: Jbrd } jbrd)
        {
            throw new NotSupportedException(
                $"The JPEG XL file holds JPEG reconstruction data (jbrd) at {jbrd.Offset}, which a changed EXIF, XMP or ICC block would no longer match, so the edit is refused."
            );
        }

        if (edit.Icc.Action != BlockAction.Replace)
        {
            return;
        }

        if (state.Boxes.FirstOrDefault(b => b.Type == Jxli) is { Type: Jxli } jxli)
        {
            throw new NotSupportedException(
                $"The JPEG XL file holds a frame index (jxli) at {jxli.Offset}, whose offsets a re-encoded header would move, so the ICC edit is refused."
            );
        }

        byte[] profile = edit.Icc.Value!;
        if (profile.Length == 0)
        {
            throw new NotSupportedException("A JPEG XL ICC stream cannot hold an empty profile, so the edit is refused.");
        }

        if (profile.LongLength > JxlIccPredictor.SizeLimit)
        {
            throw new ImageLimitExceededException(
                $"The ICC profile takes {profile.LongLength} bytes, past the {JxlIccPredictor.SizeLimit} a JPEG XL ICC stream can hold."
            );
        }

        if (state.Header is not { } header)
        {
            throw new MalformedFileException(
                "The JPEG XL codestream header was not read, so its ICC profile cannot be replaced."
            );
        }

        if (codestream is { Type: Jxlp } part && header.FirstFrameOffset > part.PayloadSize - 4)
        {
            throw new NotSupportedException(
                $"The JPEG XL codestream headers run past the jxlp box at {part.Offset} into the next one, so the ICC edit is refused."
            );
        }
    }

    // The EXIF block laid out with its base kept. A model read from a brob box's decompressed bytes has its origin at 0
    // (a stored Exif box never starts there, after the signature), and ToBlocks carries those same bytes, so the layout
    // reads what it carries over from them rather than from the file.
    private static (byte[] Tiff, MakerNoteOutcome? Outcome) ExifBlock(
        ContainerScan scan,
        ExifData exif,
        List<MetadataWarning> warnings
    )
    {
        byte[]? decoded = exif.Origin is { Start: 0 } ? scan.Set.ToBlocks().Exif : null;
        using var block = decoded is null ? null : ByteSource.FromMemory(decoded);
        return ExifLayout.Write(exif, ExifLayoutMode.KeepBase, block ?? scan.Source, warnings);
    }

    // An Exif or xml box of a kind the edit removes or replaces, stored as such or brob-wrapped.
    private static bool Rewritten(IByteSource source, JxlBox box, ResolvedEdit edit)
    {
        uint type = box.Type == Brob ? InnerType(source, box) : box.Type;
        return type switch
        {
            Exif => edit.Exif.Action != BlockAction.Keep,
            Xml => edit.Xmp.Action != BlockAction.Keep,
            _ => false,
        };
    }

    private static uint InnerType(IByteSource source, JxlBox box)
    {
        if (box.Type != Brob || box.PayloadSize < 4)
        {
            return 0;
        }

        Span<byte> type = stackalloc byte[4];
        return source.ReadAt(box.PayloadOffset, type) == 4 ? BinaryPrimitives.ReadUInt32BigEndian(type) : 0;
    }

    private static bool IsCodestream(JxlBox box) => box.Type is Jxlc or Jxlp;

    // A jxlp box's payload starts with its 4-byte index.
    private static long CodestreamStart(JxlBox box) => box.PayloadOffset + (box.Type == Jxlp ? 4 : 0);

    // A bare codestream stays bare unless EXIF or XMP is written, which needs a container.
    private static void WriteBare(
        IByteSource source,
        byte[]? exif,
        byte[]? xmp,
        Header? header,
        Stream output,
        CancellationToken cancellationToken
    )
    {
        long length = header is { } h ? h.Prefix.Length + (source.Length - h.Rest) : source.Length;
        if (exif is not null || xmp is not null)
        {
            output.Write(Signature);
            WriteBox(output, Ftyp, FileType);
            WriteBlocks(exif, xmp, output);
            WriteBoxHeader(output, Jxlc, length);
        }

        WriteCodestream(source, header, 0, source.Length, output, cancellationToken);
    }

    // The box holding the header, its size counting the new header; a jxlp box keeps its index.
    private static void WriteCodestreamBox(
        IByteSource source,
        JxlBox box,
        Header header,
        Stream output,
        CancellationToken cancellationToken
    )
    {
        long start = CodestreamStart(box);
        long end = box.Offset + box.Size;
        long index = start - box.PayloadOffset;
        WriteBoxHeader(output, box.Type, index + header.Prefix.Length + (end - header.Rest));
        RewriteCopy.Copy(source, box.PayloadOffset, index, output, cancellationToken);
        WriteCodestream(source, header, start, end, output, cancellationToken);
    }

    // The codestream bytes from start to end, the header replaced when there is a new one.
    private static void WriteCodestream(
        IByteSource source,
        Header? header,
        long start,
        long end,
        Stream output,
        CancellationToken cancellationToken
    )
    {
        if (header is { } h)
        {
            output.Write(h.Prefix);
            start = h.Rest;
        }

        RewriteCopy.Copy(source, start, end - start, output, cancellationToken);
    }

    private static void WriteBlocks(byte[]? exif, byte[]? xmp, Stream output)
    {
        if (exif is not null)
        {
            WriteBox(output, Exif, exif);
        }

        if (xmp is not null)
        {
            WriteBox(output, Xml, xmp);
        }
    }

    private static void WriteBox(Stream output, uint type, ReadOnlySpan<byte> payload)
    {
        WriteBoxHeader(output, type, payload.Length);
        output.Write(payload);
    }

    // A box header for a payload of that length: a 32-bit size, or size 1 and a 64-bit one past 4 GiB.
    private static void WriteBoxHeader(Stream output, uint type, long payload)
    {
        Span<byte> header = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32BigEndian(header[4..], type);
        if (payload <= uint.MaxValue - 8)
        {
            BinaryPrimitives.WriteUInt32BigEndian(header, (uint)(payload + 8));
            output.Write(header[..8]);
            return;
        }

        BinaryPrimitives.WriteUInt32BigEndian(header, 1);
        BinaryPrimitives.WriteUInt64BigEndian(header[8..], (ulong)(payload + 16));
        output.Write(header);
    }

    // The re-encoded codestream header, and where the source's codestream continues: its first frame.
    private readonly record struct Header(byte[] Prefix, long Rest);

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

        // Every inflated byte counts against MaxTotalBytes, a failed inflate's too, and outside the per-block catch: a
        // structural cap throws.
        byte[] payload;
        long inflated = 0;
        try
        {
            payload = Decompress(collector.Read(box.PayloadOffset + 4, compressed), blockKind, box.Offset, limits, ref inflated);
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException)
        {
            collector.Charge(blockKind, inflated, box.Offset);
            collector.Fail(blockKind, box.Offset, e);
            return;
        }

        collector.Charge(blockKind, inflated, box.Offset);
        try
        {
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

    private static byte[] Decompress(
        byte[] compressed,
        MetadataWarningKind kind,
        long offset,
        MetadataLimits limits,
        ref long inflated
    )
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
                inflated += read;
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
        // BrotliStream reports invalid data with InvalidOperationException ("Decoder ran into invalid data") and a
        // truncated stream with InvalidDataException.
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException)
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

    // The header, read across the codestream's parts no further than its end, within the whole codestream or twice
    // MaxBlockBytes (an ICC stream larger than that is refused by its own limit). A header that does not parse is a
    // failure of the ICC block it carries.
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
        JxlHeaderInfo info;
        try
        {
            info = JxlHeader.Read(cap, (at, destination) => Fetch(collector, parts, at, destination), limits);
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

    private static void Fetch(BlockCollector collector, List<(long Start, long Length)> parts, long at, Span<byte> destination)
    {
        foreach (var (start, count) in parts)
        {
            if (destination.IsEmpty)
            {
                return;
            }

            if (at >= count)
            {
                at -= count;
                continue;
            }

            int take = (int)Math.Min(count - at, destination.Length);
            collector.Read(start + at, destination[..take]);
            destination = destination[take..];
            at = 0;
        }
    }
}
