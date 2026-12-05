using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>
/// The GIF codec: decodes every frame of a GIF composited with its disposal and transparency, as straight
/// <see cref="PixelFormat.Rgba8"/> at the canvas size, and encodes one or more straight <see cref="PixelFormat.Bgra8"/>
/// or <see cref="PixelFormat.Rgba8"/> frames as a GIF89a, each frame after the first cropped to the region that changed
/// with the disposal that keeps it exact, under one global or one local colour table per frame
/// (<see cref="GifEncoderOptions.Palette"/>).
/// </summary>
public sealed class GifCodec : IImageCodec
{
    private const int BandRows = 256;

    /// <summary>Creates the codec; it holds no state.</summary>
    public GifCodec() { }

    private static readonly ImageFormatInfo Info = new("gif", "GIF", ["image/gif"], [".gif"]);

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities =>
        CodecCapabilities.Decode
        | CodecCapabilities.Encode
        | CodecCapabilities.MultiFrameDecode
        | CodecCapabilities.MultiFrameEncode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Bgra8, PixelFormat.Rgba8];

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.IccProfile | MetadataSupport.Xmp;

    /// <inheritdoc />
    public int SniffLength => 4;

    /// <inheritdoc />
    public bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith("GIF8"u8);

    /// <inheritdoc />
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        return Describe(GifBlockReader.Read(source, limits, cancellationToken));
    }

    // Every frame is delivered as Rgba8 at the canvas size; one frame is a still with no animation (Decision 8 and 9:
    // loop count in plays, delays as stored centiseconds).
    internal static ImageInfo Describe(GifFile gif) =>
        new()
        {
            FormatId = Info.Id,
            Width = gif.CanvasWidth,
            Height = gif.CanvasHeight,
            PixelFormat = PixelFormat.Rgba8,
            BitsPerSample = 8,
            FrameCount = gif.Frames.Count,
            Animation =
                gif.Frames.Count > 1
                    ? new AnimationInfo
                    {
                        LoopCount = gif.LoopCount,
                        FrameDelays = [.. gif.Frames.Select(f => TimeSpan.FromTicks(f.DelayCs * 100_000L))],
                    }
                    : null,
            Warnings = gif.Warnings,
            IccProfile = gif.IccProfile,
            Xmp = gif.Xmp,
        };

    /// <inheritdoc />
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        GifFile gif = Open(source, request, cancellationToken);
        return DecodeFrames(source, gif, request, new OneFrameSink(sink), request.Frame, cancellationToken);
    }

    /// <inheritdoc />
    public ImageInfo DecodeFrames(IByteSource source, DecodeRequest request, IFrameSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        GifFile gif = Open(source, request, cancellationToken);
        return DecodeFrames(source, gif, request, sink, gif.Frames.Count - 1, cancellationToken);
    }

    private static GifFile Open(IByteSource source, DecodeRequest request, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(request.Frame, nameof(request));
        GifFile gif = GifBlockReader.Read(source, request.Limits, cancellationToken);
        if (request.Frame >= gif.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Frame,
                $"The GIF has {gif.Frames.Count} frame(s); frame {request.Frame} does not exist."
            );
        }
        return gif;
    }

    // Composites frames 0..lastFrame and delivers each from request.Frame on (spec §3 Output). The canvas and one region
    // copy are charged once before either is allocated, then each frame's descriptor area before it is decoded (§4).
    private static ImageInfo DecodeFrames(
        IByteSource source,
        GifFile gif,
        DecodeRequest request,
        IFrameSink sink,
        int lastFrame,
        CancellationToken cancellationToken
    )
    {
        var canvasRect = new RectI(0, 0, gif.CanvasWidth, gif.CanvasHeight);
        RectI extent = request.Region is { } region ? RectI.Intersect(region, canvasRect) : canvasRect;
        if (extent.IsEmpty)
            throw new ArgumentOutOfRangeException(
                nameof(request),
                $"The region {request.Region} misses the {gif.CanvasWidth}x{gif.CanvasHeight} canvas."
            );
        long canvasBytes = (long)gif.CanvasWidth * gif.CanvasHeight * 4;
        if (canvasBytes > Array.MaxLength)
            throw new ImageLimitExceededException($"The GIF canvas needs {canvasBytes} bytes, more than one buffer can hold.");
        long copyBytes = GifCompositor.CopyBytes(gif, lastFrame);
        long limit = request.Limits.MaxDecompressedBytes;
        long charged = canvasBytes + copyBytes;
        if (charged > limit)
            throw new ImageLimitExceededException(
                $"The GIF canvas and its restore copy need {charged} bytes; the limit is {limit}."
            );

        var compositor = new GifCompositor(
            gif,
            AllocationHook.Allocate<byte>(canvasBytes),
            copyBytes > 0 ? AllocationHook.Allocate<byte>(copyBytes) : null,
            cancellationToken
        );
        var warnings = new List<DecodeWarning>();
        for (int index = 0; index <= lastFrame; index++)
        {
            GifFrameRecord frame = gif.Frames[index];
            charged += (long)frame.Width * frame.Height;
            if (charged > limit)
                throw new ImageLimitExceededException(
                    $"The GIF's canvas, restore copy and frames 0 to {index} need {charged} bytes; the limit is {limit}."
                );
            compositor.Prepare(index);
            IPixelSink? output = null;
            if (index >= request.Frame)
            {
                // A one-frame GIF is a still: no animation, so no delay (Decision 9).
                TimeSpan delay = gif.Frames.Count > 1 ? TimeSpan.FromTicks(frame.DelayCs * 100_000L) : TimeSpan.Zero;
                output = sink.BeginFrame(index, delay);
                if (output is null)
                    break;
            }
            compositor.Save(index);
            GifFrameDecoder.Draw(source, gif, index, compositor.Canvas, warnings, cancellationToken);
            if (output is not null)
                Deliver(gif, compositor.Canvas, extent, output, cancellationToken);
        }
        ImageInfo info = Describe(gif);
        return warnings.Count == 0 ? info : info with { Warnings = [.. gif.Warnings, .. warnings] };
    }

    // The Rgba8 canvas, or its Bgra8 twin for a sink that chooses it, cropped to the extent in bands.
    private static void Deliver(GifFile gif, byte[] canvas, RectI extent, IPixelSink output, CancellationToken cancellationToken)
    {
        PixelFormat format = PixelFormat.Rgba8;
        if (
            output is IFormatChoosingSink chooser
            && chooser.ChooseFormat(format, [PixelFormat.Rgba8, PixelFormat.Bgra8]) == PixelFormat.Bgra8
        )
            format = PixelFormat.Bgra8;
        output.Begin(new ImageHeader(new SizeI(gif.CanvasWidth, gif.CanvasHeight), format, 1, gif.IccProfile, extent));

        int stride = gif.CanvasWidth * 4;
        int rowBytes = extent.Width * 4;
        int left = extent.X * 4;
        if (format == PixelFormat.Rgba8)
        {
            for (int bandY = 0; bandY < extent.Height; bandY += BandRows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(BandRows, extent.Height - bandY);
                int start = ((extent.Y + bandY) * stride) + left;
                output.WriteRows(0, bandY, count, canvas.AsSpan(start, ((count - 1) * stride) + rowBytes), stride);
            }
            return;
        }

        byte[] band = CodecBuffers.Rent(rowBytes * Math.Min(BandRows, extent.Height));
        try
        {
            for (int bandY = 0; bandY < extent.Height; bandY += BandRows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(BandRows, extent.Height - bandY);
                for (int r = 0; r < count; r++)
                {
                    ReadOnlySpan<byte> from = canvas.AsSpan(((extent.Y + bandY + r) * stride) + left, rowBytes);
                    Span<byte> to = band.AsSpan(r * rowBytes, rowBytes);
                    for (int at = 0; at < rowBytes; at += 4)
                    {
                        to[at] = from[at + 2];
                        to[at + 1] = from[at + 1];
                        to[at + 2] = from[at];
                        to[at + 3] = from[at + 3];
                    }
                }
                output.WriteRows(0, bandY, count, band.AsSpan(0, count * rowBytes), rowBytes);
            }
        }
        finally
        {
            CodecBuffers.Return(band);
        }
    }

    // Decode delivers only the requested frame, the one frame the decoder begins.
    private sealed class OneFrameSink(IPixelSink sink) : IFrameSink
    {
        public IPixelSink BeginFrame(int index, TimeSpan delay) => sink;
    }

    /// <summary>
    /// Encodes the frames as a GIF, each frame cropped to the pixels that changed (spec §5). Frames are written as the
    /// next one is pulled, so in <see cref="GifPaletteMode.Local"/> mode a frame refused with
    /// <see cref="ArgumentException"/> leaves the frames before the one preceding it in <paramref name="output"/>
    /// (only the header when frame 1 is refused), ending on a block boundary: discard the output after any exception.
    /// </summary>
    /// <param name="frames">The frames, <see cref="PixelFormat.Bgra8"/> or <see cref="PixelFormat.Rgba8"/>, all of frame 0's size.</param>
    /// <param name="output">The stream written to.</param>
    /// <param name="options">The options; <see cref="GifEncoderOptions"/>, or defaults keeping the options' metadata.</param>
    /// <param name="cancellationToken">Checked every 256 rows and before each frame's image data.</param>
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
        GifEncoder.Encode(
            frames,
            output,
            options as GifEncoderOptions ?? new GifEncoderOptions { Metadata = options.Metadata },
            cancellationToken
        );
    }
}
