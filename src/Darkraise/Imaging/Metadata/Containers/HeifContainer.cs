using System.Buffers.Binary;
using Darkraise.Imaging.Metadata.Exif;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Metadata.Containers;

// The meta box's walk result: the primary item's irot and imir give HEIF and AVIF their orientation (Task 17).
internal sealed record HeifScan(
    IReadOnlyList<IsoBox> TopLevel,
    IsoBox Meta,
    HeifMeta Model,
    HeifIrot? Rotation,
    HeifImir? Mirror
);

// HEIF, HEIC and AVIF (spec §4): the Exif item (after its 4-byte TIFF-header offset), the mime item
// application/rdf+xml, the primary item's colr prof or rICC, and thmb items. The meta box is the locating structure:
// HeifMeta's failure throws in both modes; an item's data that cannot be located is a per-block failure.
internal sealed class HeifContainer(string id) : IMetadataContainer
{
    private const uint Meta = 0x6D657461; // meta
    private const uint Moov = 0x6D6F6F76; // moov
    private const string XmpContentType = "application/rdf+xml";

    public string Id => id;

    public ContainerScan Read(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken)
    {
        var collector = new BlockCollector(source, options, cancellationToken);
        var reader = Open(source, options.Limits, cancellationToken);
        var top = reader.TopLevel();
        var meta = top.FirstOrDefault(b => b.Type == Meta);
        if (meta.Type != Meta)
        {
            // An image sequence may keep everything in moov: it then holds no metadata block.
            return top.Any(b => b.Type == Moov)
                ? collector.Scan(Id, null)
                : throw new MalformedFileException($"The {Id.ToUpperInvariant()} file has no meta box.");
        }

        var children = reader.Children(meta, skipPayloadBytes: 4);
        CheckLocationCount(reader, children);
        var model = HeifMeta.Read(reader, meta);
        IsoBox? idat = children.Any(b => b.TypeName == "idat") ? children.First(b => b.TypeName == "idat") : null;
        var primary = model.Find(model.PrimaryItemId);

        if (Describing(model, "Exif", null) is { } exif)
        {
            ReadExif(collector, exif, idat, source.Length);
        }

        if (Describing(model, "mime", XmpContentType) is { } xmp)
        {
            ReadXmp(collector, xmp, idat, source.Length);
        }

        if (primary is not null)
        {
            ReadIcc(collector, reader, children, primary);
            ListThumbnails(collector, model, primary, idat, source.Length);
        }

        collector.SetOrientation(MwgReader.HeifOrientation(primary?.Properties.Select(p => p.Property) ?? []));
        var rotation = primary?.Properties.Select(p => p.Property).OfType<HeifIrot>().FirstOrDefault();
        var mirror = primary?.Properties.Select(p => p.Property).OfType<HeifImir>().FirstOrDefault();
        return collector.Scan(Id, new HeifScan(top, meta, model, rotation, mirror));
    }

    // A replaced kind keeps the id of the item the read reported and moves its data to the new mdat, or adds an item that
    // describes the primary one (HeifMetaWriter); a further item of the kind that describes the primary picture goes with
    // the old data, one that describes another picture stays. A removed kind goes with every item.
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
        if (scan.State is not HeifScan state)
        {
            if (
                edit.Exif.Action == BlockAction.Replace
                || edit.Xmp.Action == BlockAction.Replace
                || edit.Icc.Action == BlockAction.Replace
            )
            {
                throw new UnsupportedFormatException(
                    $"The {Id.ToUpperInvariant()} file has no meta box to hold metadata items, so its metadata is not rewritten."
                );
            }

            RewriteCopy.Copy(source, 0, source.Length, output, cancellationToken);
            return null;
        }

        var model = state.Model;
        MakerNoteOutcome? outcome = null;
        byte[]? exif = null;
        if (edit.Exif.Action == BlockAction.Replace)
        {
            (exif, outcome) = ExifItem(scan, Describing(model, "Exif", null), edit.Exif.Value!, warnings);
        }

        byte[]? xmp = edit.Xmp.Action == BlockAction.Replace ? edit.Xmp.Value!.ToBytes() : null;
        var removed = new HashSet<uint>();
        var replaced = new Dictionary<uint, byte[]>();
        var added = new List<HeifNewItem>();
        bool wholeExif = (edit.RemovedKinds & MetadataKinds.Exif) != 0;
        bool wholeXmp = (edit.RemovedKinds & MetadataKinds.Xmp) != 0;
        Change(model, "Exif", null, edit.Exif.Action, exif, wholeExif, removed, replaced, added);
        Change(model, "mime", XmpContentType, edit.Xmp.Action, xmp, wholeXmp, removed, replaced, added);
        var reader = Open(source, options.Limits, cancellationToken);
        if (edit.RemovesPosition)
        {
            RemovePositions(scan, state, reader, options, warnings, removed, replaced, cancellationToken);
        }

