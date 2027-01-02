using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.WebP;

/// <summary>
/// The WebP codec: reads lossy (VP8, with ALPH alpha), lossless (VP8L) and animated WebP files, each frame composited
/// as straight <see cref="PixelFormat.Rgba8"/> at the canvas size, and writes lossy, lossy with alpha, lossless and
/// animated files with ICC, EXIF and XMP metadata, byte-identical to libwebp 1.6.0.
/// </summary>
public sealed class WebPCodec : IImageCodec, IPushEncodingCodec
{
    private static readonly ImageFormatInfo Info = new("webp", "WebP", ["image/webp"], [".webp"]);

    internal const string CorruptFrameCode = "webp.corrupt-frame-data";

    private const uint AlphId = 0x48504c41; // "ALPH"
    private const uint Vp8Id = 0x20385056; // "VP8 "
    private const uint Vp8LId = 0x4c385056; // "VP8L"

    // Counts the VP8, VP8L and ALPH decoders this thread constructs, so a test sees that Identify decodes no bitstream.
    [ThreadStatic]
    internal static int BitstreamDecodersCreated;

    /// <summary>Creates the codec; it holds no state.</summary>
    public WebPCodec() { }

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities =>
        CodecCapabilities.Decode
        | CodecCapabilities.MultiFrameDecode
        | CodecCapabilities.Encode
        | CodecCapabilities.MultiFrameEncode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Bgra8, PixelFormat.Rgba8];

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
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        WebPFile file = Open(source, request, cancellationToken);
        return DecodeFrames(source, file, request, new OneFrameSink(sink), request.Frame, cancellationToken);
    }

    /// <inheritdoc />
    public ImageInfo DecodeFrames(IByteSource source, DecodeRequest request, IFrameSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        WebPFile file = Open(source, request, cancellationToken);
        return DecodeFrames(source, file, request, sink, file.Frames.Count - 1, cancellationToken);
    }

    private static WebPFile Open(IByteSource source, DecodeRequest request, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(request.Frame, nameof(request));
        WebPFile file = WebPChunkWalker.Walk(source, request.Limits, cancellationToken);
        if (request.Frame >= file.Frames.Count)
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Frame,
                $"The WebP has {file.Frames.Count} frame(s); frame {request.Frame} does not exist."
            );
        return file;
    }

    // Composites frames 0..lastFrame and delivers each from request.Frame on (spec §3 Output). Against
    // MaxDecompressedBytes (§4): the canvas before it is allocated, then each frame's rectangle, cumulatively, before
    // that frame is decoded; a frame's working buffers are charged on top and their charge ends with the frame. Chunk
    // payloads are read through a RiffReader, whose own budget never releases.
    private static ImageInfo DecodeFrames(
        IByteSource source,
        WebPFile file,
        DecodeRequest request,
        IFrameSink sink,
        int lastFrame,
        CancellationToken cancellationToken
    )
    {
        var canvasRect = new RectI(0, 0, file.CanvasWidth, file.CanvasHeight);
        RectI extent = request.Region is { } region ? RectI.Intersect(region, canvasRect) : canvasRect;
        if (extent.IsEmpty)
            throw new ArgumentOutOfRangeException(
                nameof(request),
                $"The region {request.Region} misses the {file.CanvasWidth}x{file.CanvasHeight} canvas."
            );
        DecodeLimits limits = request.Limits;
        long canvasBytes = (long)file.CanvasWidth * file.CanvasHeight * 4;
        if (canvasBytes > Array.MaxLength)
            throw new LimitExceededException($"The WebP canvas needs {canvasBytes} bytes, more than one buffer can hold.");
        if (canvasBytes > limits.MaxDecompressedBytes)
            throw new LimitExceededException(
                $"The WebP canvas needs {canvasBytes} bytes; the limit is {limits.MaxDecompressedBytes}."
            );

        long charged = canvasBytes;
        RiffReader payloads = RiffReader.Open(
            source,
            limits.ToContainerLimits() with
            {
                MaxEntries = WebPChunkWalker.MaxEntriesFor(limits),
            },
            cancellationToken
        );
        // The first frame, which nothing is under, is decoded on the canvas when it covers it.
        WebPFrameRecord first = file.Frames[0];
        bool firstCovers = first is { X: 0, Y: 0 } && first.Width == file.CanvasWidth && first.Height == file.CanvasHeight;
        if (
            firstCovers
            && !file.IsAnimation
            && extent == canvasRect
            && sink is OneFrameSink one
            && ConvertingSink.Direct(one.Sink, PixelFormat.Rgba8, CanvasDelivery.Formats, out PixelFormat format) is { } direct
        )
        {
            WebPCheckpoints.Check(WebPCheckpoint.Frame, 0, cancellationToken);
            Charge(0, (int)canvasBytes);
            var size = new SizeI(file.CanvasWidth, file.CanvasHeight);
            var header = new ImageHeader(size, format, file.Orientation, file.Icc, extent);
            DecodeFrame(source, payloads, first, direct.BeginDirect(header).Span, format, limits, charged, cancellationToken);
            direct.EndDirect();
            return Describe(file);
        }

        byte[] canvas = CodecBuffers.Rent((int)canvasBytes);
        if (!firstCovers)
            canvas.AsSpan(0, (int)canvasBytes).Clear();
        var compositor = new WebPCompositor(file, canvas, index => HasAlpha(source, file.Frames[index]), cancellationToken);
        byte[]? frameBuffer = null;
        var warnings = new List<DecodeWarning>();
        for (int index = 0; index <= lastFrame; index++)
        {
            WebPFrameRecord frame = file.Frames[index];
            int frameBytes = frame.Width * frame.Height * 4;
            Charge(index, frameBytes);
            compositor.Prepare(index);
            IPixelSink? output = null;
            if (index >= request.Frame)
            {
                TimeSpan delay = file.IsAnimation
                    ? TimeSpan.FromTicks(frame.DurationMs * TimeSpan.TicksPerMillisecond)
                    : TimeSpan.Zero;
                output = sink.BeginFrame(index, delay);
                if (output is null)
                    break;
            }

            bool onCanvas = index == 0 && firstCovers;
            if (!onCanvas && (frameBuffer is null || frameBuffer.Length < frameBytes))
                frameBuffer = AllocationHook.Allocate<byte>(frameBytes);
            Span<byte> rgba = (onCanvas ? canvas : frameBuffer).AsSpan(0, frameBytes);
            bool drawn = true;
            try
            {
                DecodeFrame(source, payloads, frame, rgba, PixelFormat.Rgba8, limits, charged, cancellationToken);
            }
            catch (MalformedFileException error) when (index > 0)
            {
                // Ruling 18: a corrupt later frame inside a complete ANMF is counted and draws nothing.
                warnings.Add(
                    new DecodeWarning(CorruptFrameCode, $"frame {index}, ANMF chunk at byte {frame.AnmfOffset}: {error.Message}")
                );
                drawn = false;
            }

            if (drawn && !onCanvas)
                compositor.Draw(index, rgba);
            if (output is not null)
                CanvasDelivery.Deliver(
                    compositor.Canvas,
                    file.CanvasWidth,
                    file.CanvasHeight,
                    file.Orientation,
                    file.Icc,
                    extent,
                    output,
                    cancellationToken
                );
        }

        CodecBuffers.Return(canvas);
        ImageInfo info = Describe(file);
        return warnings.Count == 0 ? info : info with { Warnings = [.. file.Warnings, .. warnings] };

        void Charge(int index, int frameBytes)
        {
            charged += frameBytes;
            if (charged > limits.MaxDecompressedBytes)
                throw new LimitExceededException(
                    $"The WebP canvas and frames 0 to {index} need {charged} bytes; the limit is {limits.MaxDecompressedBytes}."
                );
        }
    }

    // One frame's bitstreams into rgba (Width x Height of format, tight), rows the bitstream does not reach transparent
    // black. charged holds the canvas and the rectangles so far; the frame's working buffers are charged on a copy.
    private static void DecodeFrame(
        IByteSource source,
        RiffReader payloads,
        WebPFrameRecord frame,
        Span<byte> rgba,
        PixelFormat format,
        DecodeLimits limits,
        long charged,
        CancellationToken cancellationToken
    )
    {
        if (frame.Lossless)
        {
            // idec_dec.c DecodeVP8LHeader: a cut VP8L payload below an eighth of its declared size yields no picture.
            if (frame.CutOff && frame.ImageSize < DeclaredSize(source, frame.ImageOffset) >> 3)
                throw new MalformedFileException(
                    $"The input ends {frame.ImageSize} bytes into the VP8L chunk at byte {frame.ImageOffset - 8}, before an eighth of its payload."
                );
            byte[] data = payloads.ReadData(new RiffChunk(Vp8LId, frame.ImageOffset, frame.ImageSize));
            Span<uint> argb = MemoryMarshal.Cast<byte, uint>(rgba);
            Vp8LDecoder.Decode(
                data,
                frame.Width,
                frame.Height,
                argb,
                Vp8LDecodeMode.Image,
                frame.CutOff,
                limits,
                ref charged,
                cancellationToken,
                out _
            );
            // 0xAARRGGBB words are B, G, R, A in memory.
            if (format != PixelFormat.Bgra8)
                Swap(rgba, frame, PixelFormat.Bgra8, format);
            return;
        }

        // The VP8 decoder gets what libwebp hands it: a still's bytes from its payload to the end of the input
        // (DecodeInto), read only as far as its partitions can consume, an animation frame's payload and pad byte
        // (GetFramePayload).
        Vp8Decoder vp8;
        if (frame.AnmfOffset < 0 && !frame.CutOff)
        {
            long payload = frame.ImageOffset;
            vp8 = Vp8Decoder.FromPayload(
                source.Length - payload,
                (offset, count) => payloads.ReadData(new RiffChunk(Vp8Id, payload + offset, count)),
                limits,
                ref charged
            );
        }
        else
        {
            long end =
                frame.AnmfOffset < 0 ? source.Length
                : frame.CutOff ? frame.ImageOffset + frame.ImageSize
                : Math.Min(frame.ImageOffset + frame.ImageSize + (frame.ImageSize & 1), source.Length);
            byte[] vp8Data = payloads.ReadData(new RiffChunk(Vp8Id, frame.ImageOffset, end - frame.ImageOffset));
            vp8 = new Vp8Decoder(vp8Data, frame.CutOff, limits, ref charged);
        }
        int stride = frame.Width * 4;
        vp8.DecodeRgba(rgba, stride, cancellationToken);
        charged += vp8.YuvPlaneBytes;
        int rows = vp8.RowsAvailable;
        rgba[(rows * stride)..].Clear();
        if (format != PixelFormat.Rgba8)
            Swap(rgba, frame, PixelFormat.Rgba8, format);
        if (frame.AlphaOffset < 0)
            return;

        long planeBytes = (long)frame.Width * frame.Height;
        if (charged + planeBytes > limits.MaxDecompressedBytes)
            throw new LimitExceededException(
                $"The ALPH plane needs {planeBytes} bytes beyond the {charged} already charged; the limit is {limits.MaxDecompressedBytes}."
            );
        charged += planeBytes;
        byte[] plane = CodecBuffers.Rent(checked((int)planeBytes));
        byte[] alph = payloads.ReadData(new RiffChunk(AlphId, frame.AlphaOffset, frame.AlphaSize));
        WebPAlphaDecoder.Decode(
            alph,
            frame.Width,
            frame.Height,
            plane,
            frame.CutOff,
            limits,
            ref charged,
            cancellationToken,
            out int alphaRows
        );
        // A cut frame's ALPH decodes lazily in libwebp: the VP8 row loop asks for alpha up to the YUV rows it emitted
        // (one more than the RGBA rows of a cut frame, which emits none or 8 and up), so the frame is refused when
        // those pass the rows its ALPH decodes.
        int yuvRows =
            rows >= frame.Height ? frame.Height
            : rows > 0 ? rows + 1
            : 0;
        if (yuvRows > alphaRows)
            throw new MalformedFileException($"The ALPH chunk at byte {frame.AlphaOffset - 8} does not decode.");
        WebPAlphaDecoder.Merge(plane, frame.Width, Math.Min(rows, alphaRows), rgba, stride);
        CodecBuffers.Return(plane);
    }

    // In place: both formats have four bytes a pixel, and a conversion reads each before it writes it.
    private static void Swap(Span<byte> pixels, WebPFrameRecord frame, PixelFormat from, PixelFormat to) =>
        PixelConverter.ConvertRows(from, pixels, frame.Width * 4, to, pixels, frame.Width * 4, frame.Width, frame.Height);

    // The demuxer's has_alpha (demux.c StoreFrame, SetFrameInfo): an ALPH chunk, or a VP8L header's alpha hint.
    private static bool HasAlpha(IByteSource source, WebPFrameRecord frame)
    {
        if (frame.AlphaOffset >= 0)
            return true;
        if (!frame.Lossless)
            return false;
        Span<byte> hint = stackalloc byte[1];
        return source.ReadAt(frame.ImageOffset + 4, hint) == 1 && (hint[0] & 0x10) != 0;
    }

    private static uint DeclaredSize(IByteSource source, long payloadOffset)
    {
        Span<byte> size = stackalloc byte[4];
        source.ReadAt(payloadOffset - 4, size);
        return BinaryPrimitives.ReadUInt32LittleEndian(size);
    }

    // Decode delivers only the requested frame, the one frame the decoder begins.
    private sealed class OneFrameSink(IPixelSink sink) : IFrameSink
    {
        public IPixelSink Sink { get; } = sink;

        public IPixelSink BeginFrame(int index, TimeSpan delay) => Sink;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Options of another type than <see cref="WebPEncoderOptions"/> encode lossy at quality 75 with their metadata.
    /// Every frame is checked and copied before a byte is written; see <see cref="WebPEncoderOptions"/> for what the
    /// encoder holds until the sequence ends.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// The sequence is empty; a frame's size or format differs from the first frame's; a format is outside
    /// <see cref="EncodeFormats"/>; a side is above 16,383 pixels; a delay is negative or over 16,777,215 ms; or a
    /// lossy picture's first partition passes the 524,287 bytes VP8 can hold. Nothing is written.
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
        using var session = new WebPPushSession(output, options, nameof(frames), cancellationToken);
        foreach (EncodeFrame frame in frames)
            session.Add(frame);
        session.Finish();
    }

    IPushEncodeSession IPushEncodingCodec.BeginPush(Stream output, EncoderOptions options, CancellationToken cancellationToken) =>
        new WebPPushSession(output, options, "frame", cancellationToken);
}
