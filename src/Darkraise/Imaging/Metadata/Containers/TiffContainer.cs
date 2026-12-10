using Darkraise.Imaging.Metadata.Exif;
using Darkraise.IO;

namespace Darkraise.Imaging.Metadata.Containers;

// The TIFF walk: the file's own EXIF model (IFD0, the IFD after it and their sub-IFDs) and, for an RW2, the walk of
// its JpgFromRaw JPEG.
internal sealed record TiffScan(ExifData? FileExif, JpegScan? JpgFromRaw);

// TIFF, BigTIFF, DNG and the TIFF raws, ORF and RW2 included (spec §4): the file is the EXIF block, IFD0's tags 700,
// 33723, 34377 and 34675 are the XMP, IPTC, Photoshop IRB and ICC blocks, and the JPEG previews of IFD0, IFD1 and the
// SubIFDs are listed. An RW2's camera EXIF is in the JPEG of its tag 0x002E (Task 2's probe): that JPEG's EXIF is the
// model, the RW2's own IFDs filling what it lacks.
internal sealed class TiffContainer : IMetadataContainer
{
    internal const ushort JpgFromRaw = 0x002E;

    private const ushort JpegTables = 0x015B;

    // Tags that describe or point at an IFD's image data rather than the photograph: ToBlocks leaves them out.
    private static readonly HashSet<ushort> ImageDataTags =
    [
        ExifTags.NewSubfileType,
        ExifTags.SubfileType,
        ExifTags.ImageWidth,
        ExifTags.ImageLength,
        ExifTags.BitsPerSample,
        ExifTags.Compression,
        ExifTags.PhotometricInterpretation,
        ExifTags.StripOffsets,
        ExifTags.SamplesPerPixel,
        ExifTags.RowsPerStrip,
        ExifTags.StripByteCounts,
        ExifTags.PlanarConfiguration,
        ExifTags.FreeOffsets,
        ExifTags.FreeByteCounts,
        ExifTags.Predictor,
        ExifTags.ColorMap,
        ExifTags.TileWidth,
        ExifTags.TileLength,
        ExifTags.TileOffsets,
        ExifTags.TileByteCounts,
        ExifTags.ExtraSamples,
        ExifTags.SampleFormat,
        JpegTables,
        ExifTags.JpegInterchangeFormat,
        ExifTags.JpegInterchangeFormatLength,
        ExifTags.YCbCrSubSampling,
    ];

    private static readonly HashSet<ushort> BlockTags =
    [
        ExifTags.Xmp,
        ExifTags.Iptc,
        ExifTags.PhotoshopResources,
        ExifTags.IccProfile,
    ];

    public string Id => "tiff";

    public ContainerScan Read(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken)
    {
        var collector = new BlockCollector(source, options, cancellationToken);
        collector.Locate(MetadataKinds.Exif, 0, source.Length);
        var exif = ExifReader.Read(source, 0, source.Length, options, isTiffFamily: true, collector.Warnings, cancellationToken);
        if (exif is null)
        {
            return collector.Scan(Id, new TiffScan(null, null));
        }

        AddBlocks(collector, exif.Ifd0);
        ListPreviews(collector, source, exif);
        var model = exif;
        var laidOut = exif;
        JpegScan? embedded = null;
        if (exif.Ifd0.Find(JpgFromRaw) is { } jpg)
        {
            (var camera, embedded) = ReadJpgFromRaw(collector, source, jpg, options, cancellationToken);
            if (camera is not null)
            {
                model = Fill(camera, exif);
                laidOut = camera;
            }
        }

        collector.SetExif(model, LayOut(laidOut, source, collector), exif);
        return collector.Scan(Id, new TiffScan(exif, embedded));
    }

    public MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("Rewriting TIFF metadata is not supported yet.");

    // The EXIF block ToBlocks carries for a TIFF-family or CR3 source (spec §2 (b), (c)): IFD0 without the image-data
    // and block tags and the SubIFDs, the Exif, GPS and Interop IFDs, never IFD1, laid out under a new base. A deferred
    // value is left out with a warning; a layout that fails is one warning and no block.
    internal static byte[]? LayOut(ExifData exif, IByteSource source, BlockCollector collector)
    {
        var exifIfd = Loaded(exif.ExifIfd, null, collector);
        var data = new ExifData(
            exif.ByteOrder,
            Loaded(exif.Ifd0, t => !ImageDataTags.Contains(t) && !BlockTags.Contains(t) && t != ExifTags.SubIfds, collector)!,
            exifIfd: exifIfd,
            gps: Loaded(exif.Gps, null, collector),
            interop: Loaded(exif.Interop, null, collector),
            makerNote: exifIfd?.Find(ExifTags.MakerNote) is null ? null : exif.MakerNote,
            origin: exif.Origin
        );
        try
        {
            return ExifLayout.Write(data, ExifLayoutMode.ChangeBase, source, collector.Warnings).Block;
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException)
        {
            collector.Fail(MetadataWarningKind.Exif, exif.Origin?.Start ?? 0, e);
            return null;
        }
    }

