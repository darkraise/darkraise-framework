using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Png;

// Composites an APNG's frames onto one canvas and delivers them. The canvas holds PngCodec.CanvasFormat's format with
// 16-bit samples big-endian, the order ApngCompositor works in; rows reach the sink in host order, as every other PNG
// decode delivers them.
internal static class PngAnimationDecoder
{
    private const byte DisposeBackground = 1;
    private const byte DisposePrevious = 2;
    private const byte BlendOver = 1;

    public static ImageInfo DecodeFrames(
        IByteSource source,
        PngFile png,
        DecodeRequest request,
        IFrameSink sink,
        int lastFrame,
        CancellationToken ct
    )
    {
        ApngAnimation animation = png.Animation!;
        PngHeader header = png.Header;
        DecodeLimits limits = request.Limits;
        var rows = new PngNativeRows(header, png.Palette, png.Transparency);
        PixelFormat canvasFormat = PngCodec.CanvasFormat(rows.Format);
        int pixelBytes = canvasFormat.BytesPerPixel(0);
        long wideStride = (long)header.Width * pixelBytes;
        Int128 canvasBytes = (Int128)wideStride * header.Height;
        if (canvasBytes > Array.MaxLength)
            throw new ImageLimitExceededException($"The APNG canvas needs {canvasBytes} bytes, more than one buffer can hold.");
        int stride = (int)wideStride;
        var canvasRect = new RectI(0, 0, header.Width, header.Height);
        RectI extent = request.Region is { } region ? RectI.Intersect(region, canvasRect) : canvasRect;
        if (extent.IsEmpty)
            throw new ArgumentOutOfRangeException(
                nameof(request),
                $"The region {request.Region} misses the {header.Width}x{header.Height} canvas."
            );
        CheckCanvas(header, animation, lastFrame, (long)stride * header.Height, rows.Format.BytesPerPixel(0), limits);

        byte[] canvas = AllocationHook.Allocate<byte>((long)stride * header.Height);
        var canvasState = new Canvas(canvas, stride, pixelBytes, canvasFormat);
        long rawTotal = 0;
        for (int index = 0; index <= lastFrame; index++)
        {
            ct.ThrowIfCancellationRequested();
            ApngFrame frame = animation.Frames[index];
            PngHeader frameHeader = header with { Width = frame.Width, Height = frame.Height };
            long raw = header.Interlaced
                ? PngCodec.InterlacedRawBytes(frameHeader)
                : frame.Height * (1L + frameHeader.RowBytes(frame.Width));
            rawTotal += raw;
            if (rawTotal > limits.MaxDecompressedBytes)
            {
                throw new ImageLimitExceededException(
                    $"The APNG's frames 0 to {index} inflate to {rawTotal} bytes; the limit is {limits.MaxDecompressedBytes}."
                );
            }

            IPixelSink? output = null;
            if (index >= request.Frame)
            {
                output = sink.BeginFrame(index, TimeSpan.FromTicks(AnimationInfo.TicksFrom(frame.DelayNum, frame.DelayDen)));
                if (output is null)
                    break;
            }

            byte dispose = index == 0 && frame.Dispose == DisposePrevious ? DisposeBackground : frame.Dispose;
            byte[]? saved = dispose == DisposePrevious ? canvasState.Save(frame) : null;
            try
            {
                Inflate(source, png, frame, frameHeader, raw, rows, canvasState, over: index > 0 && frame.Blend == BlendOver, ct);
                if (output is not null)
                    Deliver(png, canvasState, extent, output, ct);
                if (dispose == DisposeBackground)
                    canvasState.Clear(frame);
                else if (saved is not null)
                    canvasState.Restore(frame, saved);
            }
            finally
            {
                if (saved is not null)
                    CodecBuffers.Return(saved);
            }
        }
        return PngCodec.Describe(png);
    }

    // The animation's peak memory, for a canvas the caller has checked fits one buffer: the canvas, doubled when a frame keeps a PREVIOUS copy, plus the largest frame's Adam7 even-row buffer.
    private static void CheckCanvas(
        PngHeader header,
        ApngAnimation animation,
        int lastFrame,
        long canvasBytes,
        int nativePixelBytes,
        DecodeLimits limits
    )
    {
        bool previous = false;
        long adam7 = 0;
        for (int i = 0; i <= lastFrame; i++)
        {
            ApngFrame frame = animation.Frames[i];
            previous |= frame.Dispose == DisposePrevious;
            if (header.Interlaced)
                adam7 = Math.Max(adam7, (long)frame.Width * nativePixelBytes * ((frame.Height + 1) / 2));
        }
        long total = (previous ? 2 * canvasBytes : canvasBytes) + adam7;
        if (total > limits.MaxDecompressedBytes)
        {
            throw new ImageLimitExceededException(
                $"The APNG canvas needs {total} bytes; the limit is {limits.MaxDecompressedBytes}."
            );
        }
    }

