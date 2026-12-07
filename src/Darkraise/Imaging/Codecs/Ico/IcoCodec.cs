using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Ico;

/// <summary>
/// The ICO codec: decodes Windows icon files. The images of an icon are its frames, best first: the image with the most
/// pixels is frame 0, ties go to the higher bit depth and then to the earlier directory entry, and
/// <see cref="ImageInfo.Width"/> and <see cref="ImageInfo.Height"/> are frame 0's. <see cref="IconDirectory.Read"/>
/// gives the size of every frame. Each frame is delivered as <see cref="PixelFormat.Bgra8"/> at its own size, with a
/// zero delay.
/// </summary>
/// <remarks>
/// <see cref="DecodeRequest.Region"/> is in the coordinates of the frame decoded: a frame delivers its intersection
/// with the region, and a frame the region misses is an <see cref="ArgumentOutOfRangeException"/>.
/// <see cref="CodecRegistry.DecodeRegion"/> checks a region against frame 0's size, so it can refuse a region that
/// fits another frame; for a region of another frame, take that frame's size from <see cref="IconDirectory.Read"/>
/// and call the codec with the region in the request.
/// </remarks>
public sealed class IcoCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public IcoCodec() { }

    private static readonly ImageFormatInfo Info = new("ico", "ICO", ["image/vnd.microsoft.icon", "image/x-icon"], [".ico"]);

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.MultiFrameDecode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => [];

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.None;

    /// <inheritdoc />
    public int SniffLength => IconFile.SniffLength;

    /// <inheritdoc />
    public bool Sniff(ReadOnlySpan<byte> header) => IconFile.Sniff(header, cursor: false);

    /// <inheritdoc />
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
        IconFile.Read(source, limits, cursor: false, cancellationToken).Describe(Info.Id);

    /// <summary>
    /// Decodes the frame <see cref="DecodeRequest.Frame"/> names into <paramref name="sink"/>. A bitmap image takes its
    /// alpha from its mask, or at 32 bits from its stored alpha unless that is all zero; an image cut inside its pixel
    /// data keeps the pixels it holds, with the walk's <c>ico.truncated</c> warning. A PNG image is decoded as
    /// <see cref="Png.PngCodec"/> decodes it, and fails as it does.
    /// </summary>
    /// <param name="source">The encoded icon.</param>
    /// <param name="request">The frame, the region in that frame's coordinates, and the limits; the target size is not used.</param>
    /// <param name="sink">Receives the frame's header and rows.</param>
    /// <param name="cancellationToken">Checked for each directory entry and each band of at most 256 rows.</param>
    /// <returns>What <see cref="Identify"/> returns, with the warnings of a PNG image decoded.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The frame does not exist, or the region misses it.</exception>
    /// <exception cref="ImageLimitExceededException">The frame's four bytes per pixel pass <see cref="DecodeLimits.MaxDecompressedBytes"/>.</exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken) =>
        IconFile.Decode(source, cursor: false, Info.Id, request, sink, cancellationToken);

    /// <summary>
    /// Decodes the frames from <see cref="DecodeRequest.Frame"/> on, best first, each as <see cref="Decode"/> delivers
    /// it. The bytes of the frames delivered are charged together against
    /// <see cref="DecodeLimits.MaxDecompressedBytes"/>, each frame's before it begins.
    /// </summary>
    /// <param name="source">The encoded icon.</param>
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
    ) => IconFile.DecodeFrames(source, cursor: false, Info.Id, request, sink, cancellationToken);

    /// <inheritdoc />
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("The ICO codec does not encode.");
}
