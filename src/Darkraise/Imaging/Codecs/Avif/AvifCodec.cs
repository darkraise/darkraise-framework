using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Container;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif;

// What an encode produced, as the test seam reads it: the file and each frame's reconstruction, colour and alpha.
internal sealed record AvifEncodeResult(byte[] File, IReadOnlyList<Av1Picture> Colour, IReadOnlyList<Av1Picture>? Alpha);

/// <summary>
/// The AVIF codec: encodes stills and sequences with an AV1 intra encoder ported from libaom, in the container layout
/// libavif writes. It does not decode: a registry decodes AVIF only through a host codec added for it.
/// </summary>
public sealed class AvifCodec : IImageCodec, IPushEncodingCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public AvifCodec() { }

    private static readonly ImageFormatInfo Info = new("avif", "AVIF", ["image/avif"], [".avif"]);

    private static readonly PixelFormat[] Encoded =
    [
        PixelFormat.Gray8,
        PixelFormat.Gray16,
        PixelFormat.Rgb8,
        PixelFormat.Rgba8,
        PixelFormat.Rgb16,
        PixelFormat.Rgba16,
    ];

    internal static PixelFormat[] EncodedFormats => Encoded;

    // What EncodeFormats hands out: a caller that casts the list back cannot rewrite the array Encode checks.
    private static readonly IReadOnlyList<PixelFormat> EncodedList = Array.AsReadOnly(Encoded);

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Encode | CodecCapabilities.MultiFrameEncode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => EncodedList;

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp;

    /// <inheritdoc />
    public int SniffLength => 32;

    /// <summary>
    /// Tells whether <paramref name="header"/> opens with an <c>ftyp</c> box whose major brand, or a compatible brand
    /// within the box and the header, is <c>avif</c> or <c>avis</c>.
    /// </summary>
    /// <param name="header">The first bytes of the source, up to <see cref="SniffLength"/>.</param>
    /// <returns>True when the box names an AVIF brand.</returns>
    public bool Sniff(ReadOnlySpan<byte> header)
    {
        if (header.Length < 12 || !header[4..8].SequenceEqual("ftyp"u8))
            return false;
        uint size = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (size < 12)
            return false;
        if (IsAvifBrand(header[8..12]))
            return true;
        int end = (int)Math.Min(size, (uint)header.Length);
        for (int at = 16; at + 4 <= end; at += 4)
        {
            if (IsAvifBrand(header.Slice(at, 4)))
                return true;
        }

        return false;
    }

    /// <summary>Not supported: the codec only encodes.</summary>
    /// <param name="source">Not read.</param>
    /// <param name="limits">Not read.</param>
    /// <param name="cancellationToken">Not read.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The AVIF codec encodes only.");

    /// <summary>Not supported: the codec only encodes.</summary>
    /// <param name="source">Not read.</param>
    /// <param name="request">Not read.</param>
    /// <param name="sink">Not written.</param>
    /// <param name="cancellationToken">Not read.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The AVIF codec encodes only.");

    /// <summary>
    /// Encodes the frames as an AVIF still (one frame) or sequence. Gray input is coded 4:0:0; RGB input is converted
    /// to Y'CbCr by <see cref="AvifEncoderOptions.Matrix"/>. Alpha is written as an auxiliary 4:0:0 image at
    /// <see cref="AvifEncoderOptions.AlphaQuality"/>, unless a still's alpha is entirely opaque; the ICC profile, EXIF
    /// (with the frame's orientation) and XMP of <see cref="EncoderOptions.Metadata"/> are written beside the image.
    /// </summary>
    /// <remarks>Options that are not <see cref="AvifEncoderOptions"/> encode with its defaults and their metadata.</remarks>
    /// <param name="frames">The frames, each in a format of <see cref="EncodeFormats"/>.</param>
    /// <param name="output">Receives the file.</param>
    /// <param name="options">An <see cref="AvifEncoderOptions"/>, or any other options.</param>
    /// <param name="cancellationToken">Cancels the encode; nothing is written once it is cancelled.</param>
    /// <exception cref="ArgumentException">
    /// There is no frame, a frame is outside <see cref="EncodeFormats"/> or differs from the first in size or format, the
    /// EXIF block has no TIFF header, the file would need more than 127 item properties, or a still's file would be
    /// larger than the largest array.
    /// </exception>
    /// <exception cref="NotSupportedException">A sequence's first frame would lie beyond 4 GiB in the file.</exception>
    /// <exception cref="OperationCanceledException">The encode was cancelled.</exception>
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
        using var session = new AvifPushSession(output, options, nameof(frames), cancellationToken);
        foreach (EncodeFrame frame in frames)
            session.Add(frame);
        session.Finish();
    }

    IPushEncodeSession IPushEncodingCodec.BeginPush(Stream output, EncoderOptions options, CancellationToken cancellationToken) =>
        new AvifPushSession(output, options, "frame", cancellationToken);

    // Encodes through the push session and returns every frame's reconstruction with the file.
    internal static AvifEncodeResult EncodeForTest(
        IEnumerable<EncodeFrame> frames,
        AvifEncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(options);
        using var output = new MemoryStream();
        using var session = new AvifPushSession(output, options, nameof(frames), cancellationToken, keepReconstructions: true);
        foreach (EncodeFrame frame in frames)
            session.Add(frame);
        session.Finish();
        return session.Result!;
    }

    // Codes a picture already in the coded layout, skipping the colour conversion.
    internal static AvifEncodeResult EncodeForTest(
        Av1Picture picture,
        Av1EncodeSettings settings,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(settings);
        return EncodeStill(picture, settings, null, settings, null, null, null, cancellationToken);
    }

    // A still: colour, alpha when given, and the metadata items.
    internal static AvifEncodeResult EncodeStill(
        Av1Picture picture,
        Av1EncodeSettings settings,
        Av1Picture? alpha,
        Av1EncodeSettings alphaSettings,
        byte[]? exif,
        byte[]? xmp,
        byte[]? icc,
        CancellationToken cancellationToken
    )
    {
        var size = new SizeI(picture.Y.Width, picture.Y.Height);
        Av1EncodedFrame encoded = Av1FrameEncoder.Encode(picture, settings, cancellationToken);
        AvifItem colourItem = Item(encoded, settings, size);
        Av1EncodedFrame? encodedAlpha = alpha is null ? null : Av1FrameEncoder.Encode(alpha, alphaSettings, cancellationToken);
        AvifItem? alphaItem = encodedAlpha is null ? null : Item(encodedAlpha, alphaSettings, size);
        var nclx = new AvifColourBox(
            settings.ColourPrimaries,
            settings.TransferCharacteristics,
            settings.MatrixCoefficients,
            settings.FullRange
        );
        byte[] file = AvifStillWriter.Build(colourItem, alphaItem, exif, xmp, icc, nclx).ToArray();
        return new AvifEncodeResult(file, [encoded.Reconstruction], encodedAlpha is null ? null : [encodedAlpha.Reconstruction]);
    }

    private static AvifItem Item(Av1EncodedFrame encoded, Av1EncodeSettings settings, SizeI size) =>
        Item([.. encoded.SequenceHeaderObu, .. encoded.FrameObus], settings, size);

    internal static AvifItem Item(byte[] sample, Av1EncodeSettings settings, SizeI size) =>
        new(
            sample,
            Av1SequenceHeader.ConfigRecord(settings, size)[..4],
            size,
            settings.BitDepth,
            settings.Layout == Av1ChromaLayout.Mono ? 1 : 3
        );

    // avifImageIsOpaque: every alpha sample at the depth's maximum.
    internal static bool IsOpaque(Av1Plane alpha)
    {
        var maximum = (ushort)((1 << alpha.BitDepth) - 1);
        return !alpha.Samples.AsSpan().ContainsAnyExcept(maximum);
    }

    // How libavif's aom codec configures the alpha stream: monochrome at the colour's depth, full range, the CICP code
    // points left unspecified (they do not apply to an auxiliary image), and AlphaQuality, else Quality, mapped as the
    // colour's quality is; a lossless encode codes alpha losslessly too.
    internal static Av1EncodeSettings AlphaSettings(Av1EncodeSettings colour, AvifEncoderOptions options)
    {
        int qindex = options.Lossless ? 0 : AvifQuality.QIndex(options.AlphaQuality ?? options.Quality);
        return colour with
        {
            BaseQIndex = qindex,
            Lossless = qindex == 0,
            Layout = Av1ChromaLayout.Mono,
            MatrixCoefficients = 2,
            ColourPrimaries = 2,
            TransferCharacteristics = 2,
            FullRange = true,
        };
    }

    // The coding choices spec section 6.2 fixes for an input format and options: 8-bit input codes 8 bits whatever
    // BitDepth says, and the identity matrix codes 4:4:4 (libavif refuses it subsampled), or BT.601 for gray input, as
    // avifenc resets it for 4:0:0. Quality maps to the base qindex as libavif maps it; quality 100 codes qindex 0, which
    // libaom codes losslessly, in the requested matrix and layout. With no ICC profile the nclx box names BT.709 primaries and the sRGB transfer; with one it leaves both
    // unspecified, as avifenc does.
    internal static Av1EncodeSettings Settings(PixelFormat format, AvifEncoderOptions options)
    {
        bool gray = format.ColorModel == ColorModel.Gray;
        bool wide = format.SampleType == SampleType.UInt16;
        bool tagged = options.Metadata?.IccProfile is { Length: > 0 };
        AvifMatrix matrix =
            gray ? (options.Matrix == AvifMatrix.Identity ? AvifMatrix.Bt601 : options.Matrix)
            : options.Lossless ? AvifMatrix.Identity
            : options.Matrix;
        Av1ChromaLayout layout =
            gray ? Av1ChromaLayout.Mono
            : options.Lossless || matrix == AvifMatrix.Identity ? Av1ChromaLayout.Y444
            : options.Subsampling switch
            {
                ChromaSubsampling.Y420 => Av1ChromaLayout.Y420,
                ChromaSubsampling.Y422 => Av1ChromaLayout.Y422,
                _ => Av1ChromaLayout.Y444,
            };
        int qindex = options.Lossless ? 0 : AvifQuality.QIndex(options.Quality);
        return new Av1EncodeSettings
        {
            BaseQIndex = qindex,
            Speed = options.Speed,
            BitDepth = wide ? options.BitDepth ?? 10 : 8,
            Layout = layout,
            Lossless = qindex == 0,
            StillPicture = true,
            MatrixCoefficients = matrix switch
            {
                AvifMatrix.Bt601 => 6,
                AvifMatrix.Bt709 => 1,
                AvifMatrix.Bt2020Ncl => 9,
                _ => 0,
            },
            ColourPrimaries = tagged ? 2 : 1,
            TransferCharacteristics = tagged ? 2 : 13,
            // Limited range cannot hold every sample value, so a lossless or identity-matrix encode is always full range.
            FullRange = options.FullRange || options.Lossless || matrix == AvifMatrix.Identity,
        };
    }

    private static bool IsAvifBrand(ReadOnlySpan<byte> brand) => brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8);
}