    private static void Inflate(
        IByteSource source,
        PngFile png,
        ApngFrame frame,
        PngHeader frameHeader,
        long raw,
        PngNativeRows rows,
        Canvas canvas,
        bool over,
        CancellationToken ct
    )
    {
        long compressed = PngChunkReader.FrameSegments(png, frame).Sum(segment => (long)segment.Length);
        if (compressed < raw / PngCodec.MaxDeflateRatio)
            throw new MalformedFileException("The APNG frame data is too small for its declared size.");
        PngChunkReader.VerifyFrameData(png, frame, ct);
        if (PngChunkReader.SetsPresetDictionary(source, PngChunkReader.FrameSegments(png, frame)))
            throw new MalformedFileException("The APNG frame data asks for a preset zlib dictionary, which PNG does not allow.");

        var compositor = new CompositingSink(canvas, frame, rows.Format, over, ct);
        try
        {
            using var zlib = new ZLibStream(
                new PngCodec.ImageDataStream(source, PngChunkReader.FrameSegments(png, frame)),
                CompressionMode.Decompress
            );
            if (frameHeader.Interlaced)
                PngCodec.DecodeInterlaced(zlib, frameHeader, rows, rows.Format, compositor, ct);
            else
                PngCodec.DecodeSequential(zlib, frameHeader, rows, rows.Format, compositor, frameHeader.Height, ct);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            throw new MalformedFileException("The APNG frame data is truncated or corrupt.", ex);
        }
        finally
        {
            compositor.Release();
        }
    }

    // The canvas format and, for an RGBA canvas, its BGRA twin, as the still path offers.
    private static void Deliver(PngFile png, Canvas canvas, RectI extent, IPixelSink output, CancellationToken ct)
    {
        PixelFormat format = canvas.Format;
        PixelFormat? bgra =
            format == PixelFormat.Rgba8 ? PixelFormat.Bgra8
            : format == PixelFormat.Rgba16 ? PixelFormat.Bgra16
            : null;
        if (output is IFormatChoosingSink chooser)
        {
            PixelFormat chosen = chooser.ChooseFormat(format, bgra is { } twin ? [format, twin] : [format]);
            if (chosen == bgra)
                format = chosen;
        }
        PngHeader header = png.Header;
        output.Begin(
            new ImageHeader(new SizeI(header.Width, header.Height), format, PngCodec.Orientation(png), png.IccProfile, extent)
        );

        bool wide = format.SampleType == SampleType.UInt16;
        bool swap = format.ChannelOrder == ChannelOrder.Bgr;
        int rowBytes = extent.Width * canvas.PixelBytes;
        int left = extent.X * canvas.PixelBytes;
        if (!wide && !swap)
        {
            for (int bandY = 0; bandY < extent.Height; bandY += PngCodec.BandRows)
            {
                ct.ThrowIfCancellationRequested();
                int count = Math.Min(PngCodec.BandRows, extent.Height - bandY);
                int start = ((extent.Y + bandY) * canvas.Stride) + left;
                output.WriteRows(
                    0,
                    bandY,
                    count,
                    canvas.Pixels.AsSpan(start, ((count - 1) * canvas.Stride) + rowBytes),
                    canvas.Stride
                );
            }
            return;
        }

        byte[] band = CodecBuffers.Rent(rowBytes * Math.Min(PngCodec.BandRows, extent.Height));
        try
        {
            for (int bandY = 0; bandY < extent.Height; bandY += PngCodec.BandRows)
            {
                ct.ThrowIfCancellationRequested();
                int count = Math.Min(PngCodec.BandRows, extent.Height - bandY);
                for (int r = 0; r < count; r++)
                {
                    var from = canvas.Pixels.AsSpan(((extent.Y + bandY + r) * canvas.Stride) + left, rowBytes);
                    ToHost(from, band.AsSpan(r * rowBytes, rowBytes), extent.Width, canvas.Format.ChannelCount, wide, swap);
                }
                output.WriteRows(0, bandY, count, band.AsSpan(0, count * rowBytes), rowBytes);
            }
        }
        finally
        {
            CodecBuffers.Return(band);
        }
    }

