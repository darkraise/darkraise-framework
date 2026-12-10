using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Metadata.Containers;

// Fujifilm RAF (spec §4, read only): the header names the embedded JPEG by its offset and length (big-endian, at
// 0x54), and that JPEG's blocks are the file's, stored whole.
internal sealed class RafContainer : IMetadataContainer
{
    private const int JpegPointer = 0x54;

    private static ReadOnlySpan<byte> Magic => "FUJIFILMCCD-RAW"u8;

    public string Id => "raf";

    public ContainerScan Read(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken)
    {
        var collector = new BlockCollector(source, options, cancellationToken);
        Span<byte> header = stackalloc byte[JpegPointer + 8];
        if (source.ReadAt(0, header) != header.Length || !header.StartsWith(Magic))
        {
            throw new MalformedFileException("The RAF header is shorter than its JPEG pointer or lacks its magic.");
        }

        long at = BinaryPrimitives.ReadUInt32BigEndian(header[JpegPointer..]);
        long length = BinaryPrimitives.ReadUInt32BigEndian(header[(JpegPointer + 4)..]);
        if (length == 0 || at > source.Length || length > source.Length - at)
        {
            throw new MalformedFileException(
                $"The RAF's JPEG at {at} with {length} bytes is not inside the {source.Length}-byte file."
            );
        }

        var scan = JpegContainer.Collect(source, at, at + length, collector, options, cancellationToken);
        return collector.Scan(Id, scan);
    }

    public MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("RAF files are read only: their metadata is never rewritten.");
}
