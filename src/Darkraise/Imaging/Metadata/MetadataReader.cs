using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata.Containers;
using Darkraise.IO;

namespace Darkraise.Imaging.Metadata;

/// <summary>Reads the EXIF, XMP, IPTC and ICC blocks of an image file, or of a block set, without decoding pixels.</summary>
public static class MetadataReader
{
    private static readonly IMetadataContainer[] Containers =
    [
        new JpegContainer(),
        new PngContainer(),
        new WebPContainer(),
        new GifContainer(),
        new TiffContainer(),
        new HeifContainer("heif"),
        new HeifContainer("avif"),
        new JxlContainer(),
        new Cr3Container(),
        new RafContainer(),
    ];

    /// <summary>Locates and parses the metadata blocks of a file.</summary>
    /// <param name="source">The file's bytes.</param>
    /// <param name="options">The limits and the strictness of the read; <see cref="MetadataReadOptions.Default"/> when null.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The file's blocks, with a warning for each block a lenient read dropped.</returns>
    /// <exception cref="UnsupportedFormatException">The file is not a container the module reads.</exception>
    /// <exception cref="MalformedFileException">
    /// The locating structure is broken, or, in a strict read, any block or the element sequence is.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">A structural limit is passed, or, in a strict read, any limit.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    public static MetadataSet Read(
        IByteSource source,
        MetadataReadOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        return Scan(source, options ?? MetadataReadOptions.Default, cancellationToken).Set;
    }

    /// <summary>Parses raw blocks, such as a codec's <see cref="ImageMetadata"/>, with the module's block readers.</summary>
    /// <param name="blocks">The blocks: EXIF from its byte-order mark, the XMP packet, bare IPTC-IIM, the ICC profile.</param>
    /// <param name="options">The limits and the strictness of the read; <see cref="MetadataReadOptions.Default"/> when null.</param>
    /// <returns>The parsed blocks with <see cref="MetadataSet.ContainerId"/> null; warning offsets are block-relative.</returns>
    /// <exception cref="MalformedFileException">In a strict read, a block does not parse.</exception>
    /// <exception cref="ImageLimitExceededException">A structural limit is passed, or, in a strict read, any limit.</exception>
    public static MetadataSet Parse(ImageMetadata blocks, MetadataReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        options ??= MetadataReadOptions.Default;
        using var empty = ByteSource.FromMemory(ReadOnlyMemory<byte>.Empty);
        var collector = new BlockCollector(empty, options, CancellationToken.None);
        if (blocks.Exif is { } exif && collector.Admit(MetadataWarningKind.Exif, exif.Length, 0))
        {
            collector.AddExifBytes(exif, 0, listThumbnails: true);
        }

        if (blocks.Xmp is { } xmp && collector.Admit(MetadataWarningKind.Xmp, xmp.Length, 0))
        {
            collector.AddXmp(xmp, 0);
        }

        if (blocks.Iptc is { } iptc && collector.Admit(MetadataWarningKind.Iptc, iptc.Length, 0))
        {
            collector.AddIim(iptc, 0, standard: true);
        }

        if (blocks.IccProfile is { } icc && collector.Admit(MetadataWarningKind.Icc, icc.Length, 0))
        {
            collector.AddIcc(icc);
        }

        return collector.Build(null);
    }

    internal static IMetadataContainer Container(string id) =>
        Array.Find(Containers, c => c.Id == id)
        ?? throw new UnsupportedFormatException($"Reading metadata from a {id} container is not supported.");

    internal static ContainerScan Scan(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Span<byte> header = stackalloc byte[ContainerSniffer.HeaderLength];
        int read = source.ReadAt(0, header);
        string id =
            ContainerSniffer.Identify(header[..read])
            ?? throw new UnsupportedFormatException("The file is not a container the metadata module reads.");
        foreach (var container in Containers)
        {
            if (container.Id == id)
            {
                return container.Read(source, options, cancellationToken);
            }
        }

        throw new UnsupportedFormatException($"Reading metadata from a {id} container is not supported.");
    }
}
