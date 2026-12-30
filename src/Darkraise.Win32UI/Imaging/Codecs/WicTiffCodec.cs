using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Win32UI.Imaging.Codecs;

/// <summary>
/// TIFF through the Windows Imaging Component. Encodes <see cref="PixelFormat.Bgra8"/> and <see cref="PixelFormat.Bgra16"/>
/// with <see cref="TiffEncoderOptions"/> or, given plain <see cref="EncoderOptions"/>, its defaults; WIC writes no
/// PackBits, so <see cref="TiffCompression.PackBits"/> is refused with <see cref="ArgumentException"/>.
/// </summary>
public sealed class WicTiffCodec : WicCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public WicTiffCodec()
        : base(
            new ImageFormatInfo("tiff", "TIFF", ["image/tiff"], [".tif", ".tiff"]),
            MetadataSupport.Exif | MetadataSupport.Xmp | MetadataSupport.Iptc,
            [PixelFormat.Bgra8, PixelFormat.Bgra16]
        ) { }

    /// <inheritdoc />
    public override int SniffLength => 4;

    // WIC reads classic TIFF only, so a BigTIFF header is left to the registry's known-signature table.
    /// <inheritdoc />
    public override bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith("II*\0"u8) || header.StartsWith("MM\0*"u8);

    private protected override ImageMetadata ReadBlocks(
        byte[] file,
        WicImage image,
        DecodeLimits limits,
        CancellationToken cancellationToken
    ) => ReadTiffBlocks(file, limits, cancellationToken);

    // WIC serialises a TIFF's EXIF as a bare directory with no header, and what else it hands over differs between
    // Windows builds, so a TIFF's blocks are read from the file itself. Best-effort: a file the module cannot read has
    // no blocks and a value over the limits is left out, because metadata never fails a WIC decode.
    internal static ImageMetadata ReadTiffBlocks(
        ReadOnlyMemory<byte> file,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        MetadataLimits defaults = MetadataLimits.Default;
        var options = new MetadataReadOptions
        {
            Limits = defaults with
            {
                MaxBlockBytes = Math.Min(defaults.MaxBlockBytes, limits.MaxMetadataBytes),
                MaxTotalBytes = Math.Min(defaults.MaxTotalBytes, limits.MaxMetadataBytes),
            },
        };
        try
        {
            using IByteSource source = ByteSource.FromMemory(file);
            ImageMetadata blocks = MetadataReader.Read(source, options, cancellationToken).ToBlocks();
            return new ImageMetadata(
                Exif: HoldsMetadata(blocks.Exif, options) ? blocks.Exif : null,
                Xmp: blocks.Xmp,
                Iptc: WithoutPadding(blocks.Iptc)
            );
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException or UnsupportedFormatException)
        {
            return new ImageMetadata();
        }
    }

    // The image's directory is EXIF's IFD0, so every TIFF has one; the resolution WIC writes into each file is not
    // metadata by itself.
    private static bool HoldsMetadata(byte[]? block, MetadataReadOptions options)
    {
        if (block is null || MetadataReader.Parse(new ImageMetadata(Exif: block), options).Exif is not { } exif)
            return false;
        return exif.ExifIfd is not null
            || exif.Gps is not null
            || exif.Interop is not null
            || exif.Ifd0.Entries.Any(entry =>
                entry.Tag is not (ExifTags.XResolution or ExifTags.YResolution or ExifTags.ResolutionUnit)
            );
    }

    // Tag 33723 is an array of LONGs, so writers pad the IIM with up to three zeros. They are cut only when the data
    // sets end cleanly right before them.
    private static byte[]? WithoutPadding(byte[]? iim)
    {
        if (iim is null)
            return null;
        ReadOnlySpan<byte> bytes = iim;
        int end = 0;
        while (end < bytes.Length && bytes[end] == 0x1C)
        {
            if (bytes.Length - end < 5)
                return iim;
            uint length = BinaryPrimitives.ReadUInt16BigEndian(bytes[(end + 3)..]);
            int start = end + 5;
            if ((length & 0x8000) != 0)
            {
                int lengthBytes = (int)(length & 0x7FFF);
                if (lengthBytes is 0 or > 4 || bytes.Length - start < lengthBytes)
                    return iim;
                length = 0;
                foreach (byte part in bytes.Slice(start, lengthBytes))
                    length = (length << 8) | part;
                start += lengthBytes;
            }
            if (length > bytes.Length - start)
                return iim;
            end = start + (int)length;
        }
        ReadOnlySpan<byte> rest = bytes[end..];
        return end > 0 && rest.Length is > 0 and < 4 && !rest.ContainsAnyExcept((byte)0) ? iim[..end] : iim;
    }

    private protected override byte[] EncodeFrame(
        WicEncoder encoder,
        ReadOnlySpan<byte> pixels,
        PixelBuffer frame,
        EncoderOptions options
    )
    {
        TiffCompression compression = (options as TiffEncoderOptions ?? new TiffEncoderOptions()).Compression;
        if (compression is not (TiffCompression.None or TiffCompression.Lzw or TiffCompression.Zip))
            throw new ArgumentException($"WIC's TIFF encoder does not write {compression} compression.", nameof(options));
        ImageMetadata? metadata = options.Metadata;
        // On some Windows builds WIC's TIFF encoder drops the blocks it is given, so it writes the pixels and the
        // orientation, and the blocks go into its file afterwards.
        byte[] file = encoder.EncodeWithBlocks(
            pixels,
            new SizeI(frame.Width, frame.Height),
            frame.Format == PixelFormat.Bgra16 ? TileFormat.Bgra16 : TileFormat.Bgra8,
            Wic.ContainerFormatTiff,
            frame.Orientation,
            null,
            null,
            compression,
            metadata?.Exif is not null,
            null,
            null,
            null
        );
        return metadata is null ? file : TiffMetadataEmbedder.Embed(file, metadata);
    }
}
