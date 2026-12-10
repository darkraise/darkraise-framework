using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Metadata.Containers;

// The WebP walk: every top-level chunk (up to the sequence failure) and the VP8X flags when the file has a VP8X.
internal sealed record WebPScan(IReadOnlyList<RiffChunk> Chunks, byte? Vp8xFlags);

// WebP (spec §4) through RiffReader: the VP8X flags, ICCP, EXIF (with or without a leading Exif\0\0) and XMP.
internal sealed class WebPContainer : IMetadataContainer
{
    private const uint Webp = 0x50424557; // WEBP
    private const uint Vp8x = 0x58385056; // VP8X
    private const uint Iccp = 0x50434349; // ICCP
    private const uint Exif = 0x46495845; // EXIF
    private const uint Xmp = 0x20504D58; // "XMP "

    private static ReadOnlySpan<byte> ExifPrefix => "Exif\0\0"u8;

    public string Id => "webp";

    public ContainerScan Read(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken)
    {
        var collector = new BlockCollector(source, options, cancellationToken);
        var limits = options.Limits;
        var reader = RiffReader.Open(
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
        if (reader.FormType != Webp)
        {
            throw new MalformedFileException("The RIFF file is not a WebP.");
        }

        var chunks = new List<RiffChunk>();
        try
        {
            foreach (var chunk in reader.Chunks())
            {
                chunks.Add(chunk);
            }
        }
        catch (MalformedFileException e)
        {
            long at = chunks.Count == 0 ? 12 : chunks[^1].DataOffset + chunks[^1].Size + (chunks[^1].Size & 1);
            collector.ContainerFailure(at, e);
        }

        byte? flags = null;
        bool exif = false,
            icc = false,
            xmp = false;
        Span<byte> prefix = stackalloc byte[6];
        foreach (var chunk in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long offset = chunk.DataOffset - 8;
            switch (chunk.Id)
            {
                case Vp8x when flags is null && chunk.Size >= 1:
                    flags = collector.Read(chunk.DataOffset, 1)[0];
                    break;
                case Iccp when !icc:
                    icc = true;
                    collector.Locate(MetadataKinds.Icc, offset, chunk.Size + 8);
                    if (collector.Admit(MetadataWarningKind.Icc, chunk.Size, offset))
                    {
                        collector.AddIcc(collector.Read(chunk.DataOffset, chunk.Size));
                    }

                    break;
                case Exif when !exif:
                    exif = true;
                    collector.Locate(MetadataKinds.Exif, offset, chunk.Size + 8);
                    int skip = reader.ReadData(chunk, prefix) == 6 && prefix.SequenceEqual(ExifPrefix) ? 6 : 0;
                    if (collector.Admit(MetadataWarningKind.Exif, chunk.Size - skip, offset))
                    {
                        collector.AddExif(chunk.DataOffset + skip, chunk.Size - skip, offset);
                    }

                    break;
                case Xmp when !xmp:
                    xmp = true;
                    collector.Locate(MetadataKinds.Xmp, offset, chunk.Size + 8);
                    if (collector.Admit(MetadataWarningKind.Xmp, chunk.Size, offset))
                    {
                        collector.AddXmp(collector.Read(chunk.DataOffset, chunk.Size), offset);
                    }

                    break;
            }
        }

        return collector.Scan(Id, new WebPScan(chunks, flags));
    }

    public MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("Rewriting WebP metadata is not supported yet.");
}
