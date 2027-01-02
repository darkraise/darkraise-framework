using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs;

/// <summary>
/// One image format's decoder and encoder: stateless and safe to call concurrently. A member outside
/// <see cref="Capabilities"/> throws <see cref="NotSupportedException"/>.
/// </summary>
public interface IImageCodec
{
    /// <summary>The format this codec reads and writes.</summary>
    ImageFormatInfo Format { get; }

    /// <summary>What this codec can do.</summary>
    CodecCapabilities Capabilities { get; }

    /// <summary>The formats <see cref="Encode"/> accepts; empty without <see cref="CodecCapabilities.Encode"/>.</summary>
    IReadOnlyList<PixelFormat> EncodeFormats { get; }

    /// <summary>The metadata blocks the format can hold.</summary>
    MetadataSupport MetadataSupport { get; }

    /// <summary>The header bytes <see cref="Sniff"/> needs, at most 4096.</summary>
    int SniffLength { get; }

    /// <summary>Whether <paramref name="header"/> starts a file of this format; false for a header too short to tell. Never throws.</summary>
    /// <param name="header">The first bytes of the source, up to <see cref="SniffLength"/>.</param>
    bool Sniff(ReadOnlySpan<byte> header);

    /// <summary>
    /// For a format with a weak or no signature: whether <paramref name="header"/> and <paramref name="extension"/>
    /// together name this format. Asked only after every codec's <see cref="Sniff"/> missed.
    /// </summary>
    /// <param name="header">The first bytes of the source, up to <see cref="SniffLength"/>.</param>
    /// <param name="extension">The lower-case file extension with its dot.</param>
    bool SniffWithHint(ReadOnlySpan<byte> header, string extension) => false;

    /// <summary>Reads the image's description without decoding its pixels.</summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken);

    /// <summary>
    /// Decodes one frame into <paramref name="sink"/> and returns what <see cref="Identify"/> would, plus the warnings of the
    /// decode. A codec may deliver more than <see cref="DecodeRequest.Region"/>, up to the whole frame;
    /// <see cref="ImageHeader.Extent"/> says what it delivers.
    /// </summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="request">The frame, region, target size and limits.</param>
    /// <param name="sink">Receives the header and rows.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <exception cref="ArgumentException">
    /// The request carries both <see cref="DecodeRequest.Region"/> and <see cref="DecodeRequest.TargetSize"/>.
    /// </exception>
    ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken);

    /// <summary>
    /// Decodes the frames from <see cref="DecodeRequest.Frame"/> onwards, in order, each fully composited and cropped to
    /// <see cref="DecodeRequest.Region"/>, into the pixel sink <paramref name="sink"/> returns for it, and returns what
    /// <see cref="Decode"/> would. A decode that fails may already have delivered frames. Without
    /// <see cref="CodecCapabilities.MultiFrameDecode"/> the default delivers frame 0 alone with a zero delay through
    /// <see cref="Decode"/>, or returns <see cref="Identify"/>'s description when the sink declines it; a codec with
    /// <see cref="CodecCapabilities.MultiFrameDecode"/> overrides this method.
    /// </summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="request">The first frame, region, target size and limits.</param>
    /// <param name="sink">Receives each frame.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <exception cref="ArgumentException">
    /// The request carries both <see cref="DecodeRequest.Region"/> and <see cref="DecodeRequest.TargetSize"/>, or the region
    /// misses a frame.
    /// </exception>
    /// <exception cref="NotSupportedException">The codec has <see cref="CodecCapabilities.MultiFrameDecode"/> and does not override this method.</exception>
    ImageInfo DecodeFrames(IByteSource source, DecodeRequest request, IFrameSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        if (Capabilities.HasFlag(CodecCapabilities.MultiFrameDecode))
            throw new NotSupportedException($"{GetType().Name} has MultiFrameDecode but does not implement DecodeFrames.");
        request.RefuseRegionWithTargetSize();
        var pixels = sink.BeginFrame(0, TimeSpan.Zero);
        return pixels is null
            ? Identify(source, request.Limits, cancellationToken)
            : Decode(
                source,
                request,
                request.Region is { } region ? new CroppingSink(pixels, region) : pixels,
                cancellationToken
            );
    }

    /// <summary>Decodes exactly <paramref name="region"/> of one frame into a new buffer.</summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="frame">The frame index.</param>
    /// <param name="region">The region, in stored pixel coordinates.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <exception cref="ArgumentException">The region is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The region is not inside the image.</exception>
    PixelBuffer DecodeRegion(
        IByteSource source,
        int frame,
        RectI region,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        var sink = new RegionSink(region);
        try
        {
            Decode(
                source,
                new DecodeRequest
                {
                    Frame = frame,
                    Region = region,
                    Limits = limits,
                },
                sink,
                cancellationToken
            );
            return sink.TakeBuffer();
        }
        finally
        {
            sink.Dispose();
        }
    }

    /// <summary>Encodes <paramref name="frames"/>, pulling one at a time, into <paramref name="output"/>.</summary>
    /// <param name="frames">The frames, each in one of <see cref="EncodeFormats"/>.</param>
    /// <param name="output">Receives the encoded image.</param>
    /// <param name="options">The encode options.</param>
    /// <param name="cancellationToken">Cancels the encode.</param>
    /// <exception cref="ArgumentException">
    /// A frame is outside <see cref="EncodeFormats"/>, or several frames reach a codec without
    /// <see cref="CodecCapabilities.MultiFrameEncode"/>.
    /// </exception>
    void Encode(IEnumerable<EncodeFrame> frames, Stream output, EncoderOptions options, CancellationToken cancellationToken);
}
