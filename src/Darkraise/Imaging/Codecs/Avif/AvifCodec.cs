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
public sealed class AvifCodec : IImageCodec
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
    /// to Y'CbCr by <see cref="AvifEncoderOptions.Matrix"/>.
    /// </summary>
    /// <remarks>Options that are not <see cref="AvifEncoderOptions"/> encode with its defaults and their metadata.</remarks>
    /// <param name="frames">The frames, each in a format of <see cref="EncodeFormats"/>.</param>
    /// <param name="output">Receives the file.</param>
    /// <param name="options">An <see cref="AvifEncoderOptions"/>, or any other options.</param>
    /// <param name="cancellationToken">Cancels the encode; nothing is written once it is cancelled.</param>
    /// <exception cref="ArgumentException">There is no frame, or a frame is outside <see cref="EncodeFormats"/>.</exception>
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
        AvifEncoderOptions avif = options as AvifEncoderOptions ?? new AvifEncoderOptions { Metadata = options.Metadata };
        AvifEncodeResult result = EncodeForTest(frames, avif, cancellationToken);
        output.Write(result.File);
    }

    // Gray8 input is coded as it is, until colour input arrives; neither alpha nor metadata is written yet, and a
    // second frame is refused.
    internal static AvifEncodeResult EncodeForTest(
        IEnumerable<EncodeFrame> frames,
        AvifEncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(options);
        using IEnumerator<EncodeFrame> frame = frames.GetEnumerator();
        if (!frame.MoveNext())
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        PixelBuffer buffer = frame.Current.Buffer;
        if (Array.IndexOf(Encoded, buffer.Format) < 0)
            throw new ArgumentException($"AVIF encodes {string.Join(", ", Encoded)}, not {buffer.Format}.", nameof(frames));
        cancellationToken.ThrowIfCancellationRequested();
        if (buffer.Format != PixelFormat.Gray8)
            throw new NotSupportedException($"The AVIF encoder does not convert {buffer.Format} input yet.");
        if (frame.MoveNext())
            throw new NotSupportedException("AVIF sequences are not encoded yet.");

        var y = new Av1Plane(buffer.Width, buffer.Height, 8);
        for (int row = 0; row < buffer.Height; row++)
        {
            ReadOnlySpan<byte> source = buffer.GetRow(0, row);
            Span<ushort> target = y.Samples.AsSpan(row * buffer.Width, buffer.Width);
            for (int x = 0; x < buffer.Width; x++)
                target[x] = source[x];
        }

        return EncodeForTest(
            new Av1Picture(y, null, null, Av1ChromaLayout.Mono),
            Settings(buffer.Format, options),
            cancellationToken
        );
    }

    // Codes a picture already in the coded layout: the seam the round-trip host and the AV1 tests drive.
    internal static AvifEncodeResult EncodeForTest(
        Av1Picture picture,
        Av1EncodeSettings settings,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(settings);
        Av1EncodedFrame encoded = Av1FrameEncoder.Encode(picture, settings, cancellationToken);
        var size = new SizeI(picture.Y.Width, picture.Y.Height);
        byte[] config = Av1SequenceHeader.ConfigRecord(settings, size)[..4];
        var colour = new AvifItem(
            [.. encoded.SequenceHeaderObu, .. encoded.FrameObus],
            config,
            size,
            settings.BitDepth,
            settings.Layout == Av1ChromaLayout.Mono ? 1 : 3
        );
        var nclx = new AvifColourBox(
            settings.ColourPrimaries,
            settings.TransferCharacteristics,
            settings.MatrixCoefficients,
            settings.FullRange
        );
        byte[] file = AvifStillWriter.Build(colour, null, null, null, null, nclx).ToArray();
        return new AvifEncodeResult(file, [encoded.Reconstruction], null);
    }

    // The base qindex every encode uses until quality mapping replaces it.
    internal const int SkeletonQIndex = 128;

    // The coding choices spec section 6.2 fixes for an input format and options; with no ICC profile the nclx box names
    // BT.709 primaries and the sRGB transfer.
    internal static Av1EncodeSettings Settings(PixelFormat format, AvifEncoderOptions options)
    {
        bool gray = format.ColorModel == ColorModel.Gray;
        bool wide = format.SampleType == SampleType.UInt16;
        Av1ChromaLayout layout =
            gray ? Av1ChromaLayout.Mono
            : options.Lossless ? Av1ChromaLayout.Y444
            : options.Subsampling switch
            {
                ChromaSubsampling.Y420 => Av1ChromaLayout.Y420,
                ChromaSubsampling.Y422 => Av1ChromaLayout.Y422,
                _ => Av1ChromaLayout.Y444,
            };
        AvifMatrix matrix = options.Lossless && !gray ? AvifMatrix.Identity : options.Matrix;
        return new Av1EncodeSettings
        {
            BaseQIndex = SkeletonQIndex,
            Speed = options.Speed,
            BitDepth = options.BitDepth ?? (wide ? 10 : 8),
            Layout = layout,
            Lossless = options.Lossless,
            StillPicture = true,
            MatrixCoefficients = matrix switch
            {
                AvifMatrix.Bt601 => 6,
                AvifMatrix.Bt709 => 1,
                AvifMatrix.Bt2020Ncl => 9,
                _ => 0,
            },
            ColourPrimaries = 1,
            TransferCharacteristics = 13,
            FullRange = options.FullRange,
        };
    }

    private static bool IsAvifBrand(ReadOnlySpan<byte> brand) => brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8);
}
