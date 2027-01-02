using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata.Exif;
using Darkraise.Imaging.Metadata.Iptc;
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

    private const ushort IptcResource = 0x0404;

    private const ushort IptcDigestResource = 0x0425;

    // IFD0's text tags that Remove(Exif) takes with the Exif IFD.
    private static readonly ushort[] DescriptiveTags =
    [
        ExifTags.ImageDescription,
        ExifTags.Software,
        ExifTags.DateTime,
        ExifTags.Artist,
        ExifTags.HostComputer,
        ExifTags.Copyright,
    ];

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

    // Append-only (spec §4, TiffAppendWriter): the edited EXIF directories, and IFD0's block tags for XMP, IPTC and ICC.
    // An RW2 whose camera EXIF is in its JpgFromRaw JPEG takes an EXIF edit there: the JPEG is rewritten through the
    // JPEG rewrite and appended as tag 0x002E's new value.
    public MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        var state = (TiffScan)scan.State!;
        var file =
            state.FileExif
            ?? throw new MalformedFileException("The TIFF's IFD0 did not parse, so its metadata is not rewritten.");
        var source = scan.Source;
        var target = file;
        MakerNoteOutcome? outcome = null;
        bool camera = scan.Set.Exif is { } model && !ReferenceEquals(model, file);
        if (camera && edit.Exif.Action != BlockAction.Keep)
        {
            (target, outcome) = RewriteCamera(scan.Set.Exif!, file, edit.Exif, source, options, warnings, cancellationToken);
        }
        else if (edit.Exif.Action == BlockAction.Replace)
        {
            target = edit.Exif.Value!;
            outcome = target.MakerNote is null ? null : MakerNoteOutcome.Kept;
        }
        else if (edit.Exif.Action == BlockAction.Remove)
        {
            target = Strip(file);
            outcome = target.ExifIfd?.Find(ExifTags.MakerNote) is null ? null : MakerNoteOutcome.Kept;
        }

        target = WithBlocks(target, file, edit, source, options, warnings);
        if (edit.RemovesPosition)
        {
            TiffAppendWriter.RefuseOtherPositions(source, file, options.Limits, cancellationToken);
        }

        TiffAppendWriter.Write(
            source,
            file,
            target,
            edit.Exif.Action,
            edit.RemovedPointers ?? new HashSet<ushort>(),
            output,
            options.Limits,
            warnings,
            cancellationToken
        );
        return outcome;
    }

    // Removing EXIF from a file whose IFD0 is also the image's directory: the GPS and Interop IFDs, the Exif IFD (all
    // but its maker note, when it holds one) and IFD0's descriptive text tags go; the image-structure, raw and block
    // tags stay.
    private static ExifData Strip(ExifData exif)
    {
        var stripped = exif.Without(ExifIfdKind.Ifd0, ExifTags.GpsIfd);
        if (exif.MakerNote is null || exif.ExifIfd?.Find(ExifTags.MakerNote) is null)
        {
            stripped = stripped.Without(ExifIfdKind.Ifd0, ExifTags.ExifIfd);
        }
        else
        {
            // A raw decoder may need the maker note (a NEF's linearization table), so the Exif IFD keeps it alone.
            foreach (var entry in exif.ExifIfd.Entries)
            {
                if (entry.Tag != ExifTags.MakerNote)
                {
                    stripped = stripped.Without(ExifIfdKind.Exif, entry.Tag);
                }
            }
        }

        foreach (ushort tag in DescriptiveTags)
        {
            stripped = stripped.Without(ExifIfdKind.Ifd0, tag);
        }

        return stripped;
    }

    // The RW2 edit: what the edit changed in the read model (the camera EXIF filled by the raw IFDs) is applied to the
    // camera EXIF and to the raw IFDs, so a removed value is in neither and a changed one is the same in both; the
    // rewritten JPEG becomes the new value of tag 0x002E. Properties read the raw IFDs (ExifTool's main document), so
    // a raw copy left behind would win over the edit.
    private static (ExifData File, MakerNoteOutcome? Outcome) RewriteCamera(
        ExifData model,
        ExifData file,
        BlockChange<ExifData> change,
        IByteSource source,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        var jpg = file.Ifd0.Find(JpgFromRaw)!;
        var jpeg = MetadataReader.Container("jpeg");
        using var slice = new SliceSource(source, jpg.ValueOffset, (long)jpg.Count);
        var inner = jpeg.Read(slice, new MetadataReadOptions { Limits = options.Limits }, cancellationToken);
        if (inner.HasContainerWarning || inner.Set.Exif is not { } cameraExif)
        {
            throw new MalformedFileException(
                $"The RW2's JpgFromRaw at {jpg.ValueOffset} does not read cleanly, so its camera EXIF is not rewritten."
            );
        }

        ExifData? newCamera = null;
        var newFile = file;
        if (change.Action == BlockAction.Replace)
        {
            newCamera = Apply(model, change.Value!, cameraExif, heldDirectoriesOnly: false);
            newFile = Apply(model, change.Value!, file, heldDirectoriesOnly: true);
        }
        else
        {
            newFile = Strip(file);
        }

        var cameraEdit = new ResolvedEdit(
            new BlockChange<ExifData>(change.Action, newCamera),
            new BlockChange<XmpPacket>(BlockAction.Keep, null),
            new BlockChange<IptcData>(BlockAction.Keep, null),
            new BlockChange<byte[]>(BlockAction.Keep, null),
            new BlockChange<byte[]>(BlockAction.Keep, null),
            0,
            []
        );
        using var rewritten = new MemoryStream();
        var outcome = jpeg.Rewrite(inner, cameraEdit, rewritten, options, warnings, cancellationToken);
        if (rewritten.Length > uint.MaxValue)
        {
            throw new ImageLimitExceededException(
                $"The rewritten JpgFromRaw takes {rewritten.Length} bytes, more than a TIFF entry counts."
            );
        }

        byte[] bytes = rewritten.ToArray();
        var entry = ExifEntry.Create(JpgFromRaw, jpg.Type, (uint)bytes.Length, bytes, jpg.LittleEndian);
        return (newFile.With(ExifIfdKind.Ifd0, entry), outcome);
    }

    // The difference between two read models, entry by entry, applied to another block: every entry after holds that
    // before did not, and every tag before held that after does not hold. With heldDirectoriesOnly an entry goes only
    // into a directory onto already has, and no directory pointer goes in, so the edit adds no directory there.
    private static ExifData Apply(ExifData before, ExifData after, ExifData onto, bool heldDirectoriesOnly)
    {
        foreach (
            var kind in (ReadOnlySpan<ExifIfdKind>)
                [ExifIfdKind.Ifd0, ExifIfdKind.Ifd1, ExifIfdKind.Exif, ExifIfdKind.Gps, ExifIfdKind.Interop]
        )
        {
            var old = Directory(before, kind);
            var now = Directory(after, kind);
            if (ReferenceEquals(old, now))
            {
                continue;
            }

            if (now is not null && (!heldDirectoriesOnly || Directory(onto, kind) is not null))
            {
                foreach (var entry in now.Entries)
                {
                    if (!ReferenceEquals(entry, old?.Find(entry.Tag)) && !(heldDirectoriesOnly && IsDirectoryPointer(entry.Tag)))
                    {
                        onto = onto.With(kind, entry);
                    }
                }
            }

            foreach (var entry in old?.Entries ?? [])
            {
                if (now?.Find(entry.Tag) is null)
                {
                    onto = onto.Without(kind, entry.Tag);
                }
            }
        }

        return onto;
    }

    private static bool IsDirectoryPointer(ushort tag) =>
        tag is ExifTags.ExifIfd or ExifTags.GpsIfd or ExifTags.InteropIfd or ExifTags.SubIfds;

    private static ExifDirectory? Directory(ExifData exif, ExifIfdKind kind) =>
        kind switch
        {
            ExifIfdKind.Ifd0 => exif.Ifd0,
            ExifIfdKind.Ifd1 => exif.Ifd1,
            ExifIfdKind.Exif => exif.ExifIfd,
            ExifIfdKind.Gps => exif.Gps,
            _ => exif.Interop,
        };

    // IFD0's block tags after the edit: XMP (700, BYTE), ICC (34675, UNDEFINED) and IPTC-IIM (33723, LONG, zero-padded as
    // TIFF writers store it; ExifTool calls any other type non-standard). A
    // Photoshop IRB (34377) holding the IPTC resource or its digest gets the new IPTC and digest, or loses both; an
    // IRB that does not read is dropped with a warning when the edit touches IPTC.
    private static ExifData WithBlocks(
        ExifData target,
        ExifData file,
        ResolvedEdit edit,
        IByteSource source,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings
    )
    {
        bool little = target.ByteOrder == ExifByteOrder.LittleEndian;
        target = Block(target, ExifTags.Xmp, 1, edit.Xmp.Action, edit.Xmp.Value?.ToBytes(), little);
        target = Block(target, ExifTags.IccProfile, 7, edit.Icc.Action, edit.Icc.Value, little);
        if (edit.Iptc.Action == BlockAction.Keep)
        {
            return target;
        }

        byte[]? iim = edit.Iptc.Value?.ToBytes();
        byte[]? padded = iim is null ? null : [.. iim, .. new byte[(4 - (iim.Length % 4)) % 4]];
        target = Block(target, ExifTags.Iptc, 4, edit.Iptc.Action, padded, little);
        if (file.Ifd0.Find(ExifTags.PhotoshopResources) is not { } stored)
        {
            return target;
        }

        IrbBlock irb;
        try
        {
            if (stored.IsDeferred && stored.Count > (ulong)options.Limits.MaxBlockBytes)
            {
                throw new ImageLimitExceededException(
                    $"The Photoshop resources take {stored.Count} bytes, past MaxBlockBytes ({options.Limits.MaxBlockBytes})."
                );
            }

            irb = IrbBlock.Parse(stored.ReadValue(source));
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException)
        {
            // With tag 33723 present the IRB is not the IPTC block, so it is kept as stored. Without it the IRB is
            // the IPTC block that did not read, which the writer lets an edit only remove or, with
            // ReplaceUnreadableBlocks, replace: it goes, IPTC now being tag 33723.
            bool isIptcBlock = file.Ifd0.Find(ExifTags.Iptc) is null;
            warnings.Add(
                new MetadataWarning(
                    MetadataWarningKind.Iptc,
                    stored.ValueOffset,
                    e.GetType().Name,
                    isIptcBlock
                        ? $"The Photoshop resources (tag 34377) hold the IPTC block and do not read, so the edit replacing or removing IPTC drops them: {e.Message}"
                        : $"The Photoshop resources (tag 34377) do not read, so they are kept as stored and their IPTC resource, if any, is unchanged: {e.Message}"
                )
            );
            return isIptcBlock ? target.Without(ExifIfdKind.Ifd0, ExifTags.PhotoshopResources) : target;
        }

        bool hadIptc = irb.Get(IptcResource) is not null;
        if (!hadIptc && irb.Get(IptcDigestResource) is null)
        {
            return target;
        }

        irb = irb.Without(IptcResource).Without(IptcDigestResource);
        if (iim is not null && hadIptc)
        {
            irb = irb.With(IptcResource, iim).With(IptcDigestResource, IrbBlock.Digest(iim));
        }

        byte[] bytes = irb.ToBytes();
        return bytes.Length == 0
            ? target.Without(ExifIfdKind.Ifd0, ExifTags.PhotoshopResources)
            : target.With(
                ExifIfdKind.Ifd0,
                ExifEntry.Create(
                    ExifTags.PhotoshopResources,
                    stored.Type is 1 or 7 ? stored.Type : (ushort)7,
                    (uint)bytes.Length,
                    bytes,
                    little
                )
            );
    }

    private static ExifData Block(ExifData target, ushort tag, ushort type, BlockAction action, byte[]? bytes, bool little) =>
        action switch
        {
            BlockAction.Replace => target.With(
                ExifIfdKind.Ifd0,
                ExifEntry.Create(tag, type, (uint)(bytes!.Length / (type == 4 ? 4 : 1)), bytes, little)
            ),
            BlockAction.Remove => target.Without(ExifIfdKind.Ifd0, tag),
            _ => target,
        };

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
            Fill(camera.Gps, raw.Gps),
            Fill(camera.Interop, raw.Interop),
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