    // A big-endian canvas row to host order, with R and B exchanged for a BGRA sink.
    private static void ToHost(ReadOnlySpan<byte> from, Span<byte> to, int pixels, int channels, bool wide, bool swap)
    {
        int sampleBytes = wide ? 2 : 1;
        int pixelBytes = channels * sampleBytes;
        for (int at = 0; at < pixels * pixelBytes; at += pixelBytes)
        {
            for (int c = 0; c < channels; c++)
            {
                int source = swap && c < 3 ? 2 - c : c;
                if (wide)
                    BitConverter.TryWriteBytes(
                        to[(at + (2 * c))..],
                        BinaryPrimitives.ReadUInt16BigEndian(from[(at + (2 * source))..])
                    );
                else
                    to[at + c] = from[at + source];
            }
        }
    }

    private sealed class Canvas(byte[] pixels, int stride, int pixelBytes, PixelFormat format)
    {
        public byte[] Pixels => pixels;
        public int Stride => stride;
        public int PixelBytes => pixelBytes;
        public PixelFormat Format => format;

        public Span<byte> Row(ApngFrame frame, int y) =>
            pixels.AsSpan(((frame.Y + y) * stride) + (frame.X * pixelBytes), frame.Width * pixelBytes);

        public byte[] Save(ApngFrame frame)
        {
            int rowBytes = frame.Width * pixelBytes;
            byte[] saved = CodecBuffers.Rent(checked(rowBytes * frame.Height));
            for (int y = 0; y < frame.Height; y++)
                Row(frame, y).CopyTo(saved.AsSpan(y * rowBytes));
            return saved;
        }

        public void Restore(ApngFrame frame, byte[] saved)
        {
            int rowBytes = frame.Width * pixelBytes;
            for (int y = 0; y < frame.Height; y++)
                saved.AsSpan(y * rowBytes, rowBytes).CopyTo(Row(frame, y));
        }

        public void Clear(ApngFrame frame)
        {
            for (int y = 0; y < frame.Height; y++)
                Row(frame, y).Clear();
        }
    }

    // Takes a frame's rows in the file's native format (host order), widens them to the canvas format in big-endian
    // order, an opaque alpha added where the file has none, and blends them into the frame's region.
    private sealed class CompositingSink : IPixelSink
    {
        private readonly Canvas _canvas;
        private readonly ApngFrame _frame;
        private readonly int _nativeChannels;
        private readonly int _channels;
        private readonly bool _wide;
        private readonly bool _over;
        private readonly CancellationToken _ct;
        private readonly byte[] _row;

        public CompositingSink(Canvas canvas, ApngFrame frame, PixelFormat native, bool over, CancellationToken ct)
        {
            _canvas = canvas;
            _frame = frame;
            _nativeChannels = native.ChannelCount;
            _channels = canvas.Format.ChannelCount;
            _wide = native.SampleType == SampleType.UInt16;
            _over = over;
            _ct = ct;
            _row = CodecBuffers.Rent(frame.Width * canvas.PixelBytes);
        }

        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            _ct.ThrowIfCancellationRequested();
            int rowBytes = _frame.Width * _canvas.PixelBytes;
            for (int r = 0; r < rowCount; r++)
            {
                ToCanvas(rows.Slice(r * stride), _row.AsSpan(0, rowBytes));
                ApngCompositor.Blend(_canvas.Row(_frame, y + r), _row.AsSpan(0, rowBytes), _frame.Width, _channels, _wide, _over);
            }
        }

        public void Release() => CodecBuffers.Return(_row);

        private void ToCanvas(ReadOnlySpan<byte> native, Span<byte> canvas)
        {
            int sampleBytes = _wide ? 2 : 1;
            int width = _frame.Width;
            if (!_wide && _nativeChannels == _channels)
            {
                native[..canvas.Length].CopyTo(canvas);
                return;
            }
            for (int x = 0; x < width; x++)
            {
                int from = x * _nativeChannels * sampleBytes;
                int to = x * _channels * sampleBytes;
                for (int c = 0; c < _nativeChannels; c++)
                {
                    if (_wide)
                        BinaryPrimitives.WriteUInt16BigEndian(
                            canvas[(to + (2 * c))..],
                            BitConverter.ToUInt16(native[(from + (2 * c))..])
                        );
                    else
                        canvas[to + c] = native[from + c];
                }
                if (_nativeChannels < _channels)
                {
                    int alpha = to + (_nativeChannels * sampleBytes);
                    if (_wide)
                        BinaryPrimitives.WriteUInt16BigEndian(canvas[alpha..], ushort.MaxValue);
                    else
                        canvas[alpha] = byte.MaxValue;
                }
            }
        }
    }
}