    // The directory's entries that keep is true for and whose value is loaded; each deferred one is a warning.
    private static ExifDirectory? Loaded(ExifDirectory? directory, Func<ushort, bool>? keep, BlockCollector collector)
    {
        if (directory is null)
        {
            return null;
        }

        var entries = new List<ExifEntry>(directory.Entries.Count);
        foreach (var entry in directory.Entries)
        {
            if (keep is not null && !keep(entry.Tag))
            {
                continue;
            }

            if (entry.IsDeferred)
            {
                collector.Warnings.Add(
                    new MetadataWarning(
                        MetadataWarningKind.Exif,
                        entry.ValueOffset,
                        nameof(ImageLimitExceededException),
                        $"EXIF tag 0x{entry.Tag:X4}'s value of {entry.Count} items at {entry.ValueOffset} was not loaded, so the laid-out EXIF block leaves it out."
                    )
                );
                continue;
            }

            entries.Add(entry);
        }

        return new ExifDirectory(entries);
    }

    // IFD0's block tags: XMP (700), IPTC-IIM (33723), else the IRB's IPTC (34377), and ICC (34675). A value the EXIF
    // reader left deferred over MaxBlockBytes has its warning already.
    private static void AddBlocks(BlockCollector collector, ExifDirectory ifd0)
    {
        if (Block(collector, ifd0, ExifTags.Xmp, MetadataKinds.Xmp, MetadataWarningKind.Xmp) is { } xmp)
        {
            collector.AddXmp(xmp.Bytes, xmp.Offset);
        }

        if (Block(collector, ifd0, ExifTags.Iptc, MetadataKinds.Iptc, MetadataWarningKind.Iptc) is { } iim)
        {
            collector.AddIim(iim.Bytes, iim.Offset, standard: true);
        }
        else if (Block(collector, ifd0, ExifTags.PhotoshopResources, MetadataKinds.Iptc, MetadataWarningKind.Iptc) is { } irb)
        {
            collector.AddIrb(irb.Bytes, irb.Offset, standard: false);
        }

        if (Block(collector, ifd0, ExifTags.IccProfile, MetadataKinds.Icc, MetadataWarningKind.Icc) is { } icc)
        {
            collector.AddIcc(icc.Bytes);
        }
    }

    private static (byte[] Bytes, long Offset)? Block(
        BlockCollector collector,
        ExifDirectory ifd0,
        ushort tag,
        MetadataKinds kind,
        MetadataWarningKind warningKind
    )
    {
        if (ifd0.Find(tag) is not { IsDeferred: false } entry)
        {
            return null;
        }

        collector.Locate(kind, entry.ValueOffset, entry.Value.Length);
        return collector.Admit(warningKind, entry.Value.Length, entry.ValueOffset)
            ? (entry.Value.ToArray(), entry.ValueOffset)
            : null;
    }

    // The JPEG previews of IFD0, IFD1 and the SubIFDs: a JPEGInterchangeFormat pair, or one strip of JPEG data
    // (compression 6, or 7 in a reduced-resolution IFD), that starts with SOI.
    private static void ListPreviews(BlockCollector collector, IByteSource source, ExifData exif)
    {
        var directories = new List<ExifDirectory> { exif.Ifd0 };
        if (exif.Ifd1 is not null)
        {
            directories.Add(exif.Ifd1);
        }

        directories.AddRange(exif.SubIfds);
        Span<byte> soi = stackalloc byte[2];
        foreach (var directory in directories)
        {
            if (Preview(directory, source) is not { } preview)
            {
                continue;
            }

            if (preview.Offset > (ulong)source.Length || preview.Length > (ulong)source.Length - preview.Offset)
            {
                collector.Fail(
                    MetadataWarningKind.Thumbnail,
                    (long)Math.Min(preview.Offset, (ulong)long.MaxValue),
                    new MalformedFileException(
                        $"The preview at {preview.Offset} takes {preview.Length} bytes, past the end of the {source.Length}-byte file."
                    )
                );
                continue;
            }

            long at = (long)preview.Offset;
            if (preview.Length < 2 || source.ReadAt(at, soi) != 2 || soi[0] != 0xFF || soi[1] != 0xD8)
            {
                continue;
            }

            collector.AddThumbnail(
                new EmbeddedThumbnail(
                    ThumbnailSource.PreviewIfd,
                    "jpeg",
                    Dimension(directory.Find(ExifTags.ImageWidth), source),
                    Dimension(directory.Find(ExifTags.ImageLength), source),
                    at,
                    (long)preview.Length
                )
            );
        }
    }

