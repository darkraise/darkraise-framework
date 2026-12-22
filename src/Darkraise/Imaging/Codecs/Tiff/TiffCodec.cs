using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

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

    internal const string DirectoryDamagedCode = "tiff.directory-damaged";

    // A band holds at most this many rows and aims at this many bytes: the token is checked and the sink written once
    // a band.
    private const int BandRows = 256;
    private const int BandBytes = 1 << 20;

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
        return Describe(chain, limits, cancellationToken).Info;
    }

    /// <summary>
    /// Decodes one page into <paramref name="sink"/> in the format <see cref="Identify"/> names for it, in bands of at
    /// most 256 rows: strips in no compression, PackBits, LZW (both variants) or Deflate, with or without a predictor,
    /// at every bit depth and sample format of gray, RGB, palette and CMYK pages. An integer sample is scaled to the
    /// delivered depth by rounding to nearest, one of more than 16 bits becomes a 0-to-1 float, a signed one is read as
    /// unsigned after its sign bit is flipped, WhiteIsZero is inverted, and a float is delivered as stored. Of the extra
    /// samples only the first alpha one of a gray or RGB page is kept. The header carries the page's own size, format,
    /// orientation and ICC profile; the region and the target size are not used.
    /// </summary>
    /// <remarks>
    /// A strip that ends before its last row, lies past the end of the file or does not decompress fails the decode;
    /// the rows delivered before it stay delivered. Tiled and planar pages, CCITT and JPEG compression, YCbCr and Lab
    /// pages are refused with <see cref="UnsupportedFormatException"/>.
    /// </remarks>
    /// <param name="source">The encoded file.</param>
    /// <param name="request">The page and limits.</param>
    /// <param name="sink">Receives the header and the rows.</param>
    /// <param name="cancellationToken">Checked for each directory of the chain and before each band of rows.</param>
    /// <returns>
    /// What <see cref="Identify"/> returns, with the warnings <c>tiff.directory-damaged</c> when the chain ends early
    /// at a damaged directory and <c>tiff.metadata-ignored</c> when page 0's metadata was left out.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">The frame does not exist.</exception>
    /// <exception cref="MalformedFileException">The page's tags are inconsistent, or a strip is cut, out of the file or corrupt.</exception>
    /// <exception cref="UnsupportedFormatException">The page uses a feature the codec does not read; the message names it.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The page passes an image limit, its pixels and strip table pass <see cref="DecodeLimits.MaxDecompressedBytes"/>,
    /// or the compressed bytes read pass <see cref="DecodeLimits.MaxInputBytes"/>.
    /// </exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        DecodeLimits limits = request.Limits;
        TiffChain chain = TiffChain.Read(source, limits, cancellationToken);
        if (request.Frame < 0 || request.Frame >= chain.Pages.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Frame,
                $"The TIFF file holds {chain.Pages.Count} pages; frame {request.Frame} does not exist."
            );
        }

        (ImageInfo info, TiffPage first, string? ignored) = Describe(chain, limits, cancellationToken);
        TiffPage page =
            request.Frame == 0
                ? first
                : TiffPage.Read(chain.Reader, chain.Reader.ReadIfd(chain.Pages[request.Frame]), request.Frame, limits);
        RefuseUnread(page);
        byte[]? icc =
            request.Frame == 0
                ? info.IccProfile
                : TiffMetadataReader.Read(chain.Reader, page.Directory, limits, cancellationToken).Blocks.IccProfile;
        DecodeStrips(source, chain.Reader, page, icc, limits, sink, cancellationToken);

        List<DecodeWarning> warnings = [];
        if (chain.Damage is { } damage)
        {
            warnings.Add(new DecodeWarning(DirectoryDamagedCode, $"the pages end at a directory that cannot be read: {damage}"));
        }

        if (ignored is not null)
        {
            warnings.Add(new DecodeWarning(TiffMetadataReader.IgnoredCode, ignored));
        }

        return info with
        {
            Warnings = warnings,
        };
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

    private static (ImageInfo Info, TiffPage First, string? Ignored) Describe(
        TiffChain chain,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        TiffPage page = TiffPage.Read(chain.Reader, chain.First, 0, limits);
        (ImageMetadata blocks, string? ignored) = TiffMetadataReader.Read(chain.Reader, chain.First, limits, cancellationToken);
        var info = new ImageInfo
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
        return (info, page, ignored);
    }

    // What the decoder does not read is refused as a feature, as the tags D15 names are.
    private static void RefuseUnread(TiffPage page)
    {
        string? what =
            page.Tiled ? "tiled pages"
            : page.Planar ? "planar pages"
            : page.Compression is 2 or 3 or 4 ? "CCITT compression"
            : page.Compression == 7 ? "JPEG compression"
            : page.Model == TiffModel.YCbCr ? "YCbCr pages"
            : page.Model == TiffModel.Lab ? "CIELab pages"
            : null;
        if (what is not null)
        {
            throw new UnsupportedFormatException($"TIFF page {page.Index}: decoding {what} is not supported.");
        }
    }

    // D6 for strips: each strip is decoded row by row into one stored row, which the predictor and D3's mapping turn
    // into a row of the band delivered next.
    private static void DecodeStrips(
        IByteSource source,
        TiffReader reader,
        TiffPage page,
        byte[]? icc,
        DecodeLimits limits,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        var mapping = new TiffSampleRows(page);
        long storedBytes = mapping.StoredRowBytes(page.Width);
        TiffSegmentTable strips = TiffSegmentTable.Read(source, reader, page, storedBytes, limits);
        long rowBytes = (long)page.Width * page.Format.BytesPerPixel(0);
        if (storedBytes > Array.MaxLength || rowBytes > Array.MaxLength)
        {
            throw new ImageLimitExceededException(
                $"A row of TIFF page {page.Index} holds {Math.Max(storedBytes, rowBytes)} bytes, more than an array holds."
            );
        }

        int stride = (int)rowBytes;
        int bandRows = (int)Math.Clamp(BandBytes / rowBytes, 1, Math.Min(BandRows, page.Height));
        sink.Begin(
            new ImageHeader(
                new SizeI(page.Width, page.Height),
                page.Format,
                page.Orientation,
                icc,
                new RectI(0, 0, page.Width, page.Height)
            )
        );
        byte[] stored = CodecBuffers.Rent((int)storedBytes);
        byte[] scratch = page.Predictor == 3 ? CodecBuffers.Rent((int)storedBytes) : [];
        byte[] band = CodecBuffers.Rent(bandRows * stride);
        try
        {
            int y = 0;
            int filled = 0;
            for (int s = 0; s < page.SegmentsDown; s++)
            {
                int rows = Math.Min(page.SegmentHeight, page.Height - (s * page.SegmentHeight));
                using TiffSegmentDecoder strip = strips.Open(source, s, limits);
                for (int r = 0; r < rows; r++)
                {
                    if (filled == 0)
                    {
                        TiffCheckpoints.Check(TiffCheckpoint.Band, y, cancellationToken);
                    }

                    Span<byte> row = stored.AsSpan(0, (int)storedBytes);
                    strip.ReadRow(row);
                    TiffPredictor.Apply(
                        row,
                        page.Predictor,
                        page.BitsPerSample,
                        page.SamplesPerPixel,
                        reader.LittleEndian,
                        scratch
                    );
                    mapping.Convert(row, band.AsSpan(filled * stride, stride), page.Width);
                    filled++;
                    y++;
                    if (filled == bandRows)
                    {
                        sink.WriteRows(0, y - filled, filled, band.AsSpan(0, filled * stride), stride);
                        filled = 0;
                    }
                }

                strip.Finish();
            }

            if (filled > 0)
            {
                sink.WriteRows(0, y - filled, filled, band.AsSpan(0, filled * stride), stride);
            }
        }
        finally
        {
            CodecBuffers.Return(stored);
            if (scratch.Length > 0)
            {
                CodecBuffers.Return(scratch);
            }

            CodecBuffers.Return(band);
        }
    }
}
