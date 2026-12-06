using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.WebP;

/// <summary>
/// The WebP codec: reads lossy (VP8, with ALPH alpha), lossless (VP8L) and animated WebP files, each frame composited
/// as straight <see cref="PixelFormat.Rgba8"/> at the canvas size.
/// </summary>
public sealed class WebPCodec : IImageCodec
{
    private static readonly ImageFormatInfo Info = new("webp", "WebP", ["image/webp"], [".webp"]);

    internal const string CorruptFrameCode = "webp.corrupt-frame-data";

    private const int BandRows = 256;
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
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        WebPFile file = Open(source, request, cancellationToken);
        return DecodeFrames(source, file, request, new OneFrameSink(sink), request.Frame, cancellationToken);
    }

    /// <inheritdoc />
    public ImageInfo DecodeFrames(IByteSource source, DecodeRequest request, IFrameSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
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
            throw new ImageLimitExceededException($"The WebP canvas needs {canvasBytes} bytes, more than one buffer can hold.");
        if (canvasBytes > limits.MaxDecompressedBytes)
            throw new ImageLimitExceededException(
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
        var compositor = new WebPCompositor(
            file,
            AllocationHook.Allocate<byte>(canvasBytes),
            index => HasAlpha(source, file.Frames[index]),
            cancellationToken
        );
        byte[]? frameBuffer = null;
        var warnings = new List<DecodeWarning>();
        for (int index = 0; index <= lastFrame; index++)
        {
            WebPFrameRecord frame = file.Frames[index];
            int frameBytes = frame.Width * frame.Height * 4;
            charged += frameBytes;
            if (charged > limits.MaxDecompressedBytes)
                throw new ImageLimitExceededException(
                    $"The WebP canvas and frames 0 to {index} need {charged} bytes; the limit is {limits.MaxDecompressedBytes}."
                );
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

            if (frameBuffer is null || frameBuffer.Length < frameBytes)
                frameBuffer = AllocationHook.Allocate<byte>(frameBytes);
            Span<byte> rgba = frameBuffer.AsSpan(0, frameBytes);
            bool drawn = true;
            try
            {
                DecodeFrame(source, payloads, frame, rgba, limits, charged, cancellationToken);
            }
            catch (MalformedFileException error) when (index > 0)
            {
                // Ruling 18: a corrupt later frame inside a complete ANMF is counted and draws nothing.
                warnings.Add(
                    new DecodeWarning(CorruptFrameCode, $"frame {index}, ANMF chunk at byte {frame.AnmfOffset}: {error.Message}")
                );
                drawn = false;
            }

            if (drawn)
                compositor.Draw(index, rgba);
            if (output is not null)
                Deliver(file, compositor.Canvas, extent, output, cancellationToken);
        }

        ImageInfo info = Describe(file);
        return warnings.Count == 0 ? info : info with { Warnings = [.. file.Warnings, .. warnings] };
    }

    // One frame's bitstreams into rgba (Width x Height Rgba8, tight), rows the bitstream does not reach transparent
    // black. charged holds the canvas and the rectangles so far; the frame's working buffers are charged on a copy.
    private static void DecodeFrame(
        IByteSource source,
        RiffReader payloads,
        WebPFrameRecord frame,
        Span<byte> rgba,
        DecodeLimits limits,
        long charged,
        CancellationToken cancellationToken
    )
    {
        rgba.Clear();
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
            // 0xAARRGGBB words are B, G, R, A in memory: swap blue and red.
            for (int at = 0; at < rgba.Length; at += 4)
                (rgba[at], rgba[at + 2]) = (rgba[at + 2], rgba[at]);
            return;
        }

        // The VP8 decoder gets what libwebp hands it: a still's bytes from its payload to the end of the input
        // (DecodeInto), an animation frame's payload and pad byte (GetFramePayload).
        long end =
            frame.AnmfOffset < 0 ? source.Length
            : frame.CutOff ? frame.ImageOffset + frame.ImageSize
            : Math.Min(frame.ImageOffset + frame.ImageSize + (frame.ImageSize & 1), source.Length);
        byte[] vp8Data = payloads.ReadData(new RiffChunk(Vp8Id, frame.ImageOffset, end - frame.ImageOffset));
        var vp8 = new Vp8Decoder(vp8Data, frame.CutOff, limits, ref charged);
        int stride = frame.Width * 4;
        vp8.DecodeRgba(rgba, stride, cancellationToken);
        charged += vp8.YuvPlaneBytes;
        int rows = vp8.RowsAvailable;
        if (frame.AlphaOffset < 0)
            return;

        long planeBytes = (long)frame.Width * frame.Height;
        if (charged + planeBytes > limits.MaxDecompressedBytes)
            throw new ImageLimitExceededException(
                $"The ALPH plane needs {planeBytes} bytes beyond the {charged} already charged; the limit is {limits.MaxDecompressedBytes}."
            );
        charged += planeBytes;
        byte[] plane = AllocationHook.Allocate<byte>(planeBytes);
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
        // A cut frame whose ALPH fails: libwebp fails the first alpha row the VP8 row loop asks for, so the frame is
        // refused once any row was emitted. No RGBA row means no YUV row either (a cut frame emits none or 8 and up).
        if (alphaRows == 0 && rows > 0)
            throw new MalformedFileException($"The ALPH chunk at byte {frame.AlphaOffset - 8} does not decode.");
        WebPAlphaDecoder.Merge(plane, frame.Width, Math.Min(rows, alphaRows), rgba, stride);
    }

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

    // The Rgba8 canvas, or its Bgra8 twin for a sink that chooses it, cropped to the extent in bands.
    private static void Deliver(
        WebPFile file,
        byte[] canvas,
        RectI extent,
        IPixelSink output,
        CancellationToken cancellationToken
    )
    {
        PixelFormat format = PixelFormat.Rgba8;
        if (
            output is IFormatChoosingSink chooser
            && chooser.ChooseFormat(format, [PixelFormat.Rgba8, PixelFormat.Bgra8]) == PixelFormat.Bgra8
        )
            format = PixelFormat.Bgra8;
        output.Begin(new ImageHeader(new SizeI(file.CanvasWidth, file.CanvasHeight), format, file.Orientation, file.Icc, extent));

        int stride = file.CanvasWidth * 4;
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

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Always: the codec does not encode yet.</exception>
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("WebP encode lands in Task 20.");
}
