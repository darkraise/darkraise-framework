using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs;

/// <summary>
/// An immutable set of codecs, asked in resolution order: priority descending, then the order they were added. Safe to
/// share between threads.
/// </summary>
public sealed class CodecRegistry
{
    private readonly (IImageCodec Codec, int Priority)[] _entries;
    private readonly IImageCodec[] _codecs;

    internal CodecRegistry((IImageCodec Codec, int Priority)[] entries)
    {
        // OrderByDescending is a stable sort, so equal priorities keep their add order.
        _entries = [.. entries.OrderByDescending(entry => entry.Priority)];
        _codecs = Array.ConvertAll(_entries, entry => entry.Codec);
        Codecs = Array.AsReadOnly(_codecs);
    }

    /// <summary>The codecs in resolution order.</summary>
    public IReadOnlyList<IImageCodec> Codecs { get; }

    /// <summary>A registry of the built-in PNG, BMP, GIF and JPEG codecs at <see cref="CodecPriority.Default"/>.</summary>
    /// <returns>The registry.</returns>
    public static CodecRegistry CreateDefault() =>
        new CodecRegistryBuilder().Add(new PngCodec()).Add(new BmpCodec()).Add(new GifCodec()).Add(new JpegCodec()).Build();

    /// <summary>A builder holding this registry's codecs with their priorities, to add more to.</summary>
    /// <returns>The builder.</returns>
    public CodecRegistryBuilder ToBuilder()
    {
        var builder = new CodecRegistryBuilder();
        foreach (var (codec, priority) in _entries)
            builder.Add(codec, priority);
        return builder;
    }

    /// <summary>
    /// Names the format of <paramref name="source"/> from its content: every decoding codec's
    /// <see cref="IImageCodec.Sniff"/> in resolution order, then, when all of them missed and a hint is given, their
    /// <see cref="IImageCodec.SniffWithHint"/>. The hint never overrides a content match.
    /// </summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="extensionHint">The file extension with its dot, if known.</param>
    /// <returns>The matching codec's format, or null when no decoding codec recognises the source.</returns>
    /// <exception cref="CodecFaultException">A codec's sniff threw.</exception>
    public ImageFormatInfo? Detect(IByteSource source, string? extensionHint = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return DetectIn(ReadHeader(source, MaxDecoderSniffLength()), extensionHint)?.Format;
    }

    /// <summary>Reads the description of the image in <paramref name="source"/> without decoding its pixels.</summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="limits">The limits to enforce; <see cref="DecodeLimits.Default"/> when null.</param>
    /// <param name="extensionHint">The file extension with its dot, if known.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The image's description.</returns>
    /// <exception cref="CodecUnavailableException">The content is a known format no codec here decodes.</exception>
    /// <exception cref="UnsupportedFormatException">No codec here and no known signature recognises the content.</exception>
    /// <exception cref="ImageLimitExceededException">The source or the image passes <paramref name="limits"/>.</exception>
    /// <exception cref="CodecFaultException">The codec failed with something other than a file-format, I/O, cancellation or memory failure.</exception>
    public ImageInfo Identify(
        IByteSource source,
        DecodeLimits? limits = null,
        string? extensionHint = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        DecodeLimits checkedLimits = limits ?? DecodeLimits.Default;
        IImageCodec codec = ResolveDecoder(source, checkedLimits, 0, extensionHint);
        return Invoke(codec, () => codec.Identify(source, checkedLimits, cancellationToken));
    }

    /// <summary>Decodes one frame of <paramref name="source"/> into <paramref name="sink"/>.</summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="request">The frame, region, target size and limits.</param>
    /// <param name="sink">Receives the header and rows.</param>
    /// <param name="extensionHint">The file extension with its dot, if known.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <returns>The image's description.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The frame is negative.</exception>
    /// <exception cref="ArgumentException">
    /// The request carries both <see cref="DecodeRequest.Region"/> and <see cref="DecodeRequest.TargetSize"/>, or the frame
    /// is not 0 and the codec decodes one frame only.
    /// </exception>
    /// <exception cref="CodecUnavailableException">The content is a known format no codec here decodes.</exception>
    /// <exception cref="UnsupportedFormatException">No codec here and no known signature recognises the content.</exception>
    /// <exception cref="ImageLimitExceededException">The source, the frame index or the image passes the request's limits.</exception>
    /// <exception cref="CodecFaultException">The codec failed with something other than a file-format, I/O, cancellation or memory failure.</exception>
    public ImageInfo Decode(
        IByteSource source,
        DecodeRequest request,
        IPixelSink sink,
        string? extensionHint = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        if (request.Region is not null && request.TargetSize is not null)
            throw new ArgumentException(
                $"A request cannot carry both {nameof(DecodeRequest.Region)} and {nameof(DecodeRequest.TargetSize)}.",
                nameof(request)
            );
        IImageCodec codec = ResolveDecoder(source, request.Limits, request.Frame, extensionHint);
        return Invoke(codec, () => codec.Decode(source, request, sink, cancellationToken));
    }

