using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Tga;

// The pixel rules: a 15 or 16-bit colour is five bits a channel and opaque, the sixteenth bit ignored; 16-bit gray
// is a gray byte and an alpha byte; the index i of a colour-mapped pixel reads the map entry i minus the map's first
// index, and an index outside the map is opaque black; stored alpha is kept unless the extension area's attributes
// type is 0, 1 or 2. A file that ends inside its pixel data keeps the pixels it holds whole, in stored order; every
// later pixel is zero and one warning names where the data stops.
/// <summary>
/// The TGA codec: identifies and decodes Truevision TGA images of the types 1, 2 and 3 and their run-length forms 9,
/// 10 and 11. True-colour and colour-mapped images are delivered as straight <see cref="PixelFormat.Bgra8"/>, 8-bit
/// gray as <see cref="PixelFormat.Gray8"/> and 16-bit gray with alpha as <see cref="PixelFormat.GrayAlpha8"/>, the
/// top row first and each row left to right, whichever origin the file stores. It encodes one frame of colour or of
/// gray as the kind <see cref="TgaEncoderOptions"/> names.
/// </summary>
/// <remarks>
/// A TGA has no signature. <see cref="Sniff"/> is always false, and the format is detected only through
/// <see cref="SniffWithHint"/>, from one of its extensions and a plausible header. A content match outranks an
/// extension, so a TGA whose first bytes pass the cursor test is read as a cursor (<see cref="Ico.CurCodec"/>).
/// Stored alpha is kept unless the file's extension area gives the attributes type 0, 1 or 2, which makes the image
/// opaque; premultiplied alpha (attributes type 4) is delivered as stored and reported as straight alpha.
/// </remarks>
public sealed class TgaCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public TgaCodec() { }

    internal const int BandRows = 256;
    internal const string TruncatedCode = "tga.truncated";

    // What EncodeFormats hands out: a caller that casts the list back cannot rewrite the array the encoder checks.
    private static readonly IReadOnlyList<PixelFormat> Encoded = Array.AsReadOnly(TgaEncoder.Formats);

    private static readonly ImageFormatInfo Info = new(
        "tga",
        "TGA",
        ["image/x-tga", "image/x-targa"],
        [".tga", ".icb", ".vda", ".vst"]
    );

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.Encode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => Encoded;

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.None;

    /// <inheritdoc />
    public int SniffLength => TgaHeader.Bytes;

    /// <summary>Always false: no bytes of a TGA tell it from another file.</summary>
    /// <param name="header">The first bytes of the source, up to <see cref="SniffLength"/>.</param>
    /// <returns>False.</returns>
    public bool Sniff(ReadOnlySpan<byte> header) => false;

    /// <summary>
    /// Tells whether <paramref name="header"/> can open a TGA named with <paramref name="extension"/>: the extension
    /// is one of the format's, the colour map type is 0 or 1, the image type is one this codec decodes, the pixel
    /// depth is 8, 15, 16, 24 or 32, and neither side is zero.
    /// </summary>
    /// <param name="header">The first bytes of the source, up to <see cref="SniffLength"/>.</param>
    /// <param name="extension">The file extension with its dot, in any case.</param>
    /// <returns>True when the extension is a TGA's and the header is plausible.</returns>
    public bool SniffWithHint(ReadOnlySpan<byte> header, string extension)
    {
        ArgumentNullException.ThrowIfNull(extension);
        return Info.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase) && TgaHeader.Plausible(header);
    }

    /// <summary>
    /// Describes the image from its 18-byte header alone. A file without run-length compression that ends inside
    /// its pixel data is reported with a <c>tga.truncated</c> warning.
    /// </summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="limits">The limits the declared size is held to.</param>
    /// <param name="cancellationToken">Checked once.</param>
    /// <returns>The size, the pixel format <see cref="Decode"/> delivers, and the warning of a file cut short.</returns>
    /// <exception cref="MalformedFileException">The header is cut, a size is zero, a field is outside a TGA's values, or the colour map is cut.</exception>
    /// <exception cref="UnsupportedFormatException">The image type is 32 or 33, or the rows are interleaved.</exception>
    /// <exception cref="ImageLimitExceededException">The declared size passes <paramref name="limits"/>.</exception>
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        TgaHeader tga = ReadHeader(source, limits);
        return Describe(in tga, Truncation(in tga, source.Length));
    }

    /// <summary>
    /// Decodes the image into <paramref name="sink"/> in bands of at most 256 rows. Pixel data that ends early keeps
    /// the pixels the file holds whole, zeroes the rest and adds a <c>tga.truncated</c> warning; a run-length packet
    /// that holds more pixels than the image has left keeps the ones that fit and adds <c>tga.corrupt-rle</c>.
    /// </summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="request">The limits; the frame must be 0, and the region and the target size are not used.</param>
    /// <param name="sink">Receives the header and the rows.</param>
    /// <param name="cancellationToken">Checked for each band, and for each mebibyte of the first pass over a bottom-up run-length file.</param>
    /// <returns>What <see cref="Identify"/> returns, with the warning of damaged run-length data.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The frame is not 0.</exception>
    /// <exception cref="MalformedFileException">The header is cut, a size is zero, a field is outside a TGA's values, or the colour map is cut.</exception>
    /// <exception cref="UnsupportedFormatException">The image type is 32 or 33, or the rows are interleaved.</exception>
    /// <exception cref="ImageLimitExceededException">The declared size, or the bytes delivered, pass the request's limits.</exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        ArgumentOutOfRangeException.ThrowIfNotEqual(request.Frame, 0);
        cancellationToken.ThrowIfCancellationRequested();
        TgaHeader tga = ReadHeader(source, request.Limits);
        long limit = request.Limits.MaxDecompressedBytes;
        if ((long)tga.Width * tga.Height > limit / tga.OutputBytes)
            throw new ImageLimitExceededException(
                $"The TGA decodes to {tga.OutputBytes} bytes for each of its {tga.Width}x{tga.Height} pixels; the limit is {limit} bytes."
            );
        // The attributes type comes first: it decides the alpha of 32-bit map entries too.
        tga = tga with
        {
            Opaque = tga.StoresAlpha && TgaHeader.AlphaHoldsNothing(source),
        };
        if (tga.Content == TgaContent.Mapped)
            tga = tga with { Palette = tga.ReadPalette(source) };

        sink.Begin(
            new ImageHeader(new SizeI(tga.Width, tga.Height), tga.Format, 1, null, new RectI(0, 0, tga.Width, tga.Height))
        );
        if (tga.RunLength)
            return Describe(in tga, TgaRle.Decode(source, in tga, sink, cancellationToken));

        DecodeRows(source, in tga, sink, cancellationToken);
        return Describe(in tga, Truncation(in tga, source.Length));
    }

    /// <summary>
    /// Writes one frame as a TGA of the kind <see cref="TgaEncoderOptions.Kind"/> names: the top row first unless
    /// <see cref="TgaEncoderOptions.BottomUp"/> is set, in run-length packets when <see cref="TgaEncoderOptions.Rle"/>
    /// is set, and ending with a version 2 footer. A file whose pixels store alpha (<see cref="TgaKind.TrueColor32"/>
    /// and <see cref="TgaKind.GrayAlpha16"/>) also holds an extension area that states the alpha is straight. Metadata
    /// and <see cref="PixelBuffer.Orientation"/> are not written: the pixels are stored as they are held.
    /// </summary>
    /// <remarks>
    /// Options that are not <see cref="TgaEncoderOptions"/> encode with its defaults. The frame is read before a second
    /// one is asked for, and nothing is written when the encode is refused or cancelled.
    /// </remarks>
    /// <param name="frames">The one image, in a format of <see cref="EncodeFormats"/> and at most 65,535 pixels a side.</param>
    /// <param name="output">Receives the file.</param>
    /// <param name="options">A <see cref="TgaEncoderOptions"/>, or any other options.</param>
    /// <param name="cancellationToken">Checked for each band of at most 256 rows.</param>
    /// <exception cref="ArgumentException">
    /// There is no frame or more than one, the frame is outside <see cref="EncodeFormats"/>, a gray frame is given a
    /// kind other than its own or a colour frame a gray kind, or the image is too large for a TGA of the kind.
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
        TgaEncoder.Encode(
            frames,
            output,
            options as TgaEncoderOptions ?? new TgaEncoderOptions { Metadata = options.Metadata },
            cancellationToken
        );
    }

    // Hands a decoded band on, each row mirrored first when the file stores its pixels right to left.
    internal static void Deliver(IPixelSink sink, int y, int rows, Span<byte> band, in TgaHeader tga)
    {
        int size = tga.OutputBytes;
        int stride = tga.Width * size;
        if (tga.RightToLeft)
        {
            for (int r = 0; r < rows; r++)
            {
                Span<byte> row = band.Slice(r * stride, stride);
                if (size == 4)
                    MemoryMarshal.Cast<byte, uint>(row).Reverse();
                else if (size == 2)
                    MemoryMarshal.Cast<byte, ushort>(row).Reverse();
                else
                    row.Reverse();
            }
        }
        sink.WriteRows(0, y, rows, band, stride);
    }

    private static ImageInfo Describe(in TgaHeader tga, DecodeWarning? damage) =>
        new()
        {
            FormatId = Info.Id,
            Width = tga.Width,
            Height = tga.Height,
            PixelFormat = tga.Format,
            BitsPerSample = tga.SampleBits,
            FrameCount = 1,
            Warnings = damage is null ? [] : [damage],
        };

    private static TgaHeader ReadHeader(IByteSource source, DecodeLimits limits)
    {
        Span<byte> head = stackalloc byte[TgaHeader.Bytes];
        int read = source.ReadAt(0, head);
        return TgaHeader.Parse(head[..read], source.Length, limits);
    }

    // The warning of a file without run-length compression that ends inside its pixel data, which the header and
    // the file's length decide.
    private static DecodeWarning? Truncation(in TgaHeader tga, long sourceLength)
    {
        if (tga.RunLength)
            return null;
        long needed = (long)tga.Width * tga.Height * tga.PixelBytes;
        return sourceLength - tga.PixelOffset >= needed
            ? null
            : new DecodeWarning(TruncatedCode, $"the file ends inside the pixel data at byte {sourceLength}");
    }

    // Rows are stored without padding. A bottom-up file stores the image's last row first, so each band's rows are
    // one contiguous block read backwards. A row the file does not hold whole keeps the pixels whose bytes are all
    // there.
    private static void DecodeRows(IByteSource source, in TgaHeader tga, IPixelSink sink, CancellationToken ct)
    {
        int width = tga.Width;
        int height = tga.Height;
        int size = tga.PixelBytes;
        int stride = width * size;
        int outStride = width * tga.OutputBytes;
        int bandRows = Math.Min(BandRows, height);
        byte[] input = CodecBuffers.Rent(stride * bandRows);
        byte[] band = CodecBuffers.Rent(outStride * bandRows);
        try
        {
            for (int bandY = 0; bandY < height; bandY += BandRows)
            {
                CodecCheckpoints.Check(CodecCheckpoints.TgaBand, bandY, ct);
                int rows = Math.Min(BandRows, height - bandY);
                int firstStoredRow = tga.TopDown ? bandY : height - bandY - rows;
                long offset = tga.PixelOffset + ((long)firstStoredRow * stride);
                int length = (int)Math.Clamp(source.Length - offset, 0, (long)rows * stride);
                if (length > 0 && source.ReadAt(offset, input.AsSpan(0, length)) < length)
                    throw new MalformedFileException("The source ended before the length it reports.");
                for (int r = 0; r < rows; r++)
                {
                    int storedRow = tga.TopDown ? r : rows - 1 - r;
                    int held = (int)Math.Clamp(length - ((long)storedRow * stride), 0, stride) / size;
                    Span<byte> pixels = band.AsSpan(r * outStride, outStride);
                    // Zeros are written: the pooled buffer holds whatever its last user left.
                    if (held < width)
                        pixels.Clear();
                    tga.Convert(input.AsSpan(storedRow * stride), pixels, held);
                }
                Deliver(sink, bandY, rows, band.AsSpan(0, rows * outStride), in tga);
            }
        }
        finally
        {
            CodecBuffers.Return(input);
            CodecBuffers.Return(band);
        }
    }
}
