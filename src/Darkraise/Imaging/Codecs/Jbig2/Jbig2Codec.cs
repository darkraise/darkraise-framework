using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jbig2;

/// <summary>
/// The JBIG2 codec: identifies and decodes files of ITU-T T.88 (ISO/IEC 14492), sequential and random access. The pages
/// of a file are its frames, each at its own size, delivered as <see cref="PixelFormat.Gray8"/> with 0 for black and 255
/// for white. It does not encode.
/// </summary>
/// <remarks>
/// It reads generic regions with every template, typical prediction and MMR, refinements, symbol and text regions,
/// pattern dictionaries and halftones, in arithmetic and in Huffman coding with the standard and custom tables, striped
/// pages and pages of unknown height, under every combination operator. The colour extension and the twelve-pixel
/// template of T.88's amendments, reserved segment types and an unknown extension marked necessary fail with
/// <see cref="UnsupportedFormatException"/>. The resolution a page states is not reported.
/// <para>
/// Every call reads the whole file into memory, <see cref="Identify"/> too, because the segments of a page may lie
/// anywhere in it, and refuses one longer than <see cref="DecodeLimits.MaxInputBytes"/>: lower that limit for a source you
/// do not trust, and read several pages with one <see cref="DecodeFrames"/> instead of a <see cref="Decode"/> each.
/// </para>
/// <para>
/// <see cref="DecodeLimits.MaxDecompressedBytes"/> bounds the work, in units: every pixel decoded and every byte a symbol
/// covers takes at least one, every row of a symbol sixteen more, and every byte kept in memory at least eight. Opening
/// the file and decoding one page may take as many units together as the limit has bytes, and the pages of one
/// <see cref="DecodeFrames"/> eight times that.
/// </para>
/// </remarks>
public sealed class Jbig2Codec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public Jbig2Codec() { }

    // A band of delivered rows holds at most this many and aims at this many bytes; the token is checked once a band.
    private const int BandRows = 256;
    private const int BandBytes = 1 << 20;

    private static readonly ImageFormatInfo Info = new("jbig2", "JBIG2", ["image/jbig2"], [".jb2", ".jbig2"]);

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.MultiFrameDecode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => [];

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.None;

    /// <inheritdoc />
    public int SniffLength => Jbig2SegmentReader.Signature.Length;

    /// <summary>Whether <paramref name="header"/> starts with the eight bytes of a JBIG2 file's signature.</summary>
    /// <param name="header">The first bytes of the source.</param>
    /// <returns>True for 97 4A 42 32 0D 0A 1A 0A. The JBIG2 streams of a PDF have no signature.</returns>
    public bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith(Jbig2SegmentReader.Signature);

    /// <summary>
    /// Describes page 0, with <see cref="ImageInfo.FrameCount"/> the number of pages and
    /// <see cref="ImageInfo.BitsPerSample"/> 1. It reads the whole file into memory, looks at every segment header and
    /// decodes nothing.
    /// </summary>
    /// <param name="source">The encoded file.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Checked before each segment header.</param>
    /// <returns>Page 0's description.</returns>
    /// <exception cref="MalformedFileException">A header is cut or inconsistent, or the file holds no page.</exception>
    /// <exception cref="UnsupportedFormatException">The file has a segment the codec does not read.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The file is larger than <see cref="DecodeLimits.MaxInputBytes"/>, has more pages than
    /// <see cref="DecodeLimits.MaxFrames"/> or more segments than <see cref="DecodeLimits.MaxDecompressedBytes"/> allows, or
    /// a page passes an image limit.
    /// </exception>
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        return Describe(Open(source, limits, cancellationToken));
    }

    /// <summary>
    /// Decodes one page into <paramref name="sink"/>, from the whole file read into memory. The page is decoded whole before
    /// its header is given, so a damaged page delivers nothing, and a region saves only the rows and columns outside it. The
    /// target size is not used.
    /// </summary>
    /// <param name="source">The encoded file.</param>
    /// <param name="request">The page, the region in that page's coordinates, and the limits.</param>
    /// <param name="sink">Receives the header and the rows.</param>
    /// <param name="cancellationToken">
    /// Checked for each segment, row, symbol and symbol instance decoded, and before each band of rows delivered.
    /// </param>
    /// <returns>What <see cref="Identify"/> returns.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The page does not exist, or the region misses it.</exception>
    /// <exception cref="MalformedFileException">The file or a segment of the page is cut or corrupt.</exception>
    /// <exception cref="UnsupportedFormatException">The file has a segment or feature the codec does not read.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The file passes a limit as in <see cref="Identify"/>, a bitmap the page is made of passes an image limit, or opening
    /// the file and decoding the page cost more than <see cref="DecodeLimits.MaxDecompressedBytes"/> together.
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
    /// Decodes the pages from <see cref="DecodeRequest.Frame"/> on, in the order of the file, each as <see cref="Decode"/>
    /// delivers it, at its own size and with a zero delay. The file is read into memory once, and a dictionary that several
    /// pages share is decoded once. Every page has <see cref="DecodeLimits.MaxDecompressedBytes"/> to itself, as in
    /// <see cref="Decode"/>, while all together cost no more than eight times that, a shared dictionary counted once.
    /// </summary>
    /// <param name="source">The encoded file.</param>
    /// <param name="request">The first page, the region in each page's own coordinates, and the limits.</param>
    /// <param name="sink">Receives each page; a page it declines ends the decode.</param>
    /// <param name="cancellationToken">
    /// Checked for each segment, row, symbol and symbol instance decoded, and before each band of rows delivered.
    /// </param>
    /// <returns>What <see cref="Decode"/> returns.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The first page does not exist, or the region misses a page; the pages before that one were delivered.
    /// </exception>
    /// <exception cref="MalformedFileException">
    /// A header or a segment of a page is cut or corrupt; the pages before that one were delivered.
    /// </exception>
    /// <exception cref="UnsupportedFormatException">
    /// The file has a segment or feature the codec does not read; the pages before the one that uses it may have been
    /// delivered.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">
    /// The file or a page passes a limit as in <see cref="Decode"/>, or the pages so far cost more than eight times
    /// <see cref="DecodeLimits.MaxDecompressedBytes"/>; the pages before that one were delivered.
    /// </exception>
    public ImageInfo DecodeFrames(IByteSource source, DecodeRequest request, IFrameSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        return Deliver(source, request, sink, all: true, cancellationToken);
    }

    /// <summary>Always fails: the codec does not encode.</summary>
    /// <param name="frames">Not read.</param>
    /// <param name="output">Not written.</param>
    /// <param name="options">Not read.</param>
    /// <param name="cancellationToken">Not checked.</param>
    /// <exception cref="NotSupportedException">Always.</exception>
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("The JBIG2 codec does not encode.");

    private static Jbig2Document Open(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
        Jbig2Document.Open(ReadAll(source, limits, cancellationToken), limits, cancellationToken);

    // A page's segments lie anywhere in the file, and a region of unknown length is found only by looking through it.
    private static ReadOnlyMemory<byte> ReadAll(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        long limit = Math.Min(limits.MaxInputBytes, Array.MaxLength);
        if (source.Length > limit)
        {
            throw new ImageLimitExceededException($"The JBIG2 file is {source.Length} bytes; the limit is {limit}.");
        }

        byte[] file = AllocationHook.Allocate<byte>(source.Length);
        int filled = 0;
        while (filled < file.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = source.ReadAt(filled, file.AsSpan(filled));
            if (read <= 0)
            {
                break;
            }

            filled += read;
        }

        return file.AsMemory(0, filled);
    }

    private static ImageInfo Describe(Jbig2Document document) =>
        new()
        {
            FormatId = Info.Id,
            Width = document.Pages[0].Width,
            Height = document.Pages[0].Height,
            PixelFormat = PixelFormat.Gray8,
            BitsPerSample = 1,
            FrameCount = document.Pages.Count,
        };

    // Every page from the one the request names on, or that page alone.
    private static ImageInfo Deliver(
        IByteSource source,
        DecodeRequest request,
        IFrameSink sink,
        bool all,
        CancellationToken cancellationToken
    )
    {
        Jbig2Document document = Open(source, request.Limits, cancellationToken);
        if (request.Frame < 0 || request.Frame >= document.Pages.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Frame,
                $"The JBIG2 file holds {document.Pages.Count} pages; frame {request.Frame} does not exist."
            );
        }

        int last = all ? document.Pages.Count - 1 : request.Frame;
        long callUnits = Jbig2Work.CallUnits(request.Limits);
        for (int index = request.Frame; index <= last; index++)
        {
            Jbig2Page page = document.Pages[index];
            var whole = new RectI(0, 0, page.Width, page.Height);
            RectI extent = request.Region is { } region ? RectI.Intersect(region, whole) : whole;
            if (extent.IsEmpty)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    $"The region {request.Region} misses JBIG2 page {index}, which is {page.Width}x{page.Height}."
                );
            }

            if (sink.BeginFrame(index, TimeSpan.Zero) is not { } pixels)
            {
                break;
            }

            Jbig2Bitmap bitmap = document.Decode(index, ref callUnits, cancellationToken);
            pixels.Begin(new ImageHeader(new SizeI(page.Width, page.Height), PixelFormat.Gray8, 1, null, extent));
            Write(bitmap, extent, pixels, cancellationToken);
        }

        return Describe(document);
    }

    private static void Write(Jbig2Bitmap bitmap, RectI extent, IPixelSink sink, CancellationToken cancellationToken)
    {
        int stride = extent.Width;
        int bandRows = Math.Clamp(BandBytes / stride, 1, Math.Min(BandRows, extent.Height));
        byte[] band = CodecBuffers.Rent(stride * bandRows);
        try
        {
            for (int y = 0; y < extent.Height; y += bandRows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int rows = Math.Min(bandRows, extent.Height - y);
                for (int i = 0; i < rows; i++)
                {
                    Jbig2Rows.Expand(bitmap.Row(extent.Y + y + i), extent.X, band.AsSpan(i * stride, stride));
                }

                sink.WriteRows(0, y, rows, band.AsSpan(0, rows * stride), stride);
            }
        }
        finally
        {
            CodecBuffers.Return(band);
        }
    }

    private sealed class OneFrameSink(IPixelSink sink) : IFrameSink
    {
        public IPixelSink BeginFrame(int index, TimeSpan delay) => sink;
    }
}