    /// <summary>
    /// Decodes one frame of <paramref name="source"/> into a new buffer carrying the image's ICC profile and orientation,
    /// in <paramref name="target"/> when given and in the codec's native format otherwise. The decode's
    /// <see cref="ImageInfo.Warnings"/> are dropped: a caller that needs them decodes with <see cref="Decode"/>.
    /// </summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="frame">The frame index.</param>
    /// <param name="limits">The limits to enforce; <see cref="DecodeLimits.Default"/> when null.</param>
    /// <param name="target">The format to convert to, or null for the native format.</param>
    /// <param name="extensionHint">The file extension with its dot, if known.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <returns>The buffer, which the caller owns.</returns>
    /// <exception cref="CodecUnavailableException">
    /// The content is a known format no codec here decodes, or no conversion reaches <paramref name="target"/>.
    /// </exception>
    /// <exception cref="UnsupportedFormatException">No codec here and no known signature recognises the content.</exception>
    /// <exception cref="ImageLimitExceededException">The source, the frame index or the image passes <paramref name="limits"/>.</exception>
    /// <exception cref="CodecFaultException">The codec failed with something other than a file-format, I/O, cancellation or memory failure.</exception>
    public PixelBuffer DecodeToBuffer(
        IByteSource source,
        int frame = 0,
        DecodeLimits? limits = null,
        PixelFormat? target = null,
        string? extensionHint = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        var request = new DecodeRequest { Frame = frame, Limits = limits ?? DecodeLimits.Default };
        IImageCodec codec = ResolveDecoder(source, request.Limits, frame, extensionHint);
        using var buffer = new BufferSink();
        IPixelSink sink = target is { } format ? new ConvertingSink(buffer, format) : buffer;
        Invoke(codec, () => codec.Decode(source, request, sink, cancellationToken));
        return buffer.TakeBuffer();
    }

    /// <summary>Decodes exactly <paramref name="region"/> of one frame of <paramref name="source"/> into a new buffer.</summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="frame">The frame index.</param>
    /// <param name="region">The region, in stored pixel coordinates.</param>
    /// <param name="limits">The limits to enforce; <see cref="DecodeLimits.Default"/> when null.</param>
    /// <param name="extensionHint">The file extension with its dot, if known.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <returns>The buffer, which the caller owns.</returns>
    /// <exception cref="ArgumentException">The region is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The region is not inside the image, or the frame is negative.</exception>
    /// <exception cref="CodecUnavailableException">The content is a known format no codec here decodes.</exception>
    /// <exception cref="UnsupportedFormatException">No codec here and no known signature recognises the content.</exception>
    /// <exception cref="ImageLimitExceededException">The source, the frame index or the image passes <paramref name="limits"/>.</exception>
    /// <exception cref="CodecFaultException">The codec failed with something other than a file-format, I/O, cancellation or memory failure.</exception>
    public PixelBuffer DecodeRegion(
        IByteSource source,
        int frame,
        RectI region,
        DecodeLimits? limits = null,
        string? extensionHint = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        DecodeLimits checkedLimits = limits ?? DecodeLimits.Default;
        IImageCodec codec = ResolveDecoder(source, checkedLimits, frame, extensionHint);
        ImageInfo info = Invoke(codec, () => codec.Identify(source, checkedLimits, cancellationToken));
        if (region.IsEmpty)
            throw new ArgumentException($"The region {region} is empty.", nameof(region));
        if (region.X < 0 || region.Y < 0 || region.Right > info.Width || region.Bottom > info.Height)
            throw new ArgumentOutOfRangeException(
                nameof(region),
                region,
                $"The region is not inside the {info.Width}x{info.Height} image."
            );
        return Invoke(codec, () => codec.DecodeRegion(source, frame, region, checkedLimits, cancellationToken));
    }

    /// <summary>Encodes <paramref name="frames"/> as <paramref name="formatId"/> into <paramref name="output"/>.</summary>
    /// <param name="formatId">The format id, compared ordinally.</param>
    /// <param name="frames">The frames, pulled one at a time.</param>
    /// <param name="output">Receives the encoded image.</param>
    /// <param name="options">The encode options.</param>
    /// <param name="cancellationToken">Cancels the encode.</param>
    /// <exception cref="CodecUnavailableException">No codec here encodes <paramref name="formatId"/>.</exception>
    /// <exception cref="ArgumentException">A second frame reaches a codec that encodes one frame only.</exception>
    /// <exception cref="CodecFaultException">The codec failed with something other than a file-format, I/O, cancellation or memory failure.</exception>
    public void Encode(
        string formatId,
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(formatId);
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        IImageCodec codec =
            Find(formatId, CodecCapabilities.Encode)
            ?? throw new CodecUnavailableException($"No codec encodes {formatId} in this registry.");
        var guarded = new FrameGuard(frames, (codec.Capabilities & CodecCapabilities.MultiFrameEncode) != 0);
        Invoke(
            codec,
            () =>
            {
                codec.Encode(guarded, output, options, cancellationToken);
                return true;
            },
            guarded
        );
    }

