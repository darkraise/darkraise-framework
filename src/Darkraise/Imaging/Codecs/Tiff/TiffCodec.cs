using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Tiff;

/// <summary>
/// The TIFF codec: reads classic TIFF and BigTIFF in either byte order. The pages of a file are its frames: the
/// directories of the main chain, in order, as libtiff counts them; SubIFDs are not pages. A loop ends the chain where it
/// closes, and a later directory that cannot be read ends it after the pages before it.
/// </summary>
/// <remarks>
/// <see cref="Identify"/> describes page 0. A file whose page 0 uses a feature the codec does not read (old-style JPEG,
/// the log, CFA and linear raw photometrics, 64-bit or complex samples, an ink set other than CMYK, a different bit depth
/// per sample) is refused with <see cref="UnsupportedFormatException"/>, so it opens at no page.
/// </remarks>
public sealed class TiffCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public TiffCodec() { }

    private static readonly ImageFormatInfo Info = new("tiff", "TIFF", ["image/tiff"], [".tif", ".tiff"]);

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => [];

    /// <inheritdoc />
    public MetadataSupport MetadataSupport =>
        MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp | MetadataSupport.Iptc;

    /// <inheritdoc />
    public int SniffLength => 4;

    /// <summary>Whether <paramref name="header"/> starts a classic TIFF or a BigTIFF file, in either byte order.</summary>
    /// <param name="header">The first bytes of the source.</param>
    /// <returns>True for "II*\0", "MM\0*", "II+\0" and "MM\0+".</returns>
    public bool Sniff(ReadOnlySpan<byte> header) =>
        header.StartsWith("II*\0"u8)
        || header.StartsWith("MM\0*"u8)
        || header.StartsWith("II+\0"u8)
        || header.StartsWith("MM\0+"u8);

    /// <summary>
    /// Describes page 0: its size, the format it decodes to, its bit depth, orientation and metadata, and the number of
    /// pages. The ICC profile, XMP and IPTC are page 0's tags as stored, IPTC without the zeros that pad its LONG array;
    /// the EXIF block is laid out from page 0's directory without its image-data tags, with its Exif, GPS and Interop
    /// directories, and is null when it would hold only resolution tags. Metadata that cannot be read is left out.
    /// </summary>
    /// <param name="source">The encoded file.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Checked for each directory of the chain.</param>
    /// <returns>Page 0's description, with <see cref="ImageInfo.FrameCount"/> the number of pages.</returns>
    /// <exception cref="MalformedFileException">The header or the first directory cannot be read, or page 0's tags are inconsistent.</exception>
    /// <exception cref="UnsupportedFormatException">Page 0 uses a feature the codec does not read; the message names the tag and value.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The chain holds more than <see cref="DecodeLimits.MaxFrames"/> directories, its entries or the metadata pass
    /// <see cref="DecodeLimits.MaxMetadataBytes"/>, or page 0 passes an image limit or has more than 16 samples a pixel.
    /// </exception>
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        TiffChain chain = TiffChain.Read(source, limits, cancellationToken);
        TiffPage page = TiffPage.Read(chain.Reader, chain.First, 0, limits);
        (ImageMetadata blocks, _) = TiffMetadataReader.Read(chain.Reader, chain.First, limits, cancellationToken);
        return new ImageInfo
        {
            FormatId = Info.Id,
            Width = page.Width,
            Height = page.Height,
            PixelFormat = page.Format,
            BitsPerSample = page.BitsPerSample,
            FrameCount = chain.Pages.Count,
            Orientation = page.Orientation,
            IccProfile = blocks.IccProfile,
            Exif = blocks.Exif,
            Xmp = blocks.Xmp,
            Iptc = blocks.Iptc,
        };
    }

    /// <summary>Refuses every page: the codec identifies TIFF pages but does not decode their pixels.</summary>
    /// <param name="source">The encoded file.</param>
    /// <param name="request">The frame and limits.</param>
    /// <param name="sink">Not written to.</param>
    /// <param name="cancellationToken">Checked for each directory of the chain.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The frame does not exist.</exception>
    /// <exception cref="UnsupportedFormatException">The page is identified; its pixels are not decoded.</exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        TiffChain chain = TiffChain.Read(source, request.Limits, cancellationToken);
        if (request.Frame < 0 || request.Frame >= chain.Pages.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Frame,
                $"The TIFF file holds {chain.Pages.Count} pages; frame {request.Frame} does not exist."
            );
        }

        TiffPage page = TiffPage.Read(
            chain.Reader,
            request.Frame == 0 ? chain.First : chain.Reader.ReadIfd(chain.Pages[request.Frame]),
            request.Frame,
            request.Limits
        );
        throw new UnsupportedFormatException($"TIFF page {page.Index}: decoding its pixels is not supported.");
    }

    /// <summary>Not supported: the codec does not encode.</summary>
    /// <param name="frames">Not read.</param>
    /// <param name="output">Not written to.</param>
    /// <param name="options">Not read.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <exception cref="NotSupportedException">Always.</exception>
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("The TIFF codec does not encode.");
}
