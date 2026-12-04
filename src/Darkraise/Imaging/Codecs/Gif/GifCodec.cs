using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>
/// The GIF codec: decodes every frame of a GIF composited with its disposal and transparency, as straight
/// <see cref="PixelFormat.Rgba8"/> at the canvas size, and encodes one or more straight <see cref="PixelFormat.Bgra8"/>
/// frames as a GIF89a, each frame full-canvas with its own palette and disposal 2 (restore to background).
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
    public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Bgra8];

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

    /// <inheritdoc />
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
        var gif = options as GifEncoderOptions ?? new GifEncoderOptions();
        SizeI? canvas = null;
        foreach (EncodeFrame frame in frames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PixelBuffer buffer = frame.Buffer;
            if (buffer.Format != PixelFormat.Bgra8)
                throw new ArgumentException($"GIF encodes Bgra8, not {buffer.Format}.", nameof(frames));
            var size = new SizeI(buffer.Width, buffer.Height);
            if (canvas is null)
            {
                if (size.Width > ushort.MaxValue || size.Height > ushort.MaxValue)
                    throw new ArgumentException("A GIF side must be 1 to 65,535 pixels.", nameof(frames));
                canvas = size;
                WriteHeader(output, size, gif.LoopCount);
            }
            else if (size != canvas)
            {
                throw new ArgumentException(
                    $"Every frame must be {canvas.Value.Width}x{canvas.Value.Height}, not {size.Width}x{size.Height}.",
                    nameof(frames)
                );
            }
            long centiseconds = frame.Delay.Ticks / (TimeSpan.TicksPerMillisecond * 10);
            if (centiseconds is < 0 or > ushort.MaxValue)
                throw new ArgumentException($"A GIF frame delay must be 0 to {ushort.MaxValue} centiseconds.", nameof(frames));
            WriteFrame(output, buffer, size, (int)centiseconds, gif, cancellationToken);
        }
        if (canvas is null)
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        output.WriteByte(0x3B);
    }

    // Decision 8: LoopCount counts plays, 0 forever; the NETSCAPE2.0 field counts repeats after the first play, 0 forever,
    // so 1 play writes no block and k >= 2 plays write k - 1.
    private static void WriteHeader(Stream output, SizeI size, int loopCount)
    {
        output.Write("GIF89a"u8);
        WriteU16(output, size.Width);
        WriteU16(output, size.Height);
        // No global table; the 0x70 marks 8-bit source colour depth.
        output.Write([0x70, 0, 0]);
        if (loopCount != 1)
        {
            int repeats = loopCount == 0 ? 0 : loopCount - 1;
            output.Write([0x21, 0xFF, 11]);
            output.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
            output.Write([3, 1, (byte)repeats, (byte)(repeats >> 8), 0]);
        }
    }

    private static void WriteFrame(
        Stream output,
        PixelBuffer buffer,
        SizeI size,
        int delayCentiseconds,
        GifEncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        int pixelCount = size.Width * size.Height;
        byte[] rented = CodecBuffers.Rent(pixelCount * 4);
        GifIndexedFrame frame;
        try
        {
            Span<uint> pixels = MemoryMarshal.Cast<byte, uint>(rented.AsSpan(0, pixelCount * 4));
            bool anyTransparent = false;
            for (int y = 0; y < size.Height; y++)
            {
                if (y % 256 == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> row = buffer.GetRow(0, y);
                Span<uint> target = pixels.Slice(y * size.Width, size.Width);
                for (int x = 0; x < size.Width; x++)
                {
                    int o = x * 4;
                    bool opaque = row[o + 3] >= 128;
                    anyTransparent |= !opaque;
                    target[x] = opaque ? 0xFF00_0000u | ((uint)row[o + 2] << 16) | ((uint)row[o + 1] << 8) | row[o] : 0;
                }
            }
            var draw = new bool[pixelCount];
            draw.AsSpan().Fill(true);
            frame = GifPaletteBuilder.Build(
                pixels,
                size.Width,
                size.Height,
                draw,
                anyTransparent,
                options,
                shared: null,
                originX: 0,
                originY: 0,
                cancellationToken
            );
        }
        finally
        {
            CodecBuffers.Return(rented);
        }

        bool transparent = frame.TransparentIndex >= 0;
        output.Write([0x21, 0xF9, 4, (byte)(transparent ? 0x09 : 0x08)]);
        WriteU16(output, delayCentiseconds);
        output.Write([(byte)(transparent ? frame.TransparentIndex : 0), 0]);

        int bits = BitOperations.Log2((uint)(frame.Table.Length / 3));
        output.WriteByte(0x2C);
        WriteU16(output, 0);
        WriteU16(output, 0);
        WriteU16(output, size.Width);
        WriteU16(output, size.Height);
        output.WriteByte((byte)(0x80 | (bits - 1)));
        output.Write(frame.Table);

        cancellationToken.ThrowIfCancellationRequested();
        int minCodeSize = frame.MinimumCodeSize;
        output.WriteByte((byte)minCodeSize);
        var writer = new GifSubBlockWriter(output);
        var encoder = new LzwEncoder(LzwOptions.Gif(minCodeSize), writer);
        encoder.Encode(frame.Indices);
        encoder.Finish();
        writer.Complete();
    }

    private static void WriteU16(Stream output, int value)
    {
        output.WriteByte((byte)value);
        output.WriteByte((byte)(value >> 8));
    }
}