    /// <summary>The first codec in resolution order for <paramref name="formatId"/> that can do everything in <paramref name="needed"/>.</summary>
    /// <param name="formatId">The format id, compared ordinally.</param>
    /// <param name="needed">The capabilities the codec must have.</param>
    /// <returns>The codec, or null when none qualifies.</returns>
    public IImageCodec? Find(string formatId, CodecCapabilities needed)
    {
        ArgumentNullException.ThrowIfNull(formatId);
        foreach (var codec in _codecs)
            if (string.Equals(codec.Format.Id, formatId, StringComparison.Ordinal) && (codec.Capabilities & needed) == needed)
                return codec;
        return null;
    }

    private IImageCodec ResolveDecoder(IByteSource source, DecodeLimits limits, int frame, string? extensionHint)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (source.Length > limits.MaxInputBytes)
            throw new ImageLimitExceededException($"The source is {source.Length} bytes; the limit is {limits.MaxInputBytes}.");
        byte[] header = ReadHeader(source, Math.Max(MaxDecoderSniffLength(), KnownSignatures.Length));
        // The codec that recognised the content decodes it: a higher-priority codec of the same id that declined may
        // not read this variant at all.
        IImageCodec? codec = DetectIn(header, extensionHint);
        if (codec is null)
        {
            string? known = KnownSignatures.Match(header);
            throw known is null
                ? new UnsupportedFormatException("No codec in this registry recognises the content.")
                : new CodecUnavailableException($"No codec decodes {known} in this registry.");
        }
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        if (frame >= limits.MaxFrames)
            throw new ImageLimitExceededException($"Frame {frame} is past the limit of {limits.MaxFrames} frames.");
        if (frame > 0 && (codec.Capabilities & CodecCapabilities.MultiFrameDecode) == 0)
            throw new ArgumentException(
                $"The '{codec.Format.Id}' codec decodes frame 0 only; frame {frame} was requested.",
                nameof(frame)
            );
        return codec;
    }

    private IImageCodec? DetectIn(byte[] header, string? extensionHint)
    {
        foreach (var codec in _codecs)
            if ((codec.Capabilities & CodecCapabilities.Decode) != 0 && Invoke(codec, () => codec.Sniff(Prefix(header, codec))))
                return codec;
        if (extensionHint is null)
            return null;
        string extension = extensionHint.ToLowerInvariant();
        foreach (var codec in _codecs)
            if (
                (codec.Capabilities & CodecCapabilities.Decode) != 0
                && Invoke(codec, () => codec.SniffWithHint(Prefix(header, codec), extension))
            )
                return codec;
        return null;
    }

    private int MaxDecoderSniffLength()
    {
        int length = 0;
        foreach (var codec in _codecs)
            if ((codec.Capabilities & CodecCapabilities.Decode) != 0)
                length = Math.Max(length, codec.SniffLength);
        return length;
    }

    private static byte[] ReadHeader(IByteSource source, int length)
    {
        var buffer = new byte[(int)Math.Min(source.Length, length)];
        int read = source.ReadAt(0, buffer);
        return read == buffer.Length ? buffer : buffer[..read];
    }

    // Everything a codec throws reaches the caller as a FileFormatException, except what a caller must see as itself:
    // cancellation, I/O, memory exhaustion, and the registry's own refusal of an extra frame (thrown inside the
    // codec's pull from the guard).
    private static T Invoke<T>(IImageCodec codec, Func<T> call, FrameGuard? guard = null)
    {
        try
        {
            return call();
        }
        catch (Exception ex)
            when (ex is not (OperationCanceledException or FileFormatException or IOException or OutOfMemoryException)
                && !ReferenceEquals(ex, guard?.Thrown)
            )
        {
            throw new CodecFaultException(codec.Format.Id, ex);
        }
    }

    private static ReadOnlySpan<byte> Prefix(byte[] header, IImageCodec codec) =>
        header.AsSpan(0, Math.Min(header.Length, codec.SniffLength));

    private sealed class FrameGuard(IEnumerable<EncodeFrame> frames, bool multiFrame) : IEnumerable<EncodeFrame>
    {
        public ArgumentException? Thrown { get; private set; }

        public IEnumerator<EncodeFrame> GetEnumerator()
        {
            bool first = true;
            foreach (var frame in frames)
            {
                if (!first && !multiFrame)
                {
                    Thrown = new ArgumentException("The codec encodes a single frame; a second frame was given.");
                    throw Thrown;
                }
                first = false;
                yield return frame;
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
