using Darkraise.Imaging.Metadata.Exif;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Metadata.Containers;

// Canon CR3 (spec §4, read only): the moov box's Canon uuid box holds CMT1 (IFD0), CMT2 (the Exif IFD), CMT3 (the
// maker note) and CMT4 (the GPS IFD), each a TIFF structure of its own; the top-level XMP uuid box holds the packet.
internal sealed class Cr3Container : IMetadataContainer
{
    private const uint Moov = 0x6D6F6F76; // moov
    private const uint Cmt1 = 0x434D5431; // CMT1
    private const uint Cmt2 = 0x434D5432; // CMT2
    private const uint Cmt3 = 0x434D5433; // CMT3
    private const uint Cmt4 = 0x434D5434; // CMT4

    private static readonly Guid CanonBox = new("85c0b687-820f-11e0-8111-f4ce462b6a48");
    private static readonly Guid XmpBox = new("be7acfcb-97a9-42e8-9c71-999491e3afac");

    public string Id => "cr3";

    public ContainerScan Read(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken)
    {
        var collector = new BlockCollector(source, options, cancellationToken);
        var limits = options.Limits;
        var reader = IsoBmffReader.Open(
            source,
            new ContainerLimits(
                MaxNestingDepth: limits.MaxNestingDepth,
                MaxChainLength: limits.MaxIfds,
                MaxValueBytes: limits.MaxBlockBytes,
                MaxTotalBytes: limits.MaxTotalBytes,
                MaxEntries: limits.MaxBoxes
            ),
            cancellationToken
        );
        var top = reader.TopLevel();
        foreach (var box in top)
        {
            if (box.UserType == XmpBox)
            {
                collector.Locate(MetadataKinds.Xmp, box.Offset, box.Size);
                if (collector.Admit(MetadataWarningKind.Xmp, box.PayloadSize, box.Offset))
                {
                    collector.AddXmp(collector.Read(box.PayloadOffset, box.PayloadSize), box.Offset);
                }
            }
        }

        var moov = top.FirstOrDefault(b => b.Type == Moov);
        var canon =
            moov.Type == Moov
                ? reader.Children(moov).FirstOrDefault(b => b.UserType == CanonBox)
                : throw new MalformedFileException("The CR3 has no moov box.");
        if (canon.UserType != CanonBox)
        {
            throw new MalformedFileException($"The CR3's moov box at {moov.Offset} holds no Canon metadata box.");
        }

        ExifData? ifd0 = null,
            exif = null,
            gps = null;
        IsoBox? first = null;
        byte[]? note = null;
        foreach (var box in reader.Children(canon))
        {
            if (box.Type is not (Cmt1 or Cmt2 or Cmt3 or Cmt4))
            {
                continue;
            }

            collector.Locate(MetadataKinds.Exif, box.Offset, box.Size);
            if (!collector.Admit(MetadataWarningKind.Exif, box.PayloadSize, box.Offset))
            {
                continue;
            }

            if (box.Type == Cmt3)
            {
                note = collector.Read(box.PayloadOffset, box.PayloadSize);
                continue;
            }

            var read = ExifReader.Read(
                source,
                box.PayloadOffset,
                box.PayloadSize,
                options,
                isTiffFamily: false,
                collector.Warnings,
                cancellationToken
            );
            switch (box.Type)
            {
                case Cmt1:
                    (ifd0, first) = (read, box);
                    break;
                case Cmt2:
                    exif = read;
                    break;
                default:
                    gps = read;
                    break;
            }
        }

        if (Compose(ifd0, exif, gps, note, first) is { } model)
        {
            collector.SetExif(model, TiffContainer.LayOut(model, source, collector), model);
        }

        return collector.Scan(Id, top);
    }

    public MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("CR3 files are read only: their metadata is never rewritten.");

    // One model of the CMT boxes: each box's first IFD is the directory it holds. CMT3 is a TIFF structure whose
    // offsets count from its own header, so its note moves freely; it has no Exif IFD entry, so ToBlocks leaves it out.
    private static ExifData? Compose(ExifData? ifd0, ExifData? exif, ExifData? gps, byte[]? note, IsoBox? first)
    {
        var any = ifd0 ?? exif ?? gps;
        if (any is null)
        {
            return null;
        }

        var directory = ifd0?.Ifd0 ?? ExifDirectory.Empty;
        string? make = directory.Find(ExifTags.Make) is { } m && m.TryGetAscii(out string text) ? text : null;
        var makerNote = note is null
            ? null
            : new ExifMakerNote(note, MakerNotes.Recognise(note, make).Vendor, MakerNoteOffsetBase.Self, 0);
        var origin = first is { } box ? new ExifOrigin(box.PayloadOffset, box.PayloadSize, IsTiffFamily: true, []) : null;
        return new ExifData(
            any.ByteOrder,
            directory,
            exifIfd: exif?.Ifd0,
            gps: gps?.Ifd0,
            makerNote: makerNote,
            isIncomplete: (ifd0?.IsIncomplete ?? false) || (exif?.IsIncomplete ?? false) || (gps?.IsIncomplete ?? false),
            origin: origin
        );
    }
}
