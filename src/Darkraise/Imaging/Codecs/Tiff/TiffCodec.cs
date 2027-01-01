using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Tiff;

/// <summary>
/// The TIFF codec: reads classic TIFF and BigTIFF in either byte order, and writes one page of classic TIFF. The pages
/// of a file are its frames: the directories of the main chain, in order, as libtiff counts them; SubIFDs are not
/// pages. A loop ends the chain where it closes, and a later directory that cannot be read ends it after the pages
/// before it.
/// </summary>
/// <remarks>
/// <see cref="Identify"/> describes page 0. A file whose page 0 uses a feature the codec does not read is refused with
/// <see cref="UnsupportedFormatException"/>, so it opens at no page. It reads the compressions none, PackBits, LZW,
/// Deflate, JPEG (7, not the old-style 6) and CCITT (2, 3 and 4); the photometrics gray, RGB, palette, CMYK, YCbCr,
/// CIELab and ICCLab; and integer or float samples of up to 32 bits, one depth for every sample. The engine's README
/// lists the combinations of these that it refuses, such as CMYK of floats or above 16 bits.
/// </remarks>
public sealed class TiffCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public TiffCodec() { }

    internal const string DirectoryDamagedCode = "tiff.directory-damaged";

    internal const string FaxDamagedCode = "tiff.fax-damaged";

    internal const string JpegDamagedCode = "tiff.jpeg-damaged";

    // A band holds at most this many rows and aims at this many bytes: the token is checked once a band, and a strip
    // page's sink written once a band. A tile's band counts its stored bytes, since rows below the image are decoded too.
    private const int BandRows = 256;
    private const int BandBytes = 1 << 20;

    private static readonly ImageFormatInfo Info = new("tiff", "TIFF", ["image/tiff"], [".tif", ".tiff"]);

    // What EncodeFormats hands out: a caller that casts the list back cannot rewrite the array the encoder checks.
    private static readonly IReadOnlyList<PixelFormat> EncodedList = Array.AsReadOnly(TiffEncoder.Formats);

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities =>
        CodecCapabilities.Decode | CodecCapabilities.Encode | CodecCapabilities.MultiFrameDecode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => EncodedList;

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
    /// Decodes one page into <paramref name="sink"/> in the format <see cref="Identify"/> names for it, in bands of rows:
    /// strips and tiles, chunky and planar, in no compression, PackBits, LZW (both variants) or Deflate, with or without
    /// a predictor, in CCITT RLE, Group 3 (one- and two-dimensional) or Group 4, or in JPEG, at every bit depth and
    /// sample format of gray, RGB, palette, CMYK, YCbCr and Lab pages. An integer sample is scaled to the delivered depth
    /// by rounding to nearest, one of more than 16 bits becomes a 0-to-1 float, a signed one is read as unsigned after
    /// its sign bit is flipped, WhiteIsZero is inverted, and a float is delivered as stored. Of the extra samples only the
    /// first alpha one of a gray or RGB page is kept. YCbCr is converted to 8-bit RGB with libtiff's tables, the page's
    /// coefficients and reference black and white, chroma replicated; chunky YCbCr in JPEG is converted by the JPEG
    /// decoder. Lab is delivered in the encoding the colour module reads (8-bit L over 0 to 255 with a and b offset by
    /// 128, 16-bit L over 0 to 65535 with a and b offset by 32768 in units of 1/257), and to a sink that chooses a
    /// format it is also offered as RGB of either depth, converted from D50 Lab to sRGB, without the page's ICC profile.
    /// The header carries the page's own size, format, orientation and ICC profile, and as its extent the page's
    /// intersection with the region; the target size is not used.
    /// </summary>
    /// <remarks>
    /// A strip or tile that ends before its last row, lies past the end of the file or does not decompress fails the
    /// decode; the rows delivered before it stay delivered. CCITT data recovers as libtiff recovers it: a damaged line is
    /// completed and decoding goes on, and the lines after a premature end are zero samples. JPEG data recovers as the
    /// JPEG decoder recovers it, a frame smaller than its strip or tile leaves zero samples, and the last strip's frame
    /// may be as tall as a whole strip and is cropped; a frame larger than its strip or tile, or with another component
    /// count or precision than the page, fails the decode.
    /// </remarks>
    /// <param name="source">The encoded file.</param>
    /// <param name="request">The page, the region in that page's coordinates, and the limits.</param>
    /// <param name="sink">Receives the header and the rows.</param>
    /// <param name="cancellationToken">
    /// Checked for each directory read, before each tile, before each band of rows, a tile's included, and before each line
    /// of CCITT data.
    /// </param>
    /// <returns>
    /// What <see cref="Identify"/> returns, with the warnings <c>tiff.directory-damaged</c> when the chain ends early
    /// at a damaged directory, <c>tiff.metadata-ignored</c> when page 0's metadata was left out, <c>tiff.fax-damaged</c>
    /// once for each page whose CCITT data is damaged, and <c>tiff.jpeg-damaged</c> once for each page with a damaged
    /// JPEG segment or a frame that does not fill its segment.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">The frame does not exist, or the region misses the page.</exception>
    /// <exception cref="MalformedFileException">The page's tags are inconsistent, or a strip or tile is cut, out of the file or corrupt.</exception>
    /// <exception cref="UnsupportedFormatException">The page uses a feature the codec does not read; the message names it.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The page passes an image limit, its pixels and segment table pass <see cref="DecodeLimits.MaxDecompressedBytes"/>
    /// alone or with a JPEG segment's coefficient store or a JPEG tile's decoded samples while they are held, the bytes
    /// read pass <see cref="DecodeLimits.MaxInputBytes"/>, or a JPEG strip or tile holds more pixels than the larger of
    /// <see cref="DecodeLimits.MaxPixels"/> and 1,048,576.
    /// </exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        return Deliver(source, request, new OneFrameSink(sink), all: false, cancellationToken);
    }

    /// <summary>
    /// Decodes the pages from <see cref="DecodeRequest.Frame"/> on, in order, each as <see cref="Decode"/> delivers it,
    /// at its own size and with a zero delay. The pages delivered are charged together: what they decompress or deliver
    /// against <see cref="DecodeLimits.MaxDecompressedBytes"/>, each page's before it begins, and the bytes read for
    /// them against <see cref="DecodeLimits.MaxInputBytes"/>.
    /// </summary>
    /// <param name="source">The encoded file.</param>
    /// <param name="request">The first page, the region in each page's own coordinates, and the limits.</param>
    /// <param name="sink">Receives each page; a page it declines ends the decode.</param>
    /// <param name="cancellationToken">
    /// Checked for each directory read, before each tile, before each band of rows, a tile's included, and before each line
    /// of CCITT data.
    /// </param>
    /// <returns>What <see cref="Decode"/> returns.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The first page does not exist, or the region misses a page; the pages before that one were delivered.
    /// </exception>
    /// <exception cref="MalformedFileException">A page's tags are inconsistent, or a strip or tile is cut, out of the file or corrupt.</exception>
    /// <exception cref="UnsupportedFormatException">A page uses a feature the codec does not read; the pages before it were delivered.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// A page passes an image limit, or takes the bytes decompressed or read past the limit; the pages before it were
    /// delivered.
    /// </exception>
    public ImageInfo DecodeFrames(IByteSource source, DecodeRequest request, IFrameSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        return Deliver(source, request, sink, all: true, cancellationToken);
    }

    /// <summary>
    /// Encodes one frame as a page of classic little-endian TIFF in chunky strips of about 256 KiB before compression:
    /// gray or RGB, 8 or 16 bits a sample, with straight alpha as an unassociated extra sample (2), BGR stored as RGB.
    /// LZW and Deflate are written with the horizontal predictor (2). The frame's orientation goes to the Orientation tag
    /// when it is not 1. The ICC profile, XMP and IPTC are stored as given, IPTC padded to its LONG array. Of the EXIF
    /// block, the image's directory takes only the entries that describe the photograph (document name, description,
    /// make, model, resolution, page name, software, date and time, artist, host computer, white point, primaries,
    /// YCbCr coefficients and positioning, reference black and white, rating, copyright and the Windows XP tags), and
    /// the Exif, GPS and Interop directories everything but their pointers and the maker note; an EXIF block or entry
    /// that cannot be read is left out. Without the EXIF block's resolution the file says 96 dpi.
    /// </summary>
    /// <remarks>
    /// Options that are not <see cref="TiffEncoderOptions"/> encode with its defaults and their own metadata. The frame
    /// is read before a second one is asked for, and nothing is written when the encode is refused.
    /// </remarks>
    /// <param name="frames">One frame, in one of <see cref="EncodeFormats"/>.</param>
    /// <param name="output">Receives the file.</param>
    /// <param name="options">The compression and metadata.</param>
    /// <param name="cancellationToken">Checked before each strip.</param>
    /// <exception cref="ArgumentException">
    /// There is no frame or more than one, the frame is outside <see cref="EncodeFormats"/>, the compression is not a
    /// <see cref="TiffCompression"/> member, or the file would pass the 4 GiB a TIFF file can hold.
    /// </exception>
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        TiffEncoder.Encode(
            frames,
            output,
            options as TiffEncoderOptions ?? new TiffEncoderOptions { Metadata = options.Metadata },
            cancellationToken
        );
    }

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

    // Every page from the one the request names on, or that page alone. A page's segment table and its charge come
    // before its sink is asked for, its ICC profile before its header.
    private static ImageInfo Deliver(
        IByteSource source,
        DecodeRequest request,
        IFrameSink sink,
        bool all,
        CancellationToken cancellationToken
    )
    {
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
        var budget = new TiffBudget(limits);
        List<DecodeWarning> pageWarnings = [];
        int last = all ? chain.Pages.Count - 1 : request.Frame;
        for (int index = request.Frame; index <= last; index++)
        {
            TiffPage page = first;
            if (index > 0)
            {
                TiffCheckpoints.Check(TiffCheckpoint.Directory, index, cancellationToken);
                page = TiffPage.Read(chain.Reader, chain.Reader.ReadIfd(chain.Pages[index]), index, limits, budget);
            }

            var whole = new RectI(0, 0, page.Width, page.Height);
            RectI extent = request.Region is { } region ? RectI.Intersect(region, whole) : whole;
            if (extent.IsEmpty)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    $"The region {request.Region} misses TIFF page {index}, which is {page.Width}x{page.Height}."
                );
            }

            var raster = new PageRaster(source, chain.Reader, page, budget, limits);
            byte[]? icc =
                index == 0
                    ? info.IccProfile
                    : TiffMetadataReader.ReadIccProfile(chain.Reader, page.Directory, limits, budget, cancellationToken);
            IPixelSink? pixels = sink.BeginFrame(index, TimeSpan.Zero);
            if (pixels is null)
            {
                break;
            }

            IPixelSink target = extent == whole ? pixels : new CroppingSink(pixels, extent);
            PixelFormat format = page.Format;
            IReadOnlyList<PixelFormat> offers = PageRaster.Offers(page);
            if (offers.Count > 1 && target is IFormatChoosingSink chooser)
            {
                PixelFormat chosen = chooser.ChooseFormat(page.Format, offers);
                format = offers.Contains(chosen) ? chosen : page.Format;
            }

            // Lab converted to sRGB (D4) is no longer described by the page's profile.
            byte[]? profile = format == page.Format ? icc : null;
            var header = new ImageHeader(new SizeI(page.Width, page.Height), format, page.Orientation, profile, whole);
            raster.Decode(header, target, cancellationToken);
            if (raster.FaxDamage is { } damage)
            {
                pageWarnings.Add(
                    new DecodeWarning(
                        FaxDamagedCode,
                        $"{damage}; the page's damaged lines are completed as libtiff completes them, and the lines after a premature end are zero samples"
                    )
                );
            }

            if (raster.JpegDamage is { } jpegDamage)
            {
                pageWarnings.Add(
                    new DecodeWarning(
                        JpegDamagedCode,
                        $"{jpegDamage}; the page's samples there are what the JPEG decoder recovered, or zero where it gave none"
                    )
                );
            }
        }

        List<DecodeWarning> warnings = [];
        if (chain.Damage is { } chainDamage)
        {
            warnings.Add(
                new DecodeWarning(DirectoryDamagedCode, $"the pages end at a directory that cannot be read: {chainDamage}")
            );
        }

        if (ignored is not null)
        {
            warnings.Add(new DecodeWarning(TiffMetadataReader.IgnoredCode, ignored));
        }

        warnings.AddRange(pageWarnings);

        return info with
        {
            Warnings = warnings,
        };
    }

    // Decode delivers only the page the request names, the one page Deliver begins.
    private sealed class OneFrameSink(IPixelSink sink) : IFrameSink
    {
        public IPixelSink BeginFrame(int index, TimeSpan delay) => sink;
    }

    // Narrows a page's rows to the extent the region keeps: the rows and columns outside it are dropped.
    private sealed class CroppingSink(IPixelSink inner, RectI extent) : IFormatChoosingSink
    {
        private int _pixelBytes;

        public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available) =>
            inner is IFormatChoosingSink chooser ? chooser.ChooseFormat(native, available) : native;

        public void Begin(ImageHeader header)
        {
            _pixelBytes = header.Format.BytesPerPixel(0);
            inner.Begin(header with { Extent = extent });
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            int first = Math.Max(y, extent.Y);
            int end = Math.Min(y + rowCount, extent.Bottom);
            if (first >= end)
            {
                return;
            }

            int offset = ((first - y) * stride) + (extent.X * _pixelBytes);
            int length = ((end - first - 1) * stride) + (extent.Width * _pixelBytes);
            inner.WriteRows(plane, first - extent.Y, end - first, rows.Slice(offset, length), stride);
        }
    }

    // D6: a page's strips or tiles, each decoded row by row with one resumable decoder a plane into one stored row,
    // which the predictor and D3's mapping turn into delivered pixels. Strips are delivered in bands of rows; tiles
    // are decoded one at a time into a row of tiles, which holds only the part of it inside the image, every row of
    // a tile read so that a damaged one fails as it does in libtiff. Building it reads the segment table and charges
    // the page (D14).
    private sealed class PageRaster
    {
        private readonly IByteSource _source;
        private readonly TiffPage _page;
        private readonly bool _littleEndian;
        private readonly TiffSegmentTable _segments;
        private readonly int _storedBytes;
        private readonly int _tileBandRows;
        private TiffSampleRows _mapping;
        private int _pixelBytes;
        private int _stride;
        private int _bandRows;

        public PageRaster(IByteSource source, TiffReader reader, TiffPage page, TiffBudget budget, DecodeLimits limits)
        {
            _source = source;
            _page = page;
            _littleEndian = reader.LittleEndian;
            _mapping = new TiffSampleRows(page, page.Format);
            int pixelBytes = Offers(page).Max(format => format.BytesPerPixel(0));
            _segments = TiffSegmentTable.Read(
                source,
                reader,
                page,
                _mapping.SegmentRowBytes,
                _mapping.RowsPerStored,
                pixelBytes,
                budget,
                limits
            );
            long stored = _mapping.SegmentRowBytes * _mapping.Planes;
            long stride = (long)page.Width * pixelBytes;
            long largest = Math.Max(stored, stride * BandRowsFor(stride));
            if (largest > Array.MaxLength)
            {
                throw new ImageLimitExceededException(
                    $"TIFF page {page.Index} needs a buffer of {largest} bytes for its {(page.Tiled ? "row of tiles" : "rows")}, more than an array holds."
                );
            }

            _storedBytes = (int)stored;
            _tileBandRows = (int)Math.Clamp(BandBytes / stored, 1, BandRows);
        }

        public string? FaxDamage => _segments.FaxDamage;

        public string? JpegDamage => _segments.JpegDamage;

        // D4: a Lab page is also offered as RGB of its own depth and then of the other, converted to sRGB in the codec.
        public static IReadOnlyList<PixelFormat> Offers(TiffPage page)
        {
            if (page.Model != TiffModel.Lab)
            {
                return [page.Format];
            }

            bool eight = page.Format.SampleType == SampleType.UInt8;
            return [page.Format, eight ? PixelFormat.Rgb8 : PixelFormat.Rgb16, eight ? PixelFormat.Rgb16 : PixelFormat.Rgb8];
        }

        // header.Format is the page's format or one of its offers.
        public void Decode(ImageHeader header, IPixelSink sink, CancellationToken cancellationToken)
        {
            if (header.Format != _page.Format)
            {
                _mapping = new TiffSampleRows(_page, header.Format);
            }

            _pixelBytes = header.Format.BytesPerPixel(0);
            _stride = _page.Width * _pixelBytes;
            _bandRows = (int)BandRowsFor(_stride);
            sink.Begin(header);
            byte[] stored = CodecBuffers.Rent(_storedBytes);
            byte[] scratch = _page.Predictor == 3 ? CodecBuffers.Rent((int)_mapping.SegmentRowBytes) : [];
            byte[] band = CodecBuffers.Rent(_bandRows * _stride);
            try
            {
                if (_page.Tiled)
                {
                    DecodeTiles(sink, stored, scratch, band, cancellationToken);
                }
                else
                {
                    DecodeStrips(sink, stored, scratch, band, cancellationToken);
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

        private long BandRowsFor(long stride) =>
            _page.Tiled
                ? Math.Min(_page.SegmentHeight, _page.Height)
                : Math.Clamp(BandBytes / stride, 1, Math.Min(BandRows, _page.Height));

        private void DecodeStrips(
            IPixelSink sink,
            byte[] stored,
            byte[] scratch,
            byte[] band,
            CancellationToken cancellationToken
        )
        {
            var decoders = new TiffSegmentDecoder?[_mapping.Planes];
            int y = 0;
            int filled = 0;
            for (int s = 0; s < _page.SegmentsDown; s++)
            {
                int rows = Math.Min(_page.SegmentHeight, _page.Height - (s * _page.SegmentHeight));
                try
                {
                    Open(decoders, s, _page.SegmentsDown, cancellationToken);
                    for (int r = 0; r < rows; r++)
                    {
                        if (filled == 0)
                        {
                            TiffCheckpoints.Check(TiffCheckpoint.Band, y, cancellationToken);
                        }

                        int unitRow = r % _mapping.RowsPerStored;
                        if (unitRow == 0)
                        {
                            ReadRow(decoders, stored, scratch);
                        }

                        _mapping.Convert(stored, band.AsSpan(filled * _stride, _stride), _page.Width, unitRow);
                        filled++;
                        y++;
                        if (filled == _bandRows)
                        {
                            sink.WriteRows(0, y - filled, filled, band.AsSpan(0, filled * _stride), _stride);
                            filled = 0;
                        }
                    }

                    Finish(decoders);
                }
                finally
                {
                    Close(decoders);
                }
            }

            if (filled > 0)
            {
                sink.WriteRows(0, y - filled, filled, band.AsSpan(0, filled * _stride), _stride);
            }
        }

        private void DecodeTiles(IPixelSink sink, byte[] stored, byte[] scratch, byte[] band, CancellationToken cancellationToken)
        {
            var decoders = new TiffSegmentDecoder?[_mapping.Planes];
            long perPlane = (long)_page.SegmentsAcross * _page.SegmentsDown;
            for (int ty = 0; ty < _page.SegmentsDown; ty++)
            {
                int y = ty * _page.SegmentHeight;
                int rows = Math.Min(_page.SegmentHeight, _page.Height - y);
                for (int tx = 0; tx < _page.SegmentsAcross; tx++)
                {
                    long tile = ((long)ty * _page.SegmentsAcross) + tx;
                    TiffCheckpoints.Check(TiffCheckpoint.Tile, tile, cancellationToken);
                    int x = tx * _page.SegmentWidth;
                    int width = Math.Min(_page.SegmentWidth, _page.Width - x);
                    try
                    {
                        Open(decoders, tile, perPlane, cancellationToken);
                        for (int r = 0; r < _page.SegmentHeight; r++)
                        {
                            if (r > 0 && r % _tileBandRows == 0)
                            {
                                TiffCheckpoints.Check(TiffCheckpoint.Band, y + r, cancellationToken);
                            }

                            int unitRow = r % _mapping.RowsPerStored;
                            if (r >= rows)
                            {
                                if (unitRow == 0)
                                {
                                    Skip(decoders, stored);
                                }

                                continue;
                            }

                            if (unitRow == 0)
                            {
                                ReadRow(decoders, stored, scratch);
                            }

                            _mapping.Convert(
                                stored,
                                band.AsSpan((r * _stride) + (x * _pixelBytes), width * _pixelBytes),
                                width,
                                unitRow
                            );
                        }

                        Finish(decoders);
                    }
                    finally
                    {
                        Close(decoders);
                    }
                }

                sink.WriteRows(0, y, rows, band.AsSpan(0, rows * _stride), _stride);
            }
        }

        // Plane p's segment of a strip or tile index is index + p * the segments a plane holds, as libtiff numbers them.
        private void Open(TiffSegmentDecoder?[] decoders, long index, long perPlane, CancellationToken cancellationToken)
        {
            for (int p = 0; p < decoders.Length; p++)
            {
                decoders[p] = _segments.Open(_source, index + (p * perPlane), cancellationToken);
            }
        }

        private void ReadRow(TiffSegmentDecoder?[] decoders, byte[] stored, byte[] scratch)
        {
            int planeBytes = (int)_mapping.SegmentRowBytes;
            for (int p = 0; p < decoders.Length; p++)
            {
                Span<byte> row = stored.AsSpan(p * planeBytes, planeBytes);
                decoders[p]!.ReadRow(row);
                TiffPredictor.Apply(
                    row,
                    _page.Predictor,
                    _page.BitsPerSample,
                    _page.Planar ? 1 : _page.SamplesPerPixel,
                    _littleEndian,
                    scratch
                );
            }
        }

        // A tile row below the image: decoded, so the tile's data is checked as libtiff checks it, and dropped.
        private void Skip(TiffSegmentDecoder?[] decoders, byte[] stored)
        {
            int planeBytes = (int)_mapping.SegmentRowBytes;
            foreach (TiffSegmentDecoder? decoder in decoders)
            {
                decoder!.ReadRow(stored.AsSpan(0, planeBytes));
            }
        }

        private static void Finish(TiffSegmentDecoder?[] decoders)
        {
            foreach (TiffSegmentDecoder? decoder in decoders)
            {
                decoder!.Finish();
            }
        }

        private static void Close(TiffSegmentDecoder?[] decoders)
        {
            for (int p = 0; p < decoders.Length; p++)
            {
                decoders[p]?.Dispose();
                decoders[p] = null;
            }
        }
    }
}
