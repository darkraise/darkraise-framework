using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Ico;

/// <summary>
/// The CUR codec: decodes and encodes Windows cursor files. The images of a cursor are its frames, best first: the
/// image with the most pixels is frame 0, ties go to the higher bit depth and then to the earlier directory entry, and
/// <see cref="ImageInfo.Width"/> and <see cref="ImageInfo.Height"/> are frame 0's. <see cref="IconDirectory.Read"/>
/// gives the size of every frame. Each frame is delivered as <see cref="PixelFormat.Bgra8"/> at its own size, with a
/// zero delay.
/// </summary>
/// <remarks>
/// <see cref="DecodeRequest.Region"/> is in the coordinates of the frame decoded: a frame delivers its intersection
/// with the region, and a frame the region misses is an <see cref="ArgumentOutOfRangeException"/>.
/// <see cref="CodecRegistry.DecodeRegion"/> checks a region of frame 0 against frame 0's size and leaves a region of
/// another frame to the codec, so a region inside that frame is decoded whatever frame 0's size, and one that is not
/// is an <see cref="ArgumentOutOfRangeException"/>; <see cref="IconDirectory.Read"/> gives each frame's size.
/// </remarks>
public sealed class CurCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public CurCodec() { }

    private static readonly ImageFormatInfo Info = new("cur", "CUR", ["image/x-win-bitmap"], [".cur"]);

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities =>
        CodecCapabilities.Decode
        | CodecCapabilities.Encode
        | CodecCapabilities.MultiFrameDecode
        | CodecCapabilities.MultiFrameEncode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => IconFile.EncodeFormatList;

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.None;

    /// <inheritdoc />
    public int SniffLength => IconFile.SniffLength;

    /// <inheritdoc />
    public bool Sniff(ReadOnlySpan<byte> header) => IconFile.Sniff(header, cursor: true);

    /// <inheritdoc />
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
        IconFile.Read(source, limits, cursor: true, cancellationToken).Describe(Info.Id);

    /// <summary>
    /// Decodes the frame <see cref="DecodeRequest.Frame"/> names into <paramref name="sink"/>. A bitmap image takes its
    /// alpha from its mask, or at 32 bits from its stored alpha unless that is all zero; an image cut inside its pixel
    /// data keeps the pixels it holds, with the walk's <c>ico.truncated</c> warning. A PNG image is decoded as
    /// <see cref="Png.PngCodec"/> decodes it, and fails as it does.
    /// </summary>
    /// <param name="source">The encoded cursor.</param>
    /// <param name="request">The frame, the region in that frame's coordinates, and the limits; the target size is not used.</param>
    /// <param name="sink">Receives the frame's header and rows.</param>
    /// <param name="cancellationToken">Checked for each directory entry and each band of at most 256 rows.</param>
    /// <returns>What <see cref="Identify"/> returns, with the warnings of a PNG image decoded.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The frame does not exist, or the region misses it.</exception>
    /// <exception cref="ImageLimitExceededException">The frame's four bytes per pixel pass <see cref="DecodeLimits.MaxDecompressedBytes"/>.</exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken) =>
        IconFile.Decode(source, cursor: true, Info.Id, request, sink, cancellationToken);

    /// <summary>
    /// Decodes the frames from <see cref="DecodeRequest.Frame"/> on, best first, each as <see cref="Decode"/> delivers
    /// it. The bytes of the frames delivered are charged together against
    /// <see cref="DecodeLimits.MaxDecompressedBytes"/>, each frame's before it begins.
    /// </summary>
    /// <param name="source">The encoded cursor.</param>
    /// <param name="request">The first frame, the region in each frame's own coordinates, and the limits.</param>
    /// <param name="sink">Receives each frame; a frame it declines ends the decode.</param>
    /// <param name="cancellationToken">Checked for each directory entry, each frame and each band of at most 256 rows.</param>
    /// <returns>What <see cref="Identify"/> returns, with the warnings of the PNG images decoded.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The first frame does not exist, or the region misses a frame; the frames before that one were delivered.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">
    /// A frame takes the bytes delivered past the limit; the frames before it were delivered.
    /// </exception>
    public ImageInfo DecodeFrames(
        IByteSource source,
        DecodeRequest request,
        IFrameSink sink,
        CancellationToken cancellationToken
    ) => IconFile.DecodeFrames(source, cursor: true, Info.Id, request, sink, cancellationToken);

    /// <summary>
    /// Writes the frames as the images of one cursor file, one directory entry per frame in the order given. A frame
    /// whose width or height is at least <see cref="IcoEncoderOptions.PngThreshold"/> is stored as a PNG file, as
    /// <see cref="Png.PngCodec"/> writes it with its default options; any other is a bitmap at
    /// <see cref="IcoEncoderOptions.Depth"/> with its mask. Delays, metadata and
    /// <see cref="PixelBuffer.Orientation"/> are not written: the pixels are stored as they are held.
    /// </summary>
    /// <remarks>
    /// Options that are not <see cref="CurEncoderOptions"/> write a hotspot of (0, 0) for every frame, and options that
    /// are not <see cref="IcoEncoderOptions"/> encode with its defaults. Each frame is read before the next one is asked
    /// for, and nothing is written when the encode is refused. A decode orders the frames best first: the frame that
    /// decodes an entry is the one <see cref="IconEntry.Frame"/> names.
    /// </remarks>
    /// <param name="frames">The images, each at most 256 pixels a side, in the order of their directory entries.</param>
    /// <param name="output">Receives the file.</param>
    /// <param name="options">
    /// A <see cref="CurEncoderOptions"/> with the hotspots, an <see cref="IcoEncoderOptions"/>, or any other options.
    /// </param>
    /// <param name="cancellationToken">Checked for each frame and each band of at most 256 rows.</param>
    /// <exception cref="ArgumentException">
    /// There is no frame or more than 65,535, a frame is outside <see cref="EncodeFormats"/> or wider or taller than
    /// 256 pixels, <see cref="CurEncoderOptions.Hotspots"/> is neither empty nor one hotspot per frame, a hotspot is
    /// outside its frame, or the file would pass 4 GiB.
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
        IconFile.Write(
            frames,
            output,
            cursor: true,
            options as IcoEncoderOptions ?? new IcoEncoderOptions { Metadata = options.Metadata },
            (options as CurEncoderOptions)?.Hotspots ?? [],
            cancellationToken
        );
    }
}
