using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.WebP;

/// <summary>
/// The WebP codec: reads lossy (VP8, with ALPH alpha), lossless (VP8L) and animated WebP files, each frame composited
/// as straight <see cref="PixelFormat.Rgba8"/> at the canvas size.
/// </summary>
public sealed class WebPCodec : IImageCodec
{
    private static readonly ImageFormatInfo Info = new("webp", "WebP", ["image/webp"], [".webp"]);

    // Counts the VP8, VP8L and ALPH decoders this thread constructs, so a test sees that Identify decodes no bitstream.
    [ThreadStatic]
    internal static int BitstreamDecodersCreated;

    /// <summary>Creates the codec; it holds no state.</summary>
    public WebPCodec() { }

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.MultiFrameDecode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => [];

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp;

    /// <inheritdoc />
    public int SniffLength => 12;

    /// <inheritdoc />
    public bool Sniff(ReadOnlySpan<byte> header) =>
        header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8);

    /// <inheritdoc />
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        return Describe(WebPChunkWalker.Walk(source, limits, cancellationToken));
    }

    // Every frame is delivered as Rgba8 at the canvas size; a file with the animation flag reports its animation
    // whatever its frame count, and one without it is a still.
    internal static ImageInfo Describe(WebPFile file) =>
        new()
        {
            FormatId = Info.Id,
            Width = file.CanvasWidth,
            Height = file.CanvasHeight,
            PixelFormat = PixelFormat.Rgba8,
            BitsPerSample = 8,
            FrameCount = file.Frames.Count,
            Animation = file.IsAnimation
                ? new AnimationInfo
                {
                    LoopCount = file.LoopCount,
                    FrameDelays = [.. file.Frames.Select(f => TimeSpan.FromTicks(f.DurationMs * TimeSpan.TicksPerMillisecond))],
                }
                : null,
            Orientation = file.Orientation,
            IccProfile = file.Icc,
            Exif = file.Exif,
            Xmp = file.Xmp,
            Warnings = file.Warnings,
        };

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always: frame decoding is not implemented yet.</exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken) =>
        throw new NotSupportedException("WebP decode lands in Task 15.");

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always: frame decoding is not implemented yet.</exception>
    public ImageInfo DecodeFrames(
        IByteSource source,
        DecodeRequest request,
        IFrameSink sink,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("WebP decode lands in Task 15.");

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always: the codec does not encode yet.</exception>
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("WebP encode lands in Task 20.");
}