    private static (ulong Offset, ulong Length)? Preview(ExifDirectory directory, IByteSource source)
    {
        if (
            Single(directory.Find(ExifTags.JpegInterchangeFormat), source) is { } start
            && Single(directory.Find(ExifTags.JpegInterchangeFormatLength), source) is { } length
        )
        {
            return (start, length);
        }

        ulong compression = Single(directory.Find(ExifTags.Compression), source) ?? 0;
        bool reduced = ((Single(directory.Find(ExifTags.NewSubfileType), source) ?? 0) & 1) != 0;
        if (compression == 6 || (compression == 7 && reduced))
        {
            if (
                Single(directory.Find(ExifTags.StripOffsets), source) is { } strip
                && Single(directory.Find(ExifTags.StripByteCounts), source) is { } size
            )
            {
                return (strip, size);
            }
        }

        return null;
    }

    private static int? Dimension(ExifEntry? entry, IByteSource source) =>
        Single(entry, source) is { } value and <= int.MaxValue ? (int)value : null;

    // The one unsigned integer an entry holds, read from the source when deferred; null for any other entry.
    private static ulong? Single(ExifEntry? entry, IByteSource source)
    {
        if (entry is not { Count: 1 } || entry.Type is not (3 or 4 or 16))
        {
            return null;
        }

        var loaded = entry.IsDeferred
            ? ExifEntry.Loaded(entry.Tag, entry.Type, 1, entry.ReadValue(source), entry.ValueOffset, entry.LittleEndian)
            : entry;
        if (loaded.TryGetUInt16s(out ushort[] shorts))
        {
            return shorts[0];
        }

        if (loaded.TryGetUInt32s(out uint[] longs))
        {
            return longs[0];
        }

        return loaded.TryGetUInt64s(out ulong[] wide) ? wide[0] : null;
    }

    // An RW2's JpgFromRaw: listed, and its JPEG walked for the camera EXIF (and that EXIF's IFD1 thumbnail).
    private static (ExifData? Camera, JpegScan? Scan) ReadJpgFromRaw(
        BlockCollector collector,
        IByteSource source,
        ExifEntry jpg,
        MetadataReadOptions options,
        CancellationToken cancellationToken
    )
    {
        long at = jpg.ValueOffset;
        if (jpg.Type is not (1 or 7) || jpg.Count > (ulong)(source.Length - Math.Min(at, source.Length)))
        {
            collector.Fail(
                MetadataWarningKind.Exif,
                at,
                new MalformedFileException(
                    $"The RW2's JpgFromRaw at {at} declares {jpg.Count} values of type {jpg.Type}, not a JPEG inside the file."
                )
            );
            return (null, null);
        }

        long length = (long)jpg.Count;
        collector.AddThumbnail(new EmbeddedThumbnail(ThumbnailSource.JpgFromRaw, "jpeg", null, null, at, length));
        var inner = new BlockCollector(source, options, cancellationToken);
        JpegScan scan;
        try
        {
            scan = JpegContainer.Collect(source, at, at + length, inner, options, cancellationToken);
        }
        catch (MalformedFileException e)
        {
            collector.Fail(MetadataWarningKind.Exif, at, e);
            return (null, null);
        }
        finally
        {
            collector.Warnings.AddRange(inner.Warnings);
        }

        var set = inner.Build("jpeg");
        foreach (var thumbnail in set.Thumbnails)
        {
            collector.AddThumbnail(thumbnail);
        }

        return (set.Exif, scan);
    }

    // The camera EXIF with the RW2's own entries filling the tags and directories it lacks.
    private static ExifData Fill(ExifData camera, ExifData raw) =>
        new(
            camera.ByteOrder,
            Fill(camera.Ifd0, raw.Ifd0)!,
            camera.Ifd1 ?? raw.Ifd1,
            Fill(camera.ExifIfd, raw.ExifIfd),
            camera.Gps ?? raw.Gps,
            camera.Interop ?? raw.Interop,
            raw.SubIfds,
            camera.MakerNote ?? raw.MakerNote,
            camera.IsIncomplete || raw.IsIncomplete,
            raw.Origin
        );

    private static ExifDirectory? Fill(ExifDirectory? primary, ExifDirectory? secondary)
    {
        if (primary is null || secondary is null)
        {
            return primary ?? secondary;
        }

        var entries = primary.Entries.ToList();
        entries.AddRange(secondary.Entries.Where(e => primary.Find(e.Tag) is null));
        entries.Sort((a, b) => a.Tag.CompareTo(b.Tag));
        return new ExifDirectory(entries);
    }
}
