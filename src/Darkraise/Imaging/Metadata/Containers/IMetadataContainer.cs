using Darkraise.IO;

namespace Darkraise.Imaging.Metadata.Containers;

// One container format's metadata adapter: Read locates and parses the blocks, Rewrite copies the source with the
// resolved edit applied. Rewrite copies from scan.Source, never writes to it, returns the maker note's outcome when it
// wrote an EXIF block holding one (else null) and adds layout warnings to warnings.
internal interface IMetadataContainer
{
    string Id { get; }

    ContainerScan Read(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken);

    MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    );
}