        var changes = new HeifItemChanges(removed, replaced, added, edit.Icc);
        HeifMetaWriter.Plan(reader, state, changes, cancellationToken).Write(output, cancellationToken);
        return outcome;
    }

    // The Exif item's payload: a 4-byte offset of 0, then the block. A multi-extent item was read from a copy, so its
    // deferred values are in that copy's coordinates.
    private static (byte[] Payload, MakerNoteOutcome? Outcome) ExifItem(
        ContainerScan scan,
        HeifItem? item,
        ExifData exif,
        List<MetadataWarning> warnings
    )
    {
        byte[]? copied = item is { Extents.Count: not 1 } ? scan.Set.ToBlocks().Exif : null;
        using var block = copied is null ? null : ByteSource.FromMemory(copied);
        var (tiff, outcome) = ExifLayout.Write(exif, ExifLayoutMode.KeepBase, block ?? scan.Source, warnings);
        return ([0, 0, 0, 0, .. tiff], outcome);
    }

    // The items that describe the file's other pictures, read as the primary's are and written again where they hold a
    // position. The blocks of all of them count against one MaxTotalBytes, because items may share their extents.
    private void RemovePositions(
        ContainerScan scan,
        HeifScan state,
        IsoBmffReader reader,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        HashSet<uint> removed,
        Dictionary<uint, byte[]> replaced,
        CancellationToken cancellationToken
    )
    {
        var model = state.Model;
        var idat = reader
            .Children(state.Meta, skipPayloadBytes: 4)
            .Where(b => b.TypeName == "idat")
            .Select(b => (IsoBox?)b)
            .FirstOrDefault();
        var reported = new[] { Describing(model, "Exif", null)?.Id, Describing(model, "mime", XmpContentType)?.Id };
        var edit = new MetadataEdit().RemoveGps();
        var limits = options.Limits;
        foreach (var item in model.Items)
        {
            bool isExif = Is(item, "Exif", null);
            if ((!isExif && !Is(item, "mime", XmpContentType)) || reported.Contains(item.Id) || removed.Contains(item.Id))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var collector = new BlockCollector(scan.Source, new MetadataReadOptions { Limits = limits }, cancellationToken);
            if (isExif)
            {
                ReadExif(collector, item, idat, scan.Source.Length);
            }
            else
            {
                ReadXmp(collector, item, idat, scan.Source.Length);
            }

            limits = limits with { MaxTotalBytes = limits.MaxTotalBytes - collector.TotalBytes };
            var described = collector.Scan(Id, null);
            if (described.Blocks.Count == 0 && item.Located)
            {
                throw new MalformedFileException(
                    $"The metadata item {item.Id} of another picture cannot be located, so it may keep a position the edit removes."
                );
            }

            var change = MetadataWriter.Resolve(described, edit, options, cancellationToken);
            RewriteCopy.WarnReplaced(described, change, warnings);
            if ((isExif ? change.Exif.Action : change.Xmp.Action) == BlockAction.Remove)
            {
                removed.Add(item.Id);
            }
            else if (change.Exif.Value is { } exif)
            {
                replaced[item.Id] = ExifItem(described, item, exif, warnings).Payload;
            }
            else if (change.Xmp.Value is { } xmp)
            {
                replaced[item.Id] = xmp.ToBytes();
            }
        }
    }

    private static IsoBmffReader Open(IByteSource source, MetadataLimits limits, CancellationToken cancellationToken) =>
        IsoBmffReader.Open(
            source,
            new ContainerLimits(
                MaxNestingDepth: limits.MaxNestingDepth,
                MaxChainLength: limits.MaxItems,
                MaxValueBytes: limits.MaxBlockBytes,
                MaxTotalBytes: limits.MaxTotalBytes,
                MaxEntries: limits.MaxBoxes
            ),
            cancellationToken
        );

    private static void Change(
        HeifMeta model,
        string type,
        string? contentType,
        BlockAction action,
        byte[]? data,
        bool isWholeKind,
        HashSet<uint> removed,
        Dictionary<uint, byte[]> replaced,
        List<HeifNewItem> added
    )
    {
        if (action == BlockAction.Keep)
        {
            return;
        }

        var kept = data is null ? null : Describing(model, type, contentType);
        foreach (var item in model.Items.Where(i => Is(i, type, contentType) && i.Id != kept?.Id))
        {
            if (isWholeKind || !DescribesAnother(item, model.PrimaryItemId))
            {
                removed.Add(item.Id);
            }
        }

        if (data is null)
        {
            return;
        }

        if (kept is null)
        {
            added.Add(new HeifNewItem(type, contentType, data));
        }
        else
        {
            replaced[kept.Id] = data;
        }
    }

    private static bool DescribesAnother(HeifItem item, uint primary)
    {
        var described = item.References.Where(r => r.Type == "cdsc").SelectMany(r => r.To).ToList();
        return described.Count > 0 && !described.Contains(primary);
    }

    private static bool Is(HeifItem item, string type, string? contentType) =>
        item.Type == type && (contentType is null || string.Equals(item.ContentType, contentType, StringComparison.Ordinal));

    // An iloc whose declared item count cannot fit in the box, even with the shortest entries, is truncated: refused as
    // malformed before HeifMeta weighs the count against MaxItems.
    private static void CheckLocationCount(IsoBmffReader reader, IReadOnlyList<IsoBox> metaChildren)
    {
        Span<byte> head = stackalloc byte[10];
        foreach (var iloc in metaChildren.Where(b => b.TypeName == "iloc"))
        {
            int read = reader.Source.ReadAt(iloc.PayloadOffset, head[..(int)Math.Min(head.Length, iloc.PayloadSize)]);
            byte version = read > 0 ? head[0] : (byte)0xFF;
            int headerBytes = version < 2 ? 8 : 10;
            int baseSize = read > 5 ? head[5] >> 4 : -1;
            if (version > 2 || read < headerBytes || baseSize is not (0 or 4 or 8))
            {
                continue;
            }

            long count =
                version < 2 ? BinaryPrimitives.ReadUInt16BigEndian(head[6..]) : BinaryPrimitives.ReadUInt32BigEndian(head[6..]);
            long entry = (version == 2 ? 4 : 2) + (version == 0 ? 0 : 2) + 2 + baseSize + 2;
            if (count * entry > iloc.PayloadSize - headerBytes)
            {
                throw new MalformedFileException(
                    $"box 'iloc' at {iloc.Offset} declares {count} items, more than its {iloc.PayloadSize} payload bytes hold."
                );
            }
        }
    }

    // The item of this type (and content type) that describes the primary item through cdsc, else the first one.
    private static HeifItem? Describing(HeifMeta model, string type, string? contentType)
    {
        var items = model.Items.Where(i => Is(i, type, contentType)).ToList();
        return items.FirstOrDefault(i => i.References.Any(r => r.Type == "cdsc" && r.To.Contains(model.PrimaryItemId)))
            ?? items.FirstOrDefault();
    }

    // The Exif item: a 4-byte big-endian offset, then that many bytes before the TIFF header.
    private static void ReadExif(BlockCollector collector, HeifItem item, IsoBox? idat, long fileLength)
    {
        long offset = 0;
        try
        {
            var ranges = Ranges(item, idat, fileLength);
            offset = ranges.Count > 0 ? ranges[0].Start : 0;
            long length = Total(ranges);
            collector.Locate(MetadataKinds.Exif, offset, length);
            if (!collector.Admit(MetadataWarningKind.Exif, length, offset))
            {
                return;
            }

            if (ranges.Count == 1)
            {
                long skip = TiffHeaderOffset(collector.Read(offset, Math.Min(length, 4)), item, length);
                collector.AddExif(offset + 4 + skip, length - 4 - skip, offset);
                return;
            }

            byte[] data = ReadData(collector, ranges, length);
            long at = TiffHeaderOffset(data, item, length);
            collector.AddExifBytes(data[(int)(4 + at)..], offset, listThumbnails: false);
        }
        catch (MalformedFileException e)
        {
            collector.Fail(MetadataWarningKind.Exif, offset, e);
        }
    }

    private static long TiffHeaderOffset(ReadOnlySpan<byte> data, HeifItem item, long length)
    {
        if (data.Length < 4)
        {
            throw new MalformedFileException($"The Exif item {item.Id} takes {length} bytes, under its 4-byte header offset.");
        }

        uint skip = BinaryPrimitives.ReadUInt32BigEndian(data);
        return skip <= length - 4
            ? skip
            : throw new MalformedFileException(
                $"The Exif item {item.Id} puts its TIFF header {skip} bytes in, past its {length} bytes."
            );
    }

    private static void ReadXmp(BlockCollector collector, HeifItem item, IsoBox? idat, long fileLength)
    {
        long offset = 0;
        try
        {
            var ranges = Ranges(item, idat, fileLength);
            offset = ranges.Count > 0 ? ranges[0].Start : 0;
            long length = Total(ranges);
            collector.Locate(MetadataKinds.Xmp, offset, length);
            if (collector.Admit(MetadataWarningKind.Xmp, length, offset))
            {
                collector.AddXmp(ReadData(collector, ranges, length), offset);
            }
        }
        catch (MalformedFileException e)
        {
            collector.Fail(MetadataWarningKind.Xmp, offset, e);
        }
    }

    // The primary item's colr prof or rICC; its offset is that of the property box in ipco.
    private static void ReadIcc(
        BlockCollector collector,
        IsoBmffReader reader,
        IReadOnlyList<IsoBox> metaChildren,
        HeifItem primary
    )
    {
        var association = primary.Properties.FirstOrDefault(p => p.Property is HeifColrIcc);
        if (association?.Property is not HeifColrIcc colr)
        {
            return;
        }

        var box = PropertyBox(reader, metaChildren, association.Index);
        collector.Locate(MetadataKinds.Icc, box.Offset, box.Size);
        if (collector.Admit(MetadataWarningKind.Icc, colr.Profile.Length, box.Offset))
        {
            collector.AddIcc(colr.Profile);
        }
    }

    private static IsoBox PropertyBox(IsoBmffReader reader, IReadOnlyList<IsoBox> metaChildren, int index)
    {
        var iprp = metaChildren.First(b => b.TypeName == "iprp");
        var ipco = reader.Children(iprp).First(b => b.TypeName == "ipco");
        return reader.Children(ipco)[index - 1];
    }

    // Items that name the primary item through thmb; only one stored in a single extent can be read through an
    // offset and a length.
    private static void ListThumbnails(BlockCollector collector, HeifMeta model, HeifItem primary, IsoBox? idat, long fileLength)
    {
        foreach (var item in model.Items)
        {
            if (!item.References.Any(r => r.Type == "thmb" && r.To.Contains(primary.Id)))
            {
                continue;
            }

            try
            {
                var ranges = Ranges(item, idat, fileLength);
                if (ranges.Count != 1)
                {
                    continue;
                }

                var size = item.Properties.Select(p => p.Property).OfType<HeifIspe>().FirstOrDefault();
                collector.AddThumbnail(
                    new EmbeddedThumbnail(
                        ThumbnailSource.HeifThumbnailItem,
                        FormatId(item.Type),
                        size is null ? null : (int)Math.Min(size.Width, int.MaxValue),
                        size is null ? null : (int)Math.Min(size.Height, int.MaxValue),
                        ranges[0].Start,
                        ranges[0].Length
                    )
                );
            }
            catch (MalformedFileException e)
            {
                collector.Fail(MetadataWarningKind.Thumbnail, 0, e);
            }
        }
    }

    private static string FormatId(string itemType) =>
        itemType switch
        {
            "hvc1" => "hevc",
            "av01" => "av1",
            "jpeg" => "jpeg",
            _ => itemType.TrimEnd(),
        };

    // The item's extents in the source, as HeifMeta.ReadItemData concatenates them: a zero length runs to the end of
    // the file (construction method 0) or of idat (method 1).
    private static List<(long Start, long Length)> Ranges(HeifItem item, IsoBox? idat, long fileLength)
    {
        if (!item.Located)
        {
            throw new MalformedFileException($"Item {item.Id} has no entry in box 'iloc', so its data cannot be located.");
        }

        long regionStart = 0,
            regionEnd = fileLength;
        if (item.ConstructionMethod == 1)
        {
            var box =
                idat ?? throw new MalformedFileException($"Item {item.Id} is stored in box 'idat', which its meta box lacks.");
            regionStart = box.PayloadOffset;
            regionEnd = box.Offset + box.Size;
        }

        var ranges = new List<(long Start, long Length)>(item.Extents.Count);
        foreach (var extent in item.Extents)
        {
            long start = item.BaseOffset > long.MaxValue - regionStart ? long.MaxValue : regionStart + item.BaseOffset;
            start = extent.Offset > long.MaxValue - start ? long.MaxValue : start + extent.Offset;
            long available = start > regionEnd ? 0 : regionEnd - start;
            long length = extent.Length == 0 ? available : extent.Length;
            if (start > regionEnd || length > available)
            {
                throw new MalformedFileException(
                    $"Item {item.Id} extent at {start} declares {length} bytes, {available} available."
                );
            }

            ranges.Add((start, length));
        }

        return ranges;
    }

    private static long Total(List<(long Start, long Length)> ranges)
    {
        long total = 0;
        foreach (var (_, length) in ranges)
        {
            total = length > long.MaxValue - total ? long.MaxValue : total + length;
        }

        return total;
    }

    private static byte[] ReadData(BlockCollector collector, List<(long Start, long Length)> ranges, long length)
    {
        byte[] data = new byte[length];
        int at = 0;
        foreach (var (start, count) in ranges)
        {
            collector.Read(start, count).CopyTo(data, at);
            at += (int)count;
        }

        return data;
    }
}
